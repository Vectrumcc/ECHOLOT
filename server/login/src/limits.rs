//! How often one computer may try something. Only in memory: this protects the service from floods. What must survive a restart, the
//! wrong passwords and the mails for an address, is counted in the database (pages/tries.rs).

use std::collections::{HashMap, VecDeque};
use std::hash::Hash;
use std::net::{IpAddr, Ipv6Addr};
use std::sync::{Mutex, MutexGuard, PoisonError};
use std::time::{Duration, Instant};

use uuid::Uuid;

#[derive(Clone, Copy)]
pub enum Try {
    Password,
    SignUp,
    Mail,
    Digits,
}

impl Try {
    /// Whole households and schools share one address, so this is more than one player needs.
    fn rule(self) -> (u32, u64) {
        match self {
            Self::Password => (40, 15 * 60),
            Self::SignUp => (15, 3600),
            Self::Mail => (20, 3600),
            Self::Digits => (40, 15 * 60),
        }
    }
}

/// One household has a whole /64 of IPv6 addresses, they count as one. Many providers give one customer a /48: all of it together has
/// eight times the limit of one.
const WIDE: u32 = 8;

/// The computers that count as one: with IPv6 one household has a whole /64.
pub fn household(ip: IpAddr) -> IpAddr {
    match ip {
        IpAddr::V4(_) => ip,
        IpAddr::V6(ip) => cut(ip, 64).into(),
    }
}

fn cut(ip: Ipv6Addr, bits: u32) -> Ipv6Addr {
    Ipv6Addr::from(u128::from(ip) >> (128 - bits) << (128 - bits))
}

/// So many are remembered in each table. If more come, the oldest is forgotten, never the limit for the one who comes.
const MOST: usize = 50_000;

#[derive(Default)]
pub struct Limits {
    computers: [Mutex<Table<IpAddr>>; 4],
    neighbours: [Mutex<Table<Ipv6Addr>>; 4],
    sessions: Mutex<Table<Uuid>>,
}

/// How often each key came. Everything in one table lasts equally long, so whatever is at the front of `order` ends first: clearing away
/// never has to look at more than what goes.
struct Table<K> {
    counts: HashMap<K, (u32, Instant)>,
    order: VecDeque<K>,
}

impl<K> Default for Table<K> {
    fn default() -> Self {
        Self { counts: HashMap::new(), order: VecDeque::new() }
    }
}

impl<K: Hash + Eq + Copy> Table<K> {
    /// Err = the seconds until it goes on.
    fn add(&mut self, key: K, most: u32, time: Duration, now: Instant) -> Result<(), u64> {
        self.clear(now);
        if !self.counts.contains_key(&key) {
            if self.counts.len() >= MOST
                && let Some(oldest) = self.order.pop_front()
            {
                self.counts.remove(&oldest);
            }
            self.order.push_back(key);
        }
        let (count, end) = self.counts.entry(key).or_insert((0, now + time));
        *count = count.saturating_add(1);
        if *count > most { Err(left(*end, now)) } else { Ok(()) }
    }

    /// As `add`, but without counting.
    fn ask(&mut self, key: &K, most: u32, now: Instant) -> Result<(), u64> {
        self.clear(now);
        match self.counts.get(key) {
            Some((count, end)) if *count >= most => Err(left(*end, now)),
            _ => Ok(()),
        }
    }

    fn clear(&mut self, now: Instant) {
        while let Some(first) = self.order.front()
            && self.counts.get(first).is_none_or(|(_, end)| *end <= now)
        {
            self.counts.remove(first);
            self.order.pop_front();
        }
    }
}

fn left(end: Instant, now: Instant) -> u64 {
    end.duration_since(now).as_secs() + 1
}

fn open<T>(table: &Mutex<T>) -> MutexGuard<'_, T> {
    table.lock().unwrap_or_else(PoisonError::into_inner)
}

impl Limits {
    /// Err = the seconds until it goes on.
    pub fn take(&self, what: Try, from: IpAddr) -> Result<(), u64> {
        let (most, seconds) = what.rule();
        let (time, now) = (Duration::from_secs(seconds), Instant::now());
        let one = |from| open(&self.computers[what as usize]).add(from, most, time, now);
        match from {
            IpAddr::V4(_) => one(from),
            IpAddr::V6(ip) => {
                let wide = cut(ip, 48);
                let mut neighbours = open(&self.neighbours[what as usize]);
                // First all together, so that one /48 cannot fill the table with its 65,536 households. What one household is refused
                // does not count for the others.
                neighbours.ask(&wide, most * WIDE, now)?;
                one(household(from))?;
                neighbours.add(wide, most * WIDE, time, now)
            }
        }
    }

