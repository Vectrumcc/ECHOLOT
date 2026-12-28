//! How often somebody may try something: strangers are slowed down, and the owner of an account gets in all the same.

use crate::kit::*;

const WRONG: &str = "ganz falsch geraten";
const NEW: &str = "ganz neues Passwort";

async fn wrong_password(b: &mut Browser, email: &str) -> u16 {
    b.get("/sign-in").await;
    b.submit("/sign-in", &[("email", email), ("password", WRONG)]).await.status
}

async fn ask_for_mail(b: &mut Browser, email: &str) -> u16 {
    b.get(&goal("/forgot")).await;
    b.submit("/forgot", &[("email", email)]).await.status
}

/// The whole way through "Forgotten password". The mails before are taken out first.
async fn new_password(w: &World, b: &mut Browser, email: &str) {
    while !w.mails.to(email).is_empty() {
        w.mails.next(email).await;
    }
    assert_eq!(ask_for_mail(b, email).await, 303);
    b.follow().await.expect(200);
    let digits = w.mails.digits(email).await;
    b.submit("/code", &[("code", &digits), ("password", NEW)]).await.expect(200).code();
}

/// Many computers try passwords and ask for mails until no stranger gets any further.
async fn attack(w: &World, email: &str) {
    let mut wrong = 0;
    let mut mails = 0;
    for _ in 0..8 {
        let mut b = w.browser();
        for _ in 0..10 {
            wrong += (wrong_password(&mut b, email).await == 400) as i32;
        }
        for _ in 0..7 {
            mails += (ask_for_mail(&mut b, email).await == 303) as i32;
        }
    }
    assert_eq!((wrong, mails), (60, 12));
}

/// The same for tests about something else: one try of each kind, and then the counters are set as if there had been a thousand.
async fn as_after_an_attack(w: &World, email: &str) {
    let before = w.number("SELECT count(*) FROM limits").await;
    w.sql("CREATE TABLE before AS SELECT key FROM limits").await;
    let mut b = w.browser();
    wrong_password(&mut b, email).await;
    ask_for_mail(&mut b, email).await;
    assert_eq!(w.number("SELECT count(*) FROM limits").await, before + 4);
    w.sql("UPDATE limits SET count = 1000 WHERE key NOT IN (SELECT key FROM before); DROP TABLE before").await;
}

#[tokio::test]
async fn one_stranger_keeps_nobody_out() {
    let w = World::new().await;
    w.player("owner@example.com").await;
    w.sql("DELETE FROM limits").await;
    let mut stranger = w.browser();
    let tries: Vec<u16> = futures(12, async |_| wrong_password(&mut stranger, "owner@example.com").await).await;
    assert_eq!(tries, [[400; 10].as_slice(), &[429; 2]].concat());
    // A new cookie does not help, another computer does: that one has done nothing yet.
    stranger.cookies.clear();
    assert_eq!(wrong_password(&mut stranger, "owner@example.com").await, 429);
    w.sign_in(&mut w.browser(), "owner@example.com", PASSWORD).await.expect(200).code();

    let mails: Vec<u16> = futures(8, async |_| {
        stranger.cookies.clear();
        ask_for_mail(&mut stranger, "owner@example.com").await
    })
    .await;
    assert_eq!(mails, [[303; 6].as_slice(), &[429; 2]].concat());
    // Wrong digits of others do not count for the owner either.
    for _ in 0..3 {
        let mut b = w.browser();
        ask_for_mail(&mut b, "owner@example.com").await;
        b.follow().await;
        for _ in 0..4 {
            b.submit("/code", &[("code", "wrong!"), ("password", PASSWORD)]).await.expect(400);
        }
    }
    new_password(&w, &mut w.browser(), "owner@example.com").await;
}

async fn futures<T>(times: usize, mut one: impl AsyncFnMut(usize) -> T) -> Vec<T> {
    let mut all = Vec::new();
    for i in 0..times {
        all.push(one(i).await);
    }
    all
}

