//! Past the service, with plain SQL as echolot_app: the database itself keeps the players apart.

use serde_json::json;
use sqlx::postgres::{PgConnection, PgPoolOptions};
use sqlx::{AssertSqlSafe, Connection};

use crate::kit::*;

/// Every table with the column that says whose row it is. A new table has to be added here, with an answer to that question.
const TABLES: &[(&str, &str)] = &[
    ("accounts", "id"),
    ("limits", ""),
    ("login_codes", "account_id"),
    ("mail_codes", ""),
    ("plays", "account_id"),
    ("save_history", "account_id"),
    ("saves", "account_id"),
    ("sessions", "account_id"),
];

/// Two players with a row in every table.
async fn two_players() -> (World, String, String) {
    let w = World::new().await;
    let mut ids = Vec::new();
    for email in ["a@example.com", "b@example.com"] {
        let mut p = w.player(email).await;
        let turn = uuid();
        p.game.claim(&turn).await.expect(200);
        p.game.save(&turn, "journey", None, json!({ "of": email })).await;
        let lost = json!({ "version": uuid(), "played_at": 5, "data": {} });
        p.game.call("POST", "/api/saves/journey/earlier", Some(lost)).await.expect(204);
        p.browser.get(&authorize("godot", CALLBACK)).await;
        p.browser.submit("/continue", &[]).await.expect(200);
        let mut b = w.browser();
        b.get("/forgot").await;
        b.submit("/forgot", &[("email", email)]).await.expect(303);
        ids.push(p.game.account);
    }
    let b = ids.pop().unwrap();
    (w, ids.pop().unwrap(), b)
}

async fn count(c: &mut PgConnection, sql: &str) -> i64 {
    sqlx::query_scalar(AssertSqlSafe(sql.to_owned())).fetch_one(c).await.unwrap_or_else(|e| panic!("{sql}: {e}"))
}

async fn run(c: &mut PgConnection, sql: &str) -> sqlx::Result<u64> {
    Ok(sqlx::raw_sql(AssertSqlSafe(sql.to_owned())).execute(c).await?.rows_affected())
}

async fn app(w: &World) -> PgConnection {
    let mut c = PgConnection::connect(&w.url("echolot_app")).await.unwrap();
    run(&mut c, "SET search_path = echolot").await.unwrap();
    c
}

#[tokio::test]
async fn every_table_has_rules() {
    let w = World::new().await;
    let found: Vec<(String, bool, i64)> = sqlx::query_as(
        "SELECT c.relname::text, c.relrowsecurity AND c.relforcerowsecurity,
                (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid)
         FROM pg_class c WHERE c.relnamespace = 'echolot'::regnamespace AND c.relkind NOT IN ('i', 'I', 't') AND c.relname <> 'migrations' ORDER BY 1",
    )
    .fetch_all(&w.db)
    .await
    .unwrap();
    let names: Vec<&str> = found.iter().map(|f| f.0.as_str()).collect();
    assert_eq!(names, TABLES.iter().map(|t| t.0).collect::<Vec<_>>(), "a new table needs rules and a place in this list");
    for (name, forced, policies) in &found {
        assert!(*forced && *policies > 0, "{name}");
    }
    let mut c = app(&w).await;
    assert!(run(&mut c, "SELECT * FROM migrations").await.is_err());
    for sql in [
        "CREATE TABLE mine (x int)",
        "ALTER TABLE saves DISABLE ROW LEVEL SECURITY",
        "DROP POLICY own ON saves",
        "SET ROLE echolot_owner",
        "TRUNCATE saves",
    ] {
        assert!(run(&mut c, sql).await.is_err(), "{sql}");
    }
}

#[tokio::test]
async fn nobody_reaches_the_rows_of_others() {
    let (w, a, b) = two_players().await;
    let mut c = app(&w).await;
    for (table, owner) in TABLES {
        let there = w.number(&format!("SELECT count(*) FROM {table}")).await;
        assert!(there >= 2, "{table} is empty, so this test proves nothing");

        // Without an account and without a key there is nothing at all.
        assert_eq!(count(&mut c, &format!("SELECT count(*) FROM {table}")).await, 0, "{table}");
        assert_eq!(run(&mut c, &format!("DELETE FROM {table}")).await.unwrap(), 0, "{table}");

        run(&mut c, &format!("BEGIN; SELECT set_config('echolot.account', '{a}', true)")).await.unwrap();
        if owner.is_empty() {
            // These belong to a key and to nobody's account.
            assert_eq!(count(&mut c, &format!("SELECT count(*) FROM {table}")).await, 0, "{table}");
            assert_eq!(run(&mut c, &format!("DELETE FROM {table}")).await.unwrap(), 0, "{table}");
            run(&mut c, "ROLLBACK").await.unwrap();
            continue;
        }
        assert!(count(&mut c, &format!("SELECT count(*) FROM {table}")).await > 0, "{table}");
        assert_eq!(count(&mut c, &format!("SELECT count(*) FROM {table} WHERE {owner} <> '{a}'")).await, 0, "{table}");
        assert_eq!(
            run(&mut c, &format!("UPDATE {table} SET {owner} = {owner} WHERE {owner} = '{b}'")).await.unwrap(),
            0,
            "{table}"
        );
        assert_eq!(run(&mut c, &format!("DELETE FROM {table} WHERE {owner} = '{b}'")).await.unwrap(), 0, "{table}");
        // Neither handing a row of one's own over nor making one in the name of the other.
        let handed = run(&mut c, &format!("UPDATE {table} SET {owner} = '{b}'")).await.unwrap_err();
        assert!(handed.to_string().contains("row-level security"), "{table}: {handed}");
        run(&mut c, "ROLLBACK").await.unwrap();
        run(&mut c, &format!("BEGIN; SELECT set_config('echolot.account', '{a}', true)")).await.unwrap();
        run(&mut c, &format!("CREATE TEMP TABLE copy ON COMMIT DROP AS SELECT * FROM {table}; UPDATE copy SET {owner} = '{b}'"))
            .await
            .unwrap();
        let forged = run(&mut c, &format!("INSERT INTO {table} SELECT * FROM copy")).await.unwrap_err();
        assert!(forged.to_string().contains("row-level security"), "{table}: {forged}");
        run(&mut c, "ROLLBACK").await.unwrap();
    }
}

