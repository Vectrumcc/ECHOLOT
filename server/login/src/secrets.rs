//! Tokens, digits, passwords and the pass for the relay.

use std::sync::Arc;
use std::time::Duration;

use argon2::password_hash::{PasswordHasher, PasswordVerifier, phc::PasswordHash};
use argon2::{Algorithm, Argon2, Params, Version};
use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use hmac::{Hmac, KeyInit, Mac};
use sha2::{Digest, Sha256};
use subtle::ConstantTimeEq;
use tokio::sync::Semaphore;

/// 32 random bytes as text: session, code for the game, secret of a cookie.
pub fn token() -> String {
    URL_SAFE_NO_PAD.encode(rand::random::<[u8; 32]>())
}

pub fn is_token(text: &str) -> bool {
    text.len() == 43 && text.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
}

/// Six digits for a mail.
pub fn digits() -> String {
    format!("{:06}", rand::random_range(0..1_000_000))
}

/// What the database keeps instead of the secret itself. The parts are kept apart, so that two different lists never give the same.
pub fn hash(parts: &[&str]) -> String {
    let mut h = Sha256::new();
    for part in parts {
        h.update((part.len() as u64).to_be_bytes());
        h.update(part.as_bytes());
    }
    URL_SAFE_NO_PAD.encode(h.finalize())
}

pub fn same(a: &str, b: &str) -> bool {
    a.as_bytes().ct_eq(b.as_bytes()).into()
}

/// code_challenge of a verifier (RFC 7636, S256).
pub fn challenge(verifier: &str) -> String {
    URL_SAFE_NO_PAD.encode(Sha256::digest(verifier.as_bytes()))
}

pub fn seal(secret: &str, text: &str) -> String {
    let mut mac = Hmac::<Sha256>::new_from_slice(secret.as_bytes()).expect("HMAC takes a key of any length");
    mac.update(text.as_bytes());
    URL_SAFE_NO_PAD.encode(mac.finalize().into_bytes())
}

/// Keys of our own, made from the one secret in the settings. Each has a name, so that a seal made with one is worth nothing elsewhere.
pub struct Keys {
    /// Names of the counters in the database.
    pub limits: String,
    /// Cookie of a browser that has signed in before.
    pub known: String,
}

impl Keys {
    pub fn new(secret: &str) -> Self {
        let key = |name: &str| seal(secret, &format!("echolot-login.{name}"));
        Self { limits: key("limits"), known: key("known") }
    }
}

/// Lets its owner into the crew relay until `expires` (seconds since 1970). The relay checks the seal and never learns who it is.
pub fn pass(secret: &str, expires: i64, random: [u8; 16]) -> String {
    let front = format!("v1.{expires}.{}", URL_SAFE_NO_PAD.encode(random));
    let seal = seal(secret, &format!("echolot-pass.{front}"));
    format!("{front}.{seal}")
}

/// Argon2id with 64 MiB and 3 passes. At most two at once, on threads of their own: more would only take memory and time from everybody
/// else. Whoever comes while too many are waiting already is sent away.
pub struct Passwords {
    argon: Argon2<'static>,
    running: Arc<Semaphore>,
    waiting: Semaphore,
    /// Hash of a password nobody knows: an address without an account takes the same time as one with a wrong password.
    nobody: String,
}

/// Too many are waiting.
pub struct Busy;

impl Passwords {
    pub fn new() -> Self {
        let params = Params::new(64 * 1024, 3, 1, None).expect("valid numbers");
        let argon = Argon2::new(Algorithm::Argon2id, Version::V0x13, params);
        let nobody = argon.hash_password(token().as_bytes()).expect("a hash").to_string();
        Self { argon, running: Arc::new(Semaphore::new(2)), waiting: Semaphore::new(40), nobody }
    }

    pub async fn hash(&self, password: &str) -> Result<String, Busy> {
        let password = password.to_owned();
        self.run(move |argon| argon.hash_password(password.as_bytes()).ok().map(|h| h.to_string())).await?.ok_or(Busy)
    }