#[tokio::test]
async fn a_browser_that_knows_the_account_gets_in_during_an_attack() {
    let w = World::new().await;
    let mut p = w.player("owner@example.com").await;
    p.browser.get("/account").await;
    p.browser.submit("/account/sign-out", &[]).await.expect(200);
    w.sql("DELETE FROM limits").await;
    attack(&w, "owner@example.com").await;
    // A computer that was never here has to wait.
    w.sign_in(&mut w.browser(), "owner@example.com", PASSWORD).await.expect(429);
    assert_eq!(ask_for_mail(&mut w.browser(), "owner@example.com").await, 429);

    let mut known = p.browser.clone();
    w.sign_in(&mut known, "owner@example.com", PASSWORD).await.expect(200).code();
    // Even if the attack comes from the same network and has used up everything there.
    let mut neighbour = w.browser();
    neighbour.from = known.from.clone();
    for i in 0..41 {
        wrong_password(&mut neighbour, &format!("n{i}@example.com")).await;
    }
    assert_eq!(wrong_password(&mut neighbour, "another@example.com").await, 429);
    let mut known = p.browser.clone();
    w.sign_in(&mut known, "owner@example.com", PASSWORD).await.expect(200).code();
    let mut known = p.browser.clone();
    new_password(&w, &mut known, "owner@example.com").await;
}

#[tokio::test]
async fn a_known_browser_has_limits_of_its_own() {
    let w = World::new().await;
    let p = w.player("owner@example.com").await;
    let mut second = w.browser();
    w.sign_in(&mut second, "owner@example.com", PASSWORD).await.expect(200);
    let mut first = p.browser.clone();
    let tries: Vec<u16> = futures(11, async |_| wrong_password(&mut first, "owner@example.com").await).await;
    assert_eq!(tries, [[400; 10].as_slice(), &[429]].concat());
    let mails: Vec<u16> = futures(13, async |_| ask_for_mail(&mut first, "owner@example.com").await).await;
    assert_eq!(mails, [[303; 12].as_slice(), &[429]].concat());
    // Whoever once got in and knows the browser cookie cannot use it against the other browsers.
    w.sign_in(&mut second, "owner@example.com", PASSWORD).await.expect(200);
}

#[tokio::test]
async fn the_cookie_of_a_known_browser_is_worth_nothing_else() {
    let w = World::new().await;
    let p = w.player("owner@example.com").await;
    w.player("other@example.com").await;
    let known = p.browser.cookies["echolot-known"].clone();
    // It is no login, neither as it is nor in part.
    for value in known.split('.').chain([known.as_str()]) {
        let mut b = w.browser();
        b.cookies.insert("echolot-known".into(), known.clone());
        b.cookies.insert("echolot-login".into(), value.into());
        b.get("/account").await.expect(303);
        assert_eq!(Game::new(w.port(), value).call("GET", "/api/me", None).await.status, 401);
    }
    w.sql("DELETE FROM limits").await;
    as_after_an_attack(&w, "owner@example.com").await;
    as_after_an_attack(&w, "other@example.com").await;
    as_after_an_attack(&w, "nobody@example.com").await;
    // For every other address, with one changed character, or put together anew, its owner is a stranger like all others.
    let (front, seal) = known.rsplit_once('.').unwrap();
    let (account, browser) = front.split_once('.').unwrap();
    let last = if seal.starts_with('A') { 'B' } else { 'A' };
    for (value, email) in [
        (known.clone(), "other@example.com"),
        (known.clone(), "nobody@example.com"),
        (format!("{front}.{last}{}", &seal[1..]), "owner@example.com"),
        (format!("{account}.{}.{seal}", account), "owner@example.com"),
        (format!("{browser}.{browser}.{seal}"), "owner@example.com"),
        ("~~..~".into(), "owner@example.com"),
    ] {
        let mut b = w.browser();
        b.cookies.insert("echolot-known".into(), value.clone());
        assert_eq!(wrong_password(&mut b, email).await, 429, "{value} {email}");
    }
}

/// Two people at one computer: signing in to the one does not forget the other.
#[tokio::test]
async fn a_browser_knows_several_accounts() {
    let w = World::new().await;
    let mut b = w.player("a@example.com").await.browser;
    for email in ["b@example.com", "c@example.com"] {
        w.player(email).await;
        w.sign_in(&mut b, email, PASSWORD).await.expect(200);
    }
    w.sql("DELETE FROM limits").await;
    for email in ["a@example.com", "b@example.com"] {
        as_after_an_attack(&w, email).await;
        w.sign_in(&mut b, email, PASSWORD).await.expect(200);
    }
    // Deleting an account takes its part away and leaves the others.
    b.get("/account/delete").await;
    b.submit("/account/delete", &[("password", PASSWORD)]).await.expect(200);
    assert_eq!(b.cookies["echolot-known"].split('~').count(), 2);
}

