//! Starting, stopping, clearing away, and a database that goes away.

use std::time::Duration;

use serde_json::json;
use sqlx::{AssertSqlSafe, ConnectOptions};

use crate::kit::*;

/// Runs the service until it gives up and returns what it says.
async fn refusal(w: &World, extra: &[(&str, &str)]) -> String {
    let mut command = w.command(free_port(), extra);
    let run = tokio::task::spawn_blocking(move || command.output().unwrap());
    let out = tokio::time::timeout(Duration::from_secs(40), run).await.expect("it started").unwrap();
    assert!(!out.status.success());
    let text = String::from_utf8(out.stderr).unwrap();
    assert_eq!(text.lines().count(), 1, "one clear sentence: {text}");
    text
}

#[tokio::test]
async fn it_does_not_start_if_the_rules_do_not_hold() {
    let w = World::new().await;
    let admin = w.base.clone().database(&w.name).to_url_lossy().to_string();
    assert!(refusal(&w, &[("DATABASE_URL", &admin)]).await.contains("superuser"));
    assert!(refusal(&w, &[("DATABASE_URL", &w.url("echolot_owner"))]).await.contains("owns the table"));

    // A role of its own for this test: the others share echolot_app.
    let role = format!("{}_bypass", w.name);
    w.sql(&format!("CREATE ROLE {role} LOGIN BYPASSRLS PASSWORD 'test-app'")).await;
    let url = w.url("echolot_app").replace("echolot_app", &role);
    let text = refusal(&w, &[("DATABASE_URL", &url)]).await;
    w.sql(&format!(
        "ALTER ROLE {role} NOBYPASSRLS; GRANT USAGE ON SCHEMA echolot TO {role}; GRANT SELECT ON echolot.migrations TO {role}"
    ))
    .await;
    let list = refusal(&w, &[("DATABASE_URL", &url)]).await;
    w.sql(&format!("DROP OWNED BY {role}; DROP ROLE {role}")).await;
    assert!(text.contains("BYPASSRLS"), "{text}");
    assert!(list.contains("migrations"), "{list}");

    for (change, back) in [
        ("ALTER TABLE saves NO FORCE ROW LEVEL SECURITY", "ALTER TABLE saves FORCE ROW LEVEL SECURITY"),
        ("ALTER TABLE saves DISABLE ROW LEVEL SECURITY", "ALTER TABLE saves ENABLE ROW LEVEL SECURITY"),
        ("CREATE TABLE echolot.forgotten (x int)", "DROP TABLE echolot.forgotten"),
    ] {
        w.sql(change).await;
        assert!(refusal(&w, &[]).await.contains("row level security"), "{change}");
        w.sql(back).await;
    }
}

#[tokio::test]
async fn it_does_not_start_without_its_settings() {
    let w = World::empty().await;
    assert!(refusal(&w, &[("PASS_SECRET", "short")]).await.contains("PASS_SECRET"));
    let public = [("PUBLIC_URL", "https://login.example.com"), ("SMTP_HOST", "")];
    assert!(refusal(&w, &public).await.contains("SMTP_HOST"));
    let wrong = w.url("echolot_owner").replace("test-owner", "wrong-password");
    let text = refusal(&w, &[("OWNER_DATABASE_URL", &wrong)]).await;
    assert!(text.contains("OWNER_DATABASE_URL") && text.contains("refuses") && !text.contains("wrong-password"), "{text}");
    let other = refusal(&w, &[("OWNER_DATABASE_URL", &w.url("echolot_owner").replace(&w.name, "no_such_database"))]).await;
    assert!(other.contains("does not exist"), "{other}");
}