#[tokio::test]
async fn a_key_opens_one_row() {
    let (w, a, _) = two_players().await;
    let mut c = app(&w).await;
    for (table, column) in
        [("accounts", "email_key"), ("sessions", "token"), ("login_codes", "code"), ("mail_codes", "secret"), ("limits", "key")]
    {
        let key: String =
            sqlx::query_scalar(AssertSqlSafe(format!("SELECT {column} FROM {table} LIMIT 1"))).fetch_one(&w.db).await.unwrap();
        run(&mut c, &format!("BEGIN; SELECT set_config('echolot.key', '{key}', true)")).await.unwrap();
        assert_eq!(count(&mut c, &format!("SELECT count(*) FROM {table}")).await, 1, "{table}");
        if ["accounts", "sessions"].contains(&table) {
            // Knowing an address or a token is enough to look, not to change.
            assert_eq!(run(&mut c, &format!("UPDATE {table} SET {column} = 'x'")).await.unwrap(), 0, "{table}");
            assert_eq!(run(&mut c, &format!("DELETE FROM {table}")).await.unwrap(), 0, "{table}");
        }
        assert_eq!(count(&mut c, "SELECT count(*) FROM saves").await, 0);
        run(&mut c, "ROLLBACK").await.unwrap();
    }
    run(&mut c, &format!("BEGIN; SELECT set_config('echolot.key', '{a}', true)")).await.unwrap();
    assert_eq!(count(&mut c, "SELECT count(*) FROM saves").await, 0);
}

#[tokio::test]
async fn a_used_connection_has_forgotten_the_player_before() {
    let (w, a, _) = two_players().await;
    let pool = PgPoolOptions::new().max_connections(1).connect(&w.url("echolot_app")).await.unwrap();
    for end in ["COMMIT", "ROLLBACK", "fail"] {
        let mut tx = pool.begin().await.unwrap();
        sqlx::query("SELECT set_config('echolot.account', $1, true), set_config('echolot.key', 'a@example.com', true)")
            .bind(&a)
            .execute(&mut *tx)
            .await
            .unwrap();
        let mine: i64 = sqlx::query_scalar("SELECT count(*) FROM echolot.saves").fetch_one(&mut *tx).await.unwrap();
        assert_eq!(mine, 1);
        match end {
            "COMMIT" => tx.commit().await.unwrap(),
            "ROLLBACK" => tx.rollback().await.unwrap(),
            _ => {
                sqlx::query("SELECT 1 / 0").execute(&mut *tx).await.unwrap_err();
                drop(tx);
            }
        }
        for table in ["saves", "accounts", "sessions"] {
            let left: i64 = sqlx::query_scalar(AssertSqlSafe(format!("SELECT count(*) FROM echolot.{table}")))
                .fetch_one(&pool)
                .await
                .unwrap();
            assert_eq!(left, 0, "{table} after {end}");
        }
    }
}

#[tokio::test]
async fn housekeeping_sees_only_what_has_expired() {
    let (w, ..) = two_players().await;
    let mut c = PgConnection::connect(&w.url("echolot_owner")).await.unwrap();
    run(&mut c, "SET search_path = echolot").await.unwrap();
    for (table, _) in TABLES {
        assert_eq!(count(&mut c, &format!("SELECT count(*) FROM {table}")).await, 0, "{table}");
    }
}