    /// `hash` = None: there is no such account, which takes just as long.
    pub async fn right(&self, password: &str, hash: Option<&str>) -> Result<bool, Busy> {
        let known = hash.is_some();
        let hash = hash.unwrap_or(&self.nobody).to_owned();
        let password = password.to_owned();
        let right =
            self.run(move |argon| PasswordHash::new(&hash).is_ok_and(|h| argon.verify_password(password.as_bytes(), &h).is_ok()));
        Ok(right.await? && known)
    }

    async fn run<T: Send + 'static>(&self, work: impl FnOnce(Argon2<'static>) -> T + Send + 'static) -> Result<T, Busy> {
        let _place = self.waiting.try_acquire().map_err(|_| Busy)?;
        let turn = tokio::time::timeout(Duration::from_secs(15), self.running.clone().acquire_owned());
        let turn = turn.await.map_err(|_| Busy)?.map_err(|_| Busy)?;
        let argon = self.argon.clone();
        // The turn goes along: if the request is given up meanwhile, the work still runs to its end.
        let work = move || {
            let _turn = turn;
            work(argon)
        };
        tokio::task::spawn_blocking(work).await.map_err(|_| Busy)
    }
}

pub const SHORTEST_PASSWORD: usize = 10;

/// None = good enough.
pub enum Weak {
    Short,
    Long,
    Common,
}

pub fn weak(password: &str, email_key: &str) -> Option<Weak> {
    if password.chars().count() < SHORTEST_PASSWORD {
        return Some(Weak::Short);
    }
    if password.len() > 1000 {
        return Some(Weak::Long);
    }
    let small = password.to_lowercase();
    let common = include_str!("common-passwords.txt").lines().filter(|l| !l.starts_with('#')).any(|l| l == small);
    let first = small.chars().next();
    let name = email_key.split('@').next().unwrap_or_default();
    let easy = small.chars().all(|c| Some(c) == first) || small == email_key || small == name;
    (common || easy).then_some(Weak::Common)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn values_the_games_test_with() {
        assert_eq!(challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"), "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
        assert_eq!(
            pass("test-secret-only-for-the-tests-0123456789", 2_000_000_000, std::array::from_fn(|i| i as u8)),
            "v1.2000000000.AAECAwQFBgcICQoLDA0ODw.NrnS2WeVnwTBt_4dHQjLLXaHrHFOJmJVBFzesSbyz7g"
        );
    }

    #[test]
    fn tokens_and_digits() {
        assert!(is_token(&token()) && token() != token());
        assert!(!is_token("") && !is_token(&"a".repeat(42)) && !is_token(&"ä".repeat(43)));
        assert!((0..1000).map(|_| digits()).all(|d| d.len() == 6 && d.bytes().all(|b| b.is_ascii_digit())));
        assert_ne!(hash(&["ab", "c"]), hash(&["a", "bc"]));
    }

    #[test]
    fn weak_passwords() {
        for bad in [
            "",
            "123456789",
            "neunzeich",
            "1234567890",
            "Qwertzuiop",
            "PASSWORT123",
            "zzzzzzzzzzzz",
            "anna.berta",
            "anna.berta@example.com",
        ] {
            assert!(weak(bad, "anna.berta@example.com").is_some(), "{bad}");
        }
        assert!(weak(&"ab".repeat(501), "a@example.com").is_some());
        for good in ["zehn Fische", "ßßßßßäöüäö", "kormoran an europa"] {
            assert!(weak(good, "a@example.com").is_none(), "{good}");
        }
    }

    #[tokio::test]
    async fn passwords() {
        let p = Passwords::new();
        let hash = p.hash("kormoran an europa").await.ok().expect("hash");
        assert!(hash.starts_with("$argon2id$v=19$m=65536,t=3,p=1$"), "{hash}");
        assert!(p.right("kormoran an europa", Some(&hash)).await.is_ok_and(|r| r));
        assert!(p.right("kormoran an titan", Some(&hash)).await.is_ok_and(|r| !r));
        assert!(p.right("kormoran an europa", None).await.is_ok_and(|r| !r));
        assert_ne!(hash, p.hash("kormoran an europa").await.ok().expect("hash"));
    }
}
