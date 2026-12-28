//! Who may try how often. Strangers slow down strangers, never the owner of an account: a browser that has signed in to this account
//! before, and whoever is signed in, have counters of their own. What is left for strangers is the same for addresses with and without an
//! account.

use uuid::Uuid;

use super::visit::Visit;
use crate::db::{Counter, Tx, count, forget, take_back};
use crate::limits::Try;
use crate::secrets::seal;

/// Name, how often, and in how many seconds.
type Rule = (&'static str, i32, f64);

const QUARTER: f64 = 15.0 * 60.0;
const HOUR: f64 = 3600.0;
const DAY: f64 = 86400.0;

/// Who is asking, for the counters.
#[derive(Clone, Copy)]
pub enum Who<'a> {
    /// Anybody, with the e-mail address (in small letters) they have typed in.
    Stranger(&'a str),
    /// The number of a browser that has signed in to this account before.
    Known(Uuid),
    /// The account that is signed in.
    Owner(Uuid),
}

impl Visit {
    /// The address is typed in, `account` is whose it is. Only the browser itself can notice a difference, by its cookie.
    pub fn who<'a>(&self, email_key: &'a str, account: Option<Uuid>) -> Who<'a> {
        account.and_then(|a| self.known(a)).map_or(Who::Stranger(email_key), Who::Known)
    }

    /// The limit for one computer, whatever it tries. Whoever is known does not share it with the neighbours.
    pub fn take(&self, what: Try, who: Who<'_>) -> Result<(), u64> {
        match who {
            Who::Stranger(_) => self.app.limits.take(what, self.from),
            _ => Ok(()),
        }
    }

    /// Counts one try, before anybody knows whether it is right. `Some` = too many, with the seconds until it goes on.
    pub async fn count_password(&self, tx: &mut Tx, who: Who<'_>) -> sqlx::Result<Option<u64>> {
        self.count(tx, self.passwords(who)).await
    }

    /// It was right after all. The wrong ones before no longer count for the one who knew it, and the sum of all strangers gets this one
    /// back: it still slows down whoever else is trying.
    pub async fn password_was_right(&self, tx: &mut Tx, who: Who<'_>) -> sqlx::Result<()> {
        for (i, counter) in self.passwords(who).iter().enumerate() {
            if i == 0 { forget(tx, counter).await? } else { take_back(tx, counter).await? }
        }
        Ok(())
    }

    /// Counts one mail. There is no counter for wrong digits: every mail allows five tries, so the mails of a day allow 60 guesses among a
    /// million, and a counter for the address would be a way to keep its owner out.
    pub async fn count_mail(&self, tx: &mut Tx, who: Who<'_>) -> sqlx::Result<Option<u64>> {
        let counters = match who {
            Who::Stranger(email) => vec![self.here(("mail", 6, DAY), email), self.of(("mail-all", 12, DAY), email)],
            Who::Known(browser) => vec![self.of(("mail-known", 12, DAY), &browser.to_string())],
            Who::Owner(account) => vec![self.of(("mail-owner", 6, DAY), &account.to_string())],
        };
        self.count(tx, counters).await
    }

    fn passwords(&self, who: Who<'_>) -> Vec<Counter> {
        match who {
            Who::Stranger(email) => {
                vec![self.here(("password", 10, QUARTER), email), self.of(("password-all", 60, HOUR), email)]
            }
            Who::Known(browser) => vec![self.of(("password-known", 10, QUARTER), &browser.to_string())],
            Who::Owner(account) => vec![self.of(("password-owner", 10, QUARTER), &account.to_string())],
        }
    }

    async fn count(&self, tx: &mut Tx, counters: Vec<Counter>) -> sqlx::Result<Option<u64>> {
        for counter in &counters {
            if let Some(wait) = count(tx, counter).await? {
                return Ok(Some(wait));
            }
        }
        Ok(None)
    }

    /// For everybody together.
    fn of(&self, (name, most, seconds): Rule, whose: &str) -> Counter {
        // With a key: from the database alone nobody finds out an address or a computer by trying them all.
        Counter { key: seal(&self.app.keys.limits, &format!("{name} {whose}")), most, seconds }
    }

    /// For this one computer.
    fn here(&self, rule: Rule, whose: &str) -> Counter {
        self.of(rule, &format!("{} {whose}", crate::limits::household(self.from)))
    }
}