#[tokio::test]
async fn only_hashes_are_kept() {
    let w = World::new().await;
    let mut p = w.player("hash@example.com").await;
    p.browser.get(&authorize("godot", CALLBACK)).await;
    let code = p.browser.submit("/continue", &[]).await.code();
    let mut b = w.browser();
    b.get("/forgot").await;
    b.submit("/forgot", &[("email", "hash@example.com")]).await.expect(303);
    let digits = w.mails.digits("hash@example.com").await;
    let mut secrets = vec![PASSWORD.to_owned(), code, p.game.token.clone(), digits];
    secrets.extend(p.browser.cookies.values().cloned());
    secrets.extend(b.cookies.values().cloned());
    for (table, _) in TABLES {
        let rows: Vec<String> =
            sqlx::query_scalar(AssertSqlSafe(format!("SELECT t::text FROM {table} AS t"))).fetch_all(&w.db).await.unwrap();
        for secret in &secrets {
            // Six digits can be part of a time by chance, so only whole fields count for them.
            let found = rows.iter().any(|r| {
                if secret.len() == 6 { r.split(['(', ',', ')']).any(|f| f == secret) } else { r.contains(secret.as_str()) }
            });
            assert!(!found, "{table}");
        }
    }
}

/// Every address of the interface, with the session of A and everything that A could know of B.
#[tokio::test]
async fn over_http_nobody_reaches_the_data_of_others() {
    let w = World::new().await;
    let mut a = w.player("a@example.com").await;
    let b = w.player("b@example.com").await;
    let (ta, tb) = (uuid(), uuid());
    a.game.claim(&ta).await.expect(200);
    b.game.claim(&tb).await.expect(200);
    let vb = b.game.save(&tb, "journey", None, json!({ "secret": "of b" })).await;
    let lost = json!({ "version": uuid(), "played_at": 5, "data": { "secret": "earlier of b" } });
    b.game.call("POST", "/api/saves/journey/earlier", Some(lost)).await.expect(204);
    let earlier: String = sqlx::query_scalar("SELECT id::text FROM save_history").fetch_one(&w.db).await.unwrap();
    let state = async || -> String {
        let sql = "SELECT string_agg(t, '|') FROM (
             SELECT s::text AS t FROM saves s WHERE account_id = $1::uuid UNION ALL SELECT h::text FROM save_history h WHERE account_id = $1::uuid
             UNION ALL SELECT turn::text || coalesce(wanted_by::text, '-') FROM plays WHERE account_id = $1::uuid
             UNION ALL SELECT id::text FROM sessions WHERE account_id = $1::uuid UNION ALL SELECT email || password FROM accounts WHERE id = $1::uuid
             ORDER BY 1) AS x";
        sqlx::query_scalar(sql).bind(&b.game.account).fetch_one(&w.db).await.unwrap()
    };
    let before = state().await;

    let g = &a.game;
    let mut answers = vec![
        g.call("GET", "/api/me", None).await.expect(200),
        g.call("GET", "/api/time", None).await.expect(200),
        g.call("GET", "/api/pass", None).await.expect(200),
        g.ask(&tb).await.expect(410),
        g.let_go(&tb).await.expect(204),
        g.put("journey", upload(&tb, Some(&vb), &uuid(), json!({ "of": "a" }))).await.expect(410),
        g.put("journey", upload(&ta, Some(&vb), &uuid(), json!({ "of": "a" }))).await.expect(409),
        g.put("journey", upload(&ta, None, &vb, json!({ "of": "a" }))).await.expect(200),
        g.call("POST", "/api/saves/journey/earlier", Some(json!({ "version": vb, "played_at": 5, "data": {} })))
            .await
            .expect(204),
        // The turn of B, claimed by A: a turn of A that happens to have the same name.
        g.claim(&tb).await.expect(202),
    ];
    let page = &mut a.browser;
    answers.push(page.get("/account").await.expect(200));
    let (action, hidden) = page.form("/account/restore", 0);
    answers.push(page.send(&action, &hidden[..1], &[("id", &earlier)]).await.expect(404));
    answers.push(page.get("/account/data").await.expect(200));
    answers.push(g.call("POST", "/api/sign-out", None).await.expect(204));
    for answer in &answers {
        assert!(
            !answer.body.contains("of b") && !answer.body.contains("b@") && !answer.body.contains(&b.game.account),
            "{}",
            answer.body
        );
    }
    assert_eq!(state().await, before);
    b.game.ask(&tb).await.expect(200);

    // Without a session, with a damaged one, and with the cookie of a browser instead of one.
    let mut cookie = w.browser();
    w.sign_in(&mut cookie, "a@example.com", PASSWORD).await.expect(200);
    for token in ["", "x", &"A".repeat(43), &format!("{}A", &b.game.token[..42]), &cookie.cookies["echolot-login"]] {
        if *token == b.game.token {
            continue;
        }
        let nobody = Game::new(w.port(), token);
        for (method, path) in [
            ("GET", "/api/me"),
            ("GET", "/api/pass"),
            ("POST", "/api/sign-out"),
            ("POST", "/api/play"),
            ("GET", &format!("/api/play/{tb}")),
            ("DELETE", &format!("/api/play/{tb}")),
            ("PUT", "/api/saves/journey"),
            ("POST", "/api/saves/journey/earlier"),
        ] {
            assert_eq!(
                nobody.call(method, path, Some(json!({ "turn": tb }))).await.expect(401).json(),
                json!({ "error": "signed_out" }),
                "{method} {path}"
            );
        }
    }
    assert_eq!(state().await, before);
}
