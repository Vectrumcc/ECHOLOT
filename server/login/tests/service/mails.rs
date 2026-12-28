//! Mail servers that are slow, say "later" or refuse somebody: nobody else notices.

use std::time::{Duration, Instant};

use crate::kit::*;

const LATER: &str = "450 4.2.0 try again later\r\n";
const NEVER: &str = "550 5.1.1 nobody here\r\n";

async fn sign_up(w: &World, email: &str) -> Browser {
    let mut b = w.browser();
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", email), ("password", PASSWORD)]).await.expect(303);
    b.follow().await;
    b
}

#[tokio::test]
async fn slow_receivers_hold_up_nobody() {
    let w = World::new().await;
    w.mails.mood("slow", 15, "250 ok\r\n");
    w.mails.mood("later", 0, LATER);
    for i in 0..3 {
        sign_up(&w, &format!("slow{i}@example.com")).await;
        sign_up(&w, &format!("later{i}@example.com")).await;
    }
    let start = Instant::now();
    sign_up(&w, "next@example.com").await;
    w.mails.digits("next@example.com").await;
    assert!(start.elapsed() < Duration::from_secs(3), "{:?}", start.elapsed());
}

/// Many mail servers let a stranger wait at the first mail and take the second.
#[tokio::test]
async fn whoever_says_later_gets_it_later() {
    let w = World::new().await;
    w.mails.mood("grey", 0, LATER);
    w.mails.mood("gone", 0, NEVER);
    let mut b = sign_up(&w, "grey@example.com").await;
    sign_up(&w, "gone@example.com").await;
    tokio::time::sleep(Duration::from_secs(1)).await;
    assert_eq!((w.mails.asked("grey@example.com"), w.mails.asked("gone@example.com")), (1, 1));
    w.mails.mood("grey", 0, "250 ok\r\n");
    tokio::time::sleep(Duration::from_secs(8)).await;
    let digits = w.mails.digits("grey@example.com").await;
    b.submit("/code", &[("code", &digits)]).await.expect(303);
    // A clear no is not asked again.
    assert_eq!((w.mails.asked("grey@example.com"), w.mails.asked("gone@example.com")), (2, 1));
    let log = w.log(0);
    assert!(log.contains("error 450") && log.contains("error 550") && !log.contains("@example.com"), "{log}");
}

#[tokio::test]
async fn one_refused_reminder_holds_up_no_other() {
    let mut w = World::new().await;
    w.sql(
        "INSERT INTO accounts (id, email, email_key, password, lang, seen_at)
         SELECT ('00000000-0000-4000-8000-00000000000' || i)::uuid, e, e, 'x', 'en', now() - interval '701 days'
         FROM unnest(ARRAY['later@example.com', 'gone@example.com', 'slow@example.com', 'last@example.com']) WITH ORDINALITY AS t (e, i)",
    )
    .await;
    w.mails.mood("later", 0, LATER);
    w.mails.mood("gone", 0, NEVER);
    w.mails.mood("slow", 3, "250 ok\r\n");
    w.start(&[]).await;
    tokio::time::sleep(Duration::from_millis(1500)).await;
    assert_eq!(w.mails.asked("slow@example.com"), 1);
    let open = "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND usename = 'echolot_owner' AND state LIKE 'idle in%'";
    assert_eq!(w.number(open).await, 0, "a transaction is open while a mail is on its way");
    w.mails.next("slow@example.com").await;
    w.mails.next("last@example.com").await;
    tokio::time::sleep(Duration::from_millis(500)).await;
    let reminded: Vec<String> = sqlx::query_scalar("SELECT email FROM accounts WHERE reminded_at IS NOT NULL ORDER BY id")
        .fetch_all(&w.db)
        .await
        .unwrap();
    // Whoever has no mailbox any more counts as reminded, whoever says "later" is asked again in an hour.
    assert_eq!(reminded, ["gone@example.com", "slow@example.com", "last@example.com"]);
    w.mails.mood("later", 0, "250 ok\r\n");
    w.start(&[]).await;
    w.mails.next("later@example.com").await;
}

/// Two instances clear away at the same moment: one mail for each.
#[tokio::test]
async fn nobody_is_reminded_twice() {
    let mut w = World::new().await;
    w.sql(
        "INSERT INTO accounts (id, email, email_key, password, lang, seen_at)
         SELECT gen_random_uuid(), e, e, 'x', 'en', now() - interval '701 days' FROM (SELECT 'p' || i || '@example.com' AS e FROM generate_series(1, 5) i) t",
    )
    .await;
    w.mails.mood("p", 1, "250 ok\r\n");
    w.start(&[]).await;
    w.start(&[]).await;
    for i in 1..=5 {
        w.mails.next(&format!("p{i}@example.com")).await;
    }
    tokio::time::sleep(Duration::from_secs(2)).await;
    assert_eq!((1..=5).map(|i| w.mails.asked(&format!("p{i}@example.com"))).sum::<usize>(), 5);
}

/// If the mail server refuses everybody, the fault is ours: then nobody has been warned, and nobody may be deleted for it.
#[tokio::test]
async fn a_mail_server_that_refuses_everything_warns_nobody() {
    let mut w = World::new().await;
    w.sql(
        "INSERT INTO accounts (id, email, email_key, password, lang, seen_at)
         SELECT gen_random_uuid(), e, e, 'x', 'en', now() - interval '731 days' FROM unnest(ARRAY['a@example.com', 'b@example.com']) e",
    )
    .await;
    w.mails.mood("", 0, "535 5.7.8 wrong password\r\n");
    w.start(&[]).await;
    tokio::time::sleep(Duration::from_secs(2)).await;
    assert_eq!((w.mails.asked("a@example.com"), w.mails.asked("b@example.com")), (1, 1));
    assert_eq!(w.number("SELECT count(*) FROM accounts WHERE reminded_at IS NULL").await, 2);
}