#[tokio::test]
async fn two_instances_start_at_once_and_share_everything() {
    let mut w = World::empty().await;
    let (port, second) = (free_port(), free_port());
    let mut children: Vec<_> = [port, second].map(|p| w.command(p, &[]).spawn().unwrap()).into();
    for port in [port, second] {
        for i in 0.. {
            assert!(i < 200, "it does not start");
            if http(port, "GET", "/healthz", &[], b"").await.is_ok_and(|a| a.status == 200) {
                break;
            }
            tokio::time::sleep(Duration::from_millis(50)).await;
        }
    }
    assert_eq!(w.number("SELECT count(*) FROM migrations").await, 1);
    for mut child in children.drain(..) {
        child.kill().unwrap();
        child.wait().unwrap();
    }

    w.start(&[]).await;
    let other = w.start(&[]).await;
    let p = w.player("both@example.com").await;
    let there = Game { port: w.services[other].port, ..p.game.clone() };
    let (first, late) = (uuid(), uuid());
    p.game.claim(&first).await.expect(200);
    there.claim(&late).await.expect(202);
    assert_eq!(p.game.ask(&first).await.json()["wanted"], true);
}

#[tokio::test]
async fn the_database_goes_away_and_comes_back() {
    let w = World::new().await;
    let p = w.player("gone@example.com").await;
    let mut admin = w.base.connect().await.unwrap();
    let name = &w.name;
    let away = format!(
        "ALTER DATABASE {name} ALLOW_CONNECTIONS false; SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{name}'"
    );
    sqlx::raw_sql(AssertSqlSafe(away)).execute(&mut admin).await.unwrap();
    assert_eq!(p.game.call("GET", "/api/me", None).await.expect(503).json(), json!({ "error": "unavailable" }));
    http(w.port(), "GET", "/healthz", &[], b"").await.unwrap().expect(503);
    let page = w.browser().get("/sign-in").await.expect(200);
    assert!(page.body.contains("Sign in"));
    let mut b = p.browser.clone();
    assert!(b.get("/account").await.expect(503).body.contains("Not right now"));

    sqlx::raw_sql(AssertSqlSafe(format!("ALTER DATABASE {name} ALLOW_CONNECTIONS true"))).execute(&mut admin).await.unwrap();
    p.game.call("GET", "/api/me", None).await.expect(200);
    http(w.port(), "GET", "/healthz", &[], b"").await.unwrap().expect(200);
    // The log names the fault and nobody's data.
    let log = w.log(0);
    assert!(log.contains("failed") && !log.contains("example.com:") && !log.contains("gone@"), "{log}");
}

#[tokio::test]
async fn clearing_away() {
    let mut w = World::new().await;
    for email in
        ["fresh@example.com", "quiet@example.com", "warned@example.com", "unwarned@example.com", "justwarned@example.com"]
    {
        w.player(email).await;
    }
    w.sql(
        "UPDATE accounts SET seen_at = now() - interval '701 days' WHERE email LIKE 'quiet%';
         UPDATE accounts SET seen_at = now() - interval '731 days', reminded_at = now() - interval '31 days' WHERE email LIKE 'warned%';
         UPDATE accounts SET seen_at = now() - interval '800 days' WHERE email LIKE 'unwarned%';
         UPDATE accounts SET seen_at = now() - interval '731 days', reminded_at = now() - interval '29 days' WHERE email LIKE 'justwarned%';
         INSERT INTO save_history (id, account_id, slot, version, data, played_at, written_by, why, kept_at)
           SELECT gen_random_uuid(), id, 'journey', gen_random_uuid(), '{}', now(), 'godot', why, now() - days * interval '1 day'
           FROM accounts, (VALUES ('aside', 91), ('new', 91), ('hour', 91), ('aside', 89)) AS v (why, days) WHERE email LIKE 'fresh%';
         UPDATE sessions SET expires_at = now() - interval '1 second' WHERE account_id = (SELECT id FROM accounts WHERE email LIKE 'fresh%');
         UPDATE limits SET expires_at = now() - interval '1 second';
         INSERT INTO mail_codes (secret, purpose, email, lang, expires_at) VALUES ('x', 'sign-up', 'x@y.de', 'de', now() - interval '1 second')",
    )
    .await;
    // It clears away when it starts, and then every hour.
    w.start(&[]).await;
    let mut mails = [w.mails.next("quiet@example.com").await, w.mails.next("unwarned@example.com").await];
    assert!(mails.iter_mut().all(|m| m.contains("30 days")));
    tokio::time::sleep(Duration::from_millis(500)).await;
    let left: Vec<String> = sqlx::query_scalar("SELECT email FROM accounts ORDER BY 1").fetch_all(&w.db).await.unwrap();
    assert_eq!(left, ["fresh@example.com", "justwarned@example.com", "quiet@example.com", "unwarned@example.com"]);
    assert_eq!(w.number("SELECT count(*) FROM accounts WHERE reminded_at > now() - interval '1 minute'").await, 2);
    let kept: Vec<String> = sqlx::query_scalar("SELECT why FROM save_history ORDER BY 1").fetch_all(&w.db).await.unwrap();
    assert_eq!(kept, ["aside", "hour"]);
    assert_eq!(w.number("SELECT count(*) FROM sessions WHERE expires_at < now()").await, 0);
    assert_eq!(w.number("SELECT (SELECT count(*) FROM limits) + (SELECT count(*) FROM mail_codes)").await, 0);
    // Nobody gets the mail twice.
    w.start(&[]).await;
    tokio::time::sleep(Duration::from_millis(700)).await;
    assert!(w.mails.to("quiet@example.com").is_empty());
}

