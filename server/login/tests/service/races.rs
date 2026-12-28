//! Many things at the same moment for one account: nothing may wait for each other in a circle.

use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use serde_json::json;

use crate::kit::*;

const NEW: &str = "ganz neues Passwort";

/// A game that uploads to one slot as fast as it can, claims the turn again and again, and sets saves aside, until it is told to stop.
async fn busy(game: Game, slot: &'static str, turn: String, stop: Arc<AtomicBool>) {
    let large = "x".repeat(50_000);
    let data = if slot == "crews" { json!([large]) } else { json!({ "x": large }) };
    let mut base = None;
    while !stop.load(Ordering::Relaxed) {
        let version = uuid();
        let status = game.put(slot, upload(&turn, base.as_deref(), &version, data.clone())).await.status;
        if status == 200 {
            base = Some(version);
        }
        if slot != "crews" {
            let lost = json!({ "version": uuid(), "played_at": 5, "data": {} });
            game.call("POST", &format!("/api/saves/{slot}/earlier"), Some(lost)).await;
        }
        if status == 401 {
            return;
        }
        game.claim(&turn).await;
    }
}

#[tokio::test(flavor = "multi_thread", worker_threads = 4)]
async fn whatever_ends_sessions_gets_along_with_uploads() {
    let w = Arc::new(World::new().await);
    let mut all = Vec::new();
    for (k, what) in ["delete", "password", "everywhere", "sign-out", "forgot", "game", "sign-in"].into_iter().enumerate() {
        for i in 0..4 {
            let w = w.clone();
            all.push(tokio::spawn(async move {
                // Not all at once, otherwise they mostly wait for passwords.
                tokio::time::sleep(Duration::from_millis((k * 300 + i * 50) as u64)).await;
                end_sessions(&w, what, &format!("{what}{i}@example.com")).await;
            }));
        }
    }
    for one in all {
        one.await.unwrap();
    }
    let log = w.log(0);
    assert!(!log.contains("failed"), "{log}");
}

async fn end_sessions(w: &World, what: &str, email: &str) {
    let mut p = w.player(email).await;
    let turn = uuid();
    p.game.claim(&turn).await.expect(200);
    // Everybody was here long ago, so that the next requests also have to note that they are here again.
    let old = "UPDATE sessions SET used_at = now() - interval '2 hours' WHERE account_id = ";
    w.sql(&format!("{old}'{}'", p.game.account)).await;
    w.sql(&format!("UPDATE accounts SET seen_at = now() - interval '2 days' WHERE id = '{}'", p.game.account)).await;
    let b = &mut p.browser;
    let mut digits = String::new();
    match what {
        "delete" | "password" => _ = b.get(&format!("/account/{what}")).await.expect(200),
        "forgot" => {
            b.get(&goal("/forgot")).await;
            b.submit("/forgot", &[("email", email)]).await.expect(303);
            b.follow().await;
            digits = w.mails.digits(email).await;
        }
        "sign-in" => _ = b.get("/sign-in").await,
        _ => _ = b.get("/account").await.expect(200),
    }
    let stop = Arc::new(AtomicBool::new(false));
    let games: Vec<_> =
        ["journey", "crew", "crews"].map(|slot| tokio::spawn(busy(p.game.clone(), slot, turn.clone(), stop.clone()))).into();
    tokio::time::sleep(Duration::from_millis(300)).await;
    let answer = match what {
        "delete" => b.submit("/account/delete", &[("password", PASSWORD)]).await.expect(200),
        "password" => b.submit("/account/password", &[("password", PASSWORD), ("new", NEW)]).await.expect(303),
        "everywhere" => b.submit("/account/sign-out-everywhere", &[]).await.expect(200),
        "sign-out" => b.submit("/account/sign-out", &[]).await.expect(200),
        "forgot" => b.submit("/code", &[("code", &digits), ("password", NEW)]).await.expect(200),
        "sign-in" => b.submit("/sign-in", &[("email", email), ("password", PASSWORD)]).await.expect(303),
        _ => p.game.call("POST", "/api/sign-out", None).await.expect(204),
    };
    drop(answer);
    tokio::time::sleep(Duration::from_millis(300)).await;
    stop.store(true, Ordering::Relaxed);
    for game in games {
        game.await.unwrap();
    }
}

/// More at once than there are connections to the database.
#[tokio::test(flavor = "multi_thread", worker_threads = 4)]
async fn many_new_addresses_at_the_same_moment() {
    let w = World::new().await;
    let mut ready = Vec::new();
    for i in 0..30 {
        let mut b = w.player(&format!("old{i}@example.com")).await.browser;
        let new = format!("new{i}@example.com");
        b.get("/account/email").await;
        b.submit("/account/email", &[("email", &new), ("password", PASSWORD)]).await.expect(303);
        b.follow().await;
        ready.push((b, w.mails.digits(&new).await));
    }
    let start = std::time::Instant::now();
    let all: Vec<_> = ready
        .into_iter()
        .map(|(mut b, d)| tokio::spawn(async move { b.submit("/code", &[("code", &d)]).await.status }))
        .collect();
    for one in all {
        assert_eq!(one.await.unwrap(), 303);
    }
    assert!(start.elapsed() < Duration::from_secs(3), "{:?}", start.elapsed());
    assert!(!w.log(0).contains("failed"), "{}", w.log(0));
}
