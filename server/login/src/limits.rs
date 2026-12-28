//! How often one computer may try something. Only in memory: this protects the service from floods. What must survive a restart, the
//! wrong passwords and digits for an account, is counted in the database.

use std::collections::HashMap;
use std::hash::Hash;
use std::net::{IpAddr, Ipv6Addr};
use std::sync::{Mutex, PoisonError};
use std::time::{Duration, Instant};

use uuid::Uuid;

#[derive(Clone, Copy, PartialEq, Eq, Hash)]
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

#[derive(Default)]
pub struct Limits {
    computers: Mutex<Counts<(Try, Group)>>,
    sessions: Mutex<Counts<Uuid>>,
}

type Counts<K> = HashMap<K, (u32, Instant)>;

/// One household has a whole /64 of IPv6 addresses, they count as one. Many providers give one customer a /48: all of it together has
/// eight times the limit of one.
#[derive(Clone, Copy, PartialEq, Eq, Hash)]
enum Group {
    One(IpAddr),
    Wide(Ipv6Addr),
}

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

const WIDE: u32 = 8;
/// More than this is no longer remembered, so that a flood from many addresses cannot fill the memory.
const MOST: usize = 50_000;

impl Limits {
    /// Err = the seconds until it goes on.
    pub fn take(&self, what: Try, from: IpAddr) -> Result<(), u64> {
        let (most, seconds) = what.rule();
        let mut counts = self.computers.lock().unwrap_or_else(PoisonError::into_inner);
        match from {
            IpAddr::V4(_) => add(&mut counts, (what, Group::One(from)), most, seconds),
            IpAddr::V6(ip) => {
                let cut = |bits: u32| Ipv6Addr::from(u128::from(ip) >> (128 - bits) << (128 - bits));
                add(&mut counts, (what, Group::One(cut(64).into())), most, seconds)?;
                add(&mut counts, (what, Group::Wide(cut(48))), most * WIDE, seconds)
            }
        }
    }

    /// Games: ten requests a second for a minute are far more than any of them needs.
    pub fn request(&self, session: Uuid) -> Result<(), u64> {
        add(&mut self.sessions.lock().unwrap_or_else(PoisonError::into_inner), session, 600, 60)
    }
}

fn add<K: Hash + Eq>(counts: &mut Counts<K>, key: K, most: u32, seconds: u64) -> Result<(), u64> {
    let now = Instant::now();
    if counts.len() >= MOST {
        counts.retain(|_, (_, end)| *end > now);
        if counts.len() >= MOST && !counts.contains_key(&key) {
            return Ok(());
        }
    }
    let end = now + Duration::from_secs(seconds);
    let (count, until) = counts.entry(key).or_insert((0, end));
    if *until <= now {
        (*count, *until) = (0, end);
    }
    *count = count.saturating_add(1);
    if *count > most { Err(until.duration_since(now).as_secs() + 1) } else { Ok(()) }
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
        for i in 0..60_000u32 {
            l.take(Try::Mail, IpAddr::from(i.to_be_bytes())).ok();
        }
        assert!(l.computers.lock().expect("lock").len() <= MOST);
    }
}