#[tokio::test]
async fn the_log_says_nothing_about_anybody() {
    let mut w = World::empty().await;
    w.start(&[("SMTP_HOST", "")]).await;
    let mut b = w.browser();
    b.get(&goal("/sign-up")).await;
    b.submit("/sign-up", &[("email", "johanna@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await;
    let mut digits = None;
    for _ in 0..100 {
        digits = w.log(0).split("the digits are ").nth(1).map(|t| t[..6].to_owned());
        if digits.is_some() {
            break;
        }
        tokio::time::sleep(Duration::from_millis(20)).await;
    }
    let digits = digits.expect("without a mail server the digits are in the log");
    let code = b.submit("/code", &[("code", &digits)]).await.expect(200).code();
    let game = w.exchange(&code).await;
    game.claim(&uuid()).await.expect(200);
    let log = w.log(0);
    assert!(log.contains("j…@example.com"));
    for secret in ["johanna", PASSWORD, &code, &game.token, &b.from, &game.account] {
        assert!(!log.contains(secret), "{secret}");
    }

    // With a mail server that does not answer it only says that much.
    let silent = w.start(&[("SMTP_PORT", &free_port().to_string())]).await;
    let mut b = Browser::new(w.services[silent].port);
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", "berta@example.com"), ("password", PASSWORD)]).await.expect(303);
    tokio::time::sleep(Duration::from_millis(500)).await;
    let log = w.log(silent);
    assert!(log.contains("A mail could not be sent") && !log.contains("example.com:") && !log.contains("berta"), "{log}");
}

#[tokio::test]
async fn it_ends_when_it_is_told_to() {
    let mut w = World::new().await;
    let health = std::process::Command::new(env!("CARGO_BIN_EXE_echolot-login"))
        .arg("--health")
        .env("PORT", w.port().to_string())
        .status();
    assert!(health.unwrap().success());
    // And it notices when nobody is there.
    let mut nobody = std::process::Command::new(env!("CARGO_BIN_EXE_echolot-login"));
    assert!(!nobody.arg("--health").env("PORT", free_port().to_string()).status().unwrap().success());
    // A line that says nothing does not hold it up.
    let _idle = tokio::net::TcpStream::connect(("127.0.0.1", w.port())).await.unwrap();
    let id = w.services[0].child.id().to_string();
    assert!(std::process::Command::new("kill").arg(&id).status().unwrap().success());
    for _ in 0..150 {
        if let Some(status) = w.services[0].child.try_wait().unwrap() {
            assert!(status.success());
            return;
        }
        tokio::time::sleep(Duration::from_millis(100)).await;
    }
    panic!("still running");
}