    /// Games: ten requests a second for a minute are far more than any of them needs.
    pub fn request(&self, session: Uuid) -> Result<(), u64> {
        open(&self.sessions).add(session, 600, Duration::from_secs(60), Instant::now())
    }

    #[cfg(test)]
    fn remembered(&self, what: Try) -> usize {
        open(&self.computers[what as usize]).counts.len()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn one_computer_does_not_slow_the_others() {
        let l = Limits::default();
        let (a, b) = ("192.0.2.1".parse().expect("ip"), "192.0.2.2".parse().expect("ip"));
        for _ in 0..15 {
            assert!(l.take(Try::SignUp, a).is_ok());
        }
        assert!(l.take(Try::SignUp, a).is_err_and(|s| (3500..=3601).contains(&s)));
        assert!(l.take(Try::SignUp, b).is_ok());
        assert!(l.take(Try::Mail, a).is_ok());
    }

    #[test]
    fn a_household_with_ipv6_counts_as_one() {
        let l = Limits::default();
        let ip = |net: u16, i: u16| IpAddr::from([0x2001, 0xdb8, 1, net, 0, 0, 0, i]);
        assert!((0..15).all(|i| l.take(Try::SignUp, ip(0, i)).is_ok()));
        assert!(l.take(Try::SignUp, ip(0, 99)).is_err());
        // The next house still gets in, but not a whole /48 without end.
        assert!(l.take(Try::SignUp, ip(1, 1)).is_ok());
        assert!((2..500).any(|n| l.take(Try::SignUp, ip(n, 1)).is_err()));
    }

    #[test]
    fn a_flood_does_not_fill_the_memory() {
        let l = Limits::default();
        let start = Instant::now();
        for i in 0..200_000u32 {
            l.take(Try::Mail, IpAddr::from(i.to_be_bytes())).ok();
        }
        // Without walking through all of them every time: that would take minutes.
        assert!(start.elapsed() < Duration::from_secs(5), "{:?}", start.elapsed());
        assert!(l.remembered(Try::Mail) <= MOST);
        // And whoever comes then is still counted, in every kind of try.
        let late = "192.0.2.1".parse().expect("ip");
        for _ in 0..20 {
            assert!(l.take(Try::Mail, late).is_ok());
        }
        assert!(l.take(Try::Mail, late).is_err());
        assert!((0..15).all(|_| l.take(Try::SignUp, late).is_ok()) && l.take(Try::SignUp, late).is_err());
    }

    #[test]
    fn a_whole_48_neither_fills_the_memory_nor_slows_its_neighbours_by_one_house() {
        let l = Limits::default();
        for net in 0..=u16::MAX {
            l.take(Try::Mail, IpAddr::from([0x2001, 0xdb8, 1, net, 0, 0, 0, 1])).ok();
        }
        assert!(l.remembered(Try::Mail) <= (20 * WIDE + 1) as usize, "{}", l.remembered(Try::Mail));
        // One house that never stops uses up its own limit and not that of the others.
        for _ in 0..10_000 {
            l.take(Try::Mail, IpAddr::from([0x2001, 0xdb8, 2, 1, 0, 0, 0, 1])).ok();
        }
        assert!(l.take(Try::Mail, IpAddr::from([0x2001, 0xdb8, 2, 2, 0, 0, 0, 1])).is_ok());
    }

    #[test]
    fn it_goes_on_when_the_time_is_over() {
        let mut t = Table::default();
        let (start, minute) = (Instant::now(), Duration::from_secs(60));
        assert!(t.add(1, 2, minute, start).is_ok() && t.add(1, 2, minute, start).is_ok());
        assert_eq!(t.add(1, 2, minute, start + minute / 2), Err(31));
        assert!(t.add(2, 2, minute, start + minute / 2).is_ok());
        assert!(t.add(1, 2, minute, start + minute).is_ok());
        assert_eq!((t.counts.len(), t.order.len()), (2, 2));
        assert!(t.add(3, 2, minute, start + minute * 3).is_ok());
        assert_eq!((t.counts.len(), t.order.len()), (1, 1));
    }
}