#[tokio::test]
async fn whoever_is_signed_in_is_counted_apart() {
    let w = World::new().await;
    let mut p = w.player("owner@example.com").await;
    p.browser.cookies.remove("echolot-known");
    w.sql("DELETE FROM limits").await;
    as_after_an_attack(&w, "owner@example.com").await;
    p.browser.get("/account/password").await;
    p.browser.submit("/account/password", &[("password", PASSWORD), ("new", NEW)]).await.expect(303);
    p.browser.get("/account/email").await;
    p.browser.submit("/account/email", &[("email", "new@example.com"), ("password", NEW)]).await.expect(303);
    p.browser.get("/account/delete").await;
    for _ in 0..10 {
        p.browser.submit("/account/delete", &[("password", WRONG)]).await.expect(400);
    }
    let form = p.browser.clone();
    p.browser.submit("/account/delete", &[("password", NEW)]).await.expect(429);
    w.sql("UPDATE limits SET expires_at = now() - interval '1 second'").await;
    form.clone().submit("/account/delete", &[("password", NEW)]).await.expect(200);
}

/// Somebody who is signed in cannot send mails to all the world.
#[tokio::test]
async fn mails_for_a_new_address_are_counted_for_the_account() {
    let w = World::new().await;
    let mut p = w.player("owner@example.com").await;
    let mut all = Vec::new();
    for i in 0..7 {
        p.browser.from = format!("10.77.0.{i}");
        p.browser.get("/account/email").await;
        let fields = [("email", &*format!("n{i}@example.com")), ("password", PASSWORD)];
        all.push(p.browser.submit("/account/email", &fields).await.status);
    }
    assert_eq!(all, [303, 303, 303, 303, 303, 303, 429]);
}

#[tokio::test]
async fn limits_survive_a_restart_and_end() {
    let mut w = World::new().await;
    let p = w.player("slow@example.com").await;
    let mut b = w.browser();
    for _ in 0..10 {
        assert_eq!(wrong_password(&mut b, "slow@example.com").await, 400);
    }
    let slow = w.sign_in(&mut b, "slow@example.com", PASSWORD).await.expect(429);
    let wait: u64 = slow.header("retry-after").parse().unwrap();
    assert!((800..=900).contains(&wait), "{wait}");
    // A restart does not reset it, whoever is signed in already notices nothing.
    let second = w.start(&[]).await;
    let mut there = Browser::new(w.services[second].port);
    there.from = b.from.clone();
    w.sign_in(&mut there, "slow@example.com", PASSWORD).await.expect(429);
    p.game.call("GET", "/api/me", None).await.expect(200);
    // The way in at once: a new password.
    new_password(&w, &mut b, "slow@example.com").await;
    p.game.call("GET", "/api/me", None).await.expect(401);
    b.cookies.clear();
    w.sign_in(&mut b, "slow@example.com", PASSWORD).await.expect(400);
    w.sign_in(&mut b, "slow@example.com", NEW).await.expect(200).code();
    // Or patience.
    b.cookies.clear();
    for _ in 0..11 {
        wrong_password(&mut b, "slow@example.com").await;
    }
    w.sql("UPDATE limits SET expires_at = now() - interval '1 second'").await;
    w.sign_in(&mut b, "slow@example.com", NEW).await.expect(200).code();
}

/// The right password takes back what it was counted for, so that signing in often is no attack.
#[tokio::test]
async fn right_passwords_do_not_count() {
    let w = World::new().await;
    w.player("often@example.com").await;
    let mut b = w.browser();
    for _ in 0..12 {
        b.cookies.clear();
        w.sign_in(&mut b, "often@example.com", PASSWORD).await.expect(200);
    }
    assert_eq!(w.number("SELECT coalesce(sum(count), 0) FROM limits WHERE expires_at < now() + interval '2 hours'").await, 0);
}

#[tokio::test]
async fn one_computer_cannot_try_many_accounts() {
    let w = World::new().await;
    let mut b = w.browser();
    let all = futures(41, async |i| wrong_password(&mut b, &format!("n{i}@example.com")).await).await;
    assert_eq!(all, [[400; 40].as_slice(), &[429]].concat());
    // The header of the proxy counts by its last entry: what the player writes in front changes nothing.
    b.from = format!("1.2.3.4, {}", b.from);
    assert_eq!(wrong_password(&mut b, "again@example.com").await, 429);
    assert_eq!(wrong_password(&mut w.browser(), "again@example.com").await, 400);
}

#[tokio::test]
async fn without_a_trusted_proxy_the_header_is_worth_nothing() {
    let mut w = World::empty().await;
    w.start(&[("TRUSTED_PROXY", "192.0.2.1")]).await;
    let all = futures(41, async |i| wrong_password(&mut w.browser(), &format!("n{i}@example.com")).await).await;
    assert_eq!(all[40], 429);
}
