//! The pages in the browser: signing up and in, the digits, the account, and everything that protects them.

use std::time::{Duration, Instant};

use serde_json::json;

use crate::kit::*;

/// What a stranger can see of an answer, without what is random, what is a time, and what they typed in themselves.
fn seen(answer: &Answer, email: &str) -> String {
    let clock = ["date", "retry-after"];
    let headers: Vec<_> = answer.headers.iter().filter(|h| !clock.contains(&h.0.as_str())).collect();
    let text = format!("{} {headers:?}\n{}", answer.status, answer.body).replace(email, "EMAIL");
    // Tokens and cookies are 43 characters long.
    let part = |c: char| c.is_ascii_alphanumeric() || c == '-' || c == '_';
    let words = text.split_inclusive(|c| !part(c));
    words.map(|w| if w.trim_end_matches(|c| !part(c)).len() == 43 { "RANDOM " } else { w }).collect()
}

#[tokio::test]
async fn known_and_unknown_addresses_look_the_same() {
    let w = World::new().await;
    w.player("known@example.com").await;
    // The mail for signing up is not part of the comparison.
    w.sql("DELETE FROM limits").await;
    let mut results: Vec<Vec<String>> = Vec::new();
    for email in ["known@example.com", "other@example.com"] {
        let mut all = Vec::new();
        let mut b = w.browser();
        let mut note = |a: Answer| all.push(seen(&a, email));
        // Wrong password until it is too much, sign-up with wrong digits until they are spent, forgotten password.
        for _ in 0..12 {
            note(w.sign_in(&mut b, email, "ganz falsch geraten").await);
        }
        b.get(&goal("/sign-up")).await;
        note(b.submit("/sign-up", &[("email", email), ("password", PASSWORD)]).await);
        note(b.follow().await);
        note(b.submit("/code", &[("code", "12345x")]).await);
        note(b.submit("/code/again", &[]).await);
        note(b.follow().await);
        note(b.submit("/code/again", &[]).await);
        note(b.follow().await);
        for _ in 0..4 {
            note(b.submit("/code", &[("code", "12345x")]).await);
        }
        b.get(&goal("/forgot")).await;
        note(b.submit("/forgot", &[("email", email)]).await);
        note(b.follow().await);
        note(b.submit("/code", &[("code", "12345x"), ("password", "noch ein Passwort")]).await);
        note(b.submit("/code/again", &[]).await);
        for _ in 0..3 {
            b.get(&goal("/forgot")).await;
            note(b.submit("/forgot", &[("email", email)]).await);
        }
        results.push(all);
    }
    assert_eq!(results[0].len(), results[1].len());
    for (known, unknown) in results[0].iter().zip(&results[1]) {
        assert_eq!(known, unknown);
    }
    assert!(results[0].iter().any(|r| r.starts_with("429")));
}

#[tokio::test]
async fn the_mail_tells_what_the_page_does_not() {
    let w = World::new().await;
    w.player("known@example.com").await;
    let mut b = w.browser();
    b.get("/sign-up?lang=de").await;
    b.submit("/sign-up", &[("email", "Known@Example.com"), ("password", PASSWORD)]).await.expect(303);
    let mail = w.mails.next("Known@example.com").await;
    assert!(digits_in(&mail).is_none() && mail.contains("Du hast schon"), "{mail}");
    // No digits are right, not even those that never were.
    b.follow().await.expect(200);
    b.submit("/code", &[("code", "")]).await.expect(400);

    b.get("/forgot?lang=de").await;
    b.submit("/forgot", &[("email", "nobody@example.com")]).await.expect(303);
    tokio::time::sleep(Duration::from_millis(300)).await;
    assert!(w.mails.to("nobody@example.com").is_empty());
}

#[tokio::test]
async fn known_and_unknown_addresses_take_the_same_time() {
    let w = World::new().await;
    w.player("known@example.com").await;
    let mut times = [Vec::new(), Vec::new()];
    for i in 0..9 {
        for (k, email) in ["known@example.com".to_owned(), format!("nobody{i}@example.com")].iter().enumerate() {
            let mut b = w.browser();
            b.get("/sign-in").await;
            let start = Instant::now();
            b.submit("/sign-in", &[("email", email), ("password", "ganz falsch geraten")]).await.expect(400);
            times[k].push(start.elapsed().as_secs_f64());
        }
    }
    let [known, unknown] = times.map(|mut t| {
        t.sort_by(f64::total_cmp);
        t[t.len() / 2]
    });
    // Without the work for nobody the second would be ten times faster.
    assert!((0.6..1.7).contains(&(known / unknown)), "known {known:.3} s, unknown {unknown:.3} s");
}

#[tokio::test]
async fn digits_are_tried_five_times() {
    let w = World::new().await;
    let mut b = w.browser();
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", "five@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await;
    let right = w.mails.digits("five@example.com").await;
    let wrong = if right == "000000" { "000001" } else { "000000" };
    for _ in 0..4 {
        b.submit("/code", &[("code", wrong)]).await.expect(400);
    }
    let page = b.clone();
    b.submit("/code", &[("code", wrong)]).await.expect(410);
    page.clone().submit("/code", &[("code", &right)]).await.expect(410);
    page.clone().submit("/code/again", &[]).await.expect(410);
    assert_eq!(w.number("SELECT count(*) FROM accounts").await, 0);
}

#[tokio::test]
async fn many_tries_at_once_are_not_more_tries() {
    let w = World::new().await;
    let mut b = w.browser();
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", "once@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await;
    let open: Vec<_> = (0..20)
        .map(|_| {
            let mut b = b.clone();
            tokio::spawn(async move { b.submit("/code", &[("code", "wrong!")]).await.status })
        })
        .collect();
    let mut refused = 0;
    for o in open {
        refused += (o.await.unwrap() == 400) as i32;
    }
    assert_eq!(refused, 4);
    assert_eq!(w.number("SELECT max(tries)::bigint FROM mail_codes").await, 5);
}

#[tokio::test]
async fn at_most_three_mails_for_one_sign_up() {
    let w = World::new().await;
    let mut b = w.browser();
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", "three@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await;
    let first = w.mails.digits("three@example.com").await;
    b.submit("/code/again", &[]).await.expect(303);
    b.follow().await.expect(200);
    let old_page = b.clone();
    b.submit("/code/again", &[]).await.expect(303);
    assert!(!b.follow().await.expect(200).body.contains("/code/again"));
    old_page.clone().submit("/code/again", &[]).await.expect(410);
    let mut last = String::new();
    for _ in 0..2 {
        last = w.mails.digits("three@example.com").await;
    }
    if first != last {
        b.submit("/code", &[("code", &first)]).await.expect(400);
    }
    // Pasted with a space in the middle it is still right.
    let spaced = format!(" {} {}", &last[..3], &last[3..]);
    b.submit("/code", &[("code", &spaced)]).await.expect(303);
    assert!(b.follow().await.expect(200).body.contains("three@example.com"));
}

#[tokio::test]
async fn forms_from_elsewhere_are_refused() {
    let w = World::new().await;
    let p = w.player("forms@example.com").await;
    let mut b = p.browser;
    b.get("/account").await.expect(200);
    let (action, hidden) = b.form("/account/sign-out", 0);
    let (_, other) = b.form("/account/sign-out-everywhere", 0);
    let ours = b.origin.clone();

    for origin in ["https://evil.example", "null", "", "http://127.0.0.1", "http://127.0.0.1:1"] {
        b.origin = origin.into();
        b.send(&action, &hidden, &[]).await.expect(403);
    }
    // "null" is what browsers send because of our Referrer-Policy; they then say themselves where the form was.
    for (site, status) in [("cross-site", 403), ("same-site", 403), ("none", 403)] {
        (b.origin, b.extra) = ("null".into(), vec![("Sec-Fetch-Site".into(), site.into())]);
        b.send(&action, &hidden, &[]).await.expect(status);
    }
    (b.origin, b.extra) = ("https://evil.example".into(), vec![("Sec-Fetch-Site".into(), "same-origin".into())]);
    b.send(&action, &hidden, &[]).await.expect(403);
    (b.origin, b.extra) = (ours, Vec::new());

    // Without the token, with one of another form, with one of another browser.
    b.send(&action, &[], &[]).await.expect(403);
    b.send(&action, &other, &[]).await.expect(403);
    let mut stranger = w.player("stranger@example.com").await.browser;
    stranger.get("/account").await;
    let (_, foreign) = stranger.form("/account/sign-out", 0);
    b.send(&action, &foreign, &[]).await.expect(403);
    let mut without = b.clone();
    without.cookies.remove("echolot-form");
    without.send(&action, &hidden, &[]).await.expect(403);
    // Nothing of all this has done anything.
    b.get("/account").await.expect(200);

    (b.origin, b.extra) = ("null".into(), vec![("Sec-Fetch-Site".into(), "same-origin".into())]);
    b.send(&action, &hidden, &[]).await.expect(200);
    b.get("/account").await.expect(303);
}

#[tokio::test]
async fn wrong_ways_back_lead_nowhere() {
    let w = World::new().await;
    let good = authorize("godot", CALLBACK);
    let mut b = w.browser();
    b.get(&good).await.expect(200);
    b.get(&authorize("web", WEB_CALLBACK)).await.expect(200);
    for path in [
        authorize("godot", "https://evil.example/callback"),
        authorize("godot", "http://127.0.0.1:50123@evil.example/callback"),
        authorize("godot", WEB_CALLBACK),
        authorize("web", CALLBACK),
        authorize("browser", CALLBACK),
        good.replace(STATE, "short"),
        good.replace(STATE, &"a".repeat(201)),
        good.replace(STATE, "abcdefghijklmnop%22%3E"),
        good.replace(CHALLENGE, "short"),
        good.replace("S256", "plain"),
        good.replace("/authorize", "/sign-in").replace("50123", "80"),
    ] {
        let page = b.get(&path).await.expect(400);
        assert!(
            !page.body.contains("evil") && !page.body.contains("50123") && page.location().is_empty(),
            "{path}\n{}",
            page.body
        );
    }
    let cancel = unescape(&b.get(&good).await.body);
    assert!(cancel.contains(&format!("href=\"{CALLBACK}?error=access_denied&state={STATE}\"")), "{cancel}");
}

impl Answer {
    fn location(&self) -> &str {
        self.header("location")
    }
}

#[tokio::test]
async fn every_page_is_locked_down() {
    let mut w = World::new().await;
    let mut b = w.player("head@example.com").await.browser;
    for path in [
        "/authorize?client=x",
        "/sign-in",
        "/sign-up",
        "/forgot",
        "/code",
        "/account",
        "/account/delete",
        "/nothing",
        "/api/nothing",
    ] {
        let a = b.get(path).await;
        let csp = a.header("content-security-policy");
        assert!(
            csp.contains("default-src 'none'") && csp.contains("frame-ancestors 'none'") && csp.contains("form-action 'self'")
        );
        assert!(!csp.contains("script") && !csp.contains("unsafe"));
        assert_eq!((a.header("referrer-policy"), a.header("x-content-type-options")), ("no-referrer", "nosniff"));
        assert_eq!((a.header("x-frame-options"), a.header("cache-control")), ("DENY", "no-store"));
        let page = a.body.to_lowercase();
        assert!(
            !page.contains("<script") && !page.contains("javascript:") && !page.contains(" on") || !page.contains("=\"return"),
            "{path}"
        );
        assert!(!page.contains("style=") && !page.contains("<style"), "{path}");
    }
    // Behind https the cookies belong to this one address and never travel openly.
    let https = w.start(&[("PUBLIC_URL", "https://login.example.com"), ("WEB_URL", "https://game.example.com")]).await;
    let page = Browser::new(w.services[https].port).get("/sign-in").await.expect(200);
    let cookie = page.header("set-cookie");
    assert!(
        cookie.starts_with("__Host-echolot-form=") && cookie.ends_with("; Path=/; HttpOnly; SameSite=Lax; Secure"),
        "{cookie}"
    );
    assert!(page.header("strict-transport-security").contains("max-age"));
}

#[tokio::test]
async fn weak_passwords_and_no_addresses() {
    let w = World::new().await;
    let mut b = w.browser();
    for (email, password) in [
        ("weak@example.com", "zu kurz"),
        ("weak@example.com", "passwort123"),
        ("weak@example.com", "Weak@Example.com"),
        ("not an address", PASSWORD),
        ("weak@localhost", PASSWORD),
    ] {
        b.get("/sign-up").await;
        let page = b.submit("/sign-up", &[("email", email), ("password", password)]).await.expect(400);
        assert!(page.body.contains("role=\"alert\"") && !page.body.contains(&format!("value=\"{password}\"")));
    }
    // What was typed in comes back as text and never as part of the page.
    let page = b.submit("/sign-up", &[("email", "\"><b>x</b>"), ("password", PASSWORD)]).await.expect(400);
    assert!(!page.body.contains("<b>x"));
}

#[tokio::test]
async fn continue_or_another_account() {
    let w = World::new().await;
    let mut p = w.player("first@example.com").await;
    w.player("second@example.com").await;
    let page = p.browser.get(&authorize("web", WEB_CALLBACK)).await.expect(200);
    assert!(page.body.contains("f…@example.com") && !page.body.contains("first@example.com"));
    let page = p.browser.submit("/continue", &[]).await.expect(200);
    let back = unescape(&page.body);
    assert!(
        back.contains(&format!("content=\"0;url={WEB_CALLBACK}?code=")) && back.contains(&format!("&state={STATE}")),
        "{back}"
    );
    let body = json!({ "client": "web", "code": page.code(), "verifier": VERIFIER, "redirect_uri": WEB_CALLBACK });
    let web = Game::new(w.port(), "").call("POST", "/api/token", Some(body)).await.expect(200).json();
    assert_eq!(web["email"], "f…@example.com");

    // Codes nobody fetched do not pile up.
    for _ in 0..3 {
        w.sql("UPDATE login_codes SET expires_at = now() - interval '1 second'").await;
        p.browser.get(&authorize("web", WEB_CALLBACK)).await.expect(200);
        p.browser.submit("/continue", &[]).await.expect(200);
    }
    assert_eq!(
        w.number("SELECT count(*) FROM login_codes l JOIN accounts a ON a.id = l.account_id WHERE a.email LIKE 'first%'").await,
        1
    );

    w.sign_in(&mut p.browser, "second@example.com", PASSWORD).await.expect(200);
    assert!(p.browser.get("/account").await.expect(200).body.contains("second@example.com"));
    // The session before is gone from this browser, the games of the first go on.
    assert_eq!(w.number("SELECT count(*) FROM sessions s JOIN accounts a ON a.id = s.account_id WHERE a.email LIKE 'first%' AND client = 'browser'").await, 0);
    p.game.call("GET", "/api/me", None).await.expect(200);
}

#[tokio::test]
async fn bringing_an_earlier_save_back() {
    let w = World::new().await;
    let mut p = w.player("back@example.com").await;
    let g = &p.game;
    let turn = uuid();
    g.claim(&turn).await.expect(200);
    let old = json!({ "title": "Unter <dem> Eis", "playTime": 7260 });
    let first = g.save(&turn, "journey", None, old.clone()).await;
    let mut new = upload(&turn, Some(&first), &uuid(), json!({ "title": "Aufbruch" }));
    new["keep"] = json!("new");
    g.put("journey", new.clone()).await.expect(200);

    let page = p.browser.get("/account?lang=de").await.expect(200);
    assert!(unescape(&page.body).contains("Unter <dem> Eis") && !page.body.contains("<dem>"), "{}", page.body);
    assert!(page.body.contains("2 h 1 min gespielt") && page.body.contains("vor einer neuen Reise"), "{}", page.body);
    p.browser.submit("/account/restore", &[]).await.expect(303);
    let page = p.browser.follow().await.expect(200);
    assert!(page.body.contains("wieder da") && page.body.contains("Aufbruch"), "{}", page.body);

    // The running game loses its turn, and what it still sends does not overwrite what was brought back.
    g.ask(&turn).await.expect(410);
    g.put("journey", upload(&turn, new["version"].as_str(), &uuid(), json!({ "title": "late" }))).await.expect(410);
    let given = g.claim(&turn).await.expect(200).json();
    let journey = &given["saves"]["journey"];
    assert_eq!(journey["data"], old);
    assert!(journey["version"] != json!(first) && (journey["played_at"].as_i64().unwrap() - now()).abs() < 5000);
    let (action, hidden) = p.browser.form("/account/restore", 0);
    let token = &hidden[..1];
    p.browser.send(&action, token, &[("id", &uuid())]).await.expect(404);
    p.browser.send(&action, token, &[("id", "x")]).await.expect(404);
}

#[tokio::test]
async fn a_new_password_ends_all_other_sessions() {
    let w = World::new().await;
    let mut p = w.player("change@example.com").await;
    let mut other = w.browser();
    w.sign_in(&mut other, "change@example.com", PASSWORD).await.expect(200);
    p.browser.get("/account/password").await.expect(200);
    let form = p.browser.clone();
    let change =
        async |mut b: Browser, now: &str, new: &str| b.submit("/account/password", &[("password", now), ("new", new)]).await;
    change(form.clone(), "ganz falsch geraten", "ganz neues Passwort").await.expect(400);
    change(form.clone(), PASSWORD, "zu kurz").await.expect(400);
    p.game.call("GET", "/api/me", None).await.expect(200);
    change(form.clone(), PASSWORD, "ganz neues Passwort").await.expect(303);
    p.browser.get("/account").await.expect(200);
    other.get("/account").await.expect(303);
    p.game.call("GET", "/api/me", None).await.expect(401);
    w.sign_in(&mut w.browser(), "change@example.com", PASSWORD).await.expect(400);
    w.sign_in(&mut w.browser(), "change@example.com", "ganz neues Passwort").await.expect(200);
}

#[tokio::test]
async fn a_new_address_is_confirmed() {
    let w = World::new().await;
    let mut p = w.player("old@example.com").await;
    w.player("taken@example.com").await;
    // Digits for a new password, on their way to the old mailbox.
    let mut thief = w.browser();
    thief.get("/forgot").await;
    thief.submit("/forgot", &[("email", "old@example.com")]).await.expect(303);
    thief.follow().await;
    let stolen = w.mails.digits("old@example.com").await;

    let b = &mut p.browser;
    b.get("/account/email").await;
    b.submit("/account/email", &[("email", "new@example.com"), ("password", "ganz falsch geraten")]).await.expect(400);
    assert!(w.mails.to("new@example.com").is_empty());
    b.submit("/account/email", &[("email", "New@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await.expect(200);
    let digits = w.mails.digits("New@example.com").await;
    // In another browser, or signed out, the digits are worth nothing.
    let mut stranger = b.clone();
    stranger.cookies.remove("echolot-login");
    stranger.submit("/code", &[("code", &digits)]).await.expect(410);
    b.submit("/code", &[("code", &digits)]).await.expect(303);
    assert!(b.follow().await.expect(200).body.contains("New@example.com"));
    assert!(w.mails.next("old@example.com").await.contains("another e-mail address"));
    w.sign_in(&mut w.browser(), "new@example.com", PASSWORD).await.expect(200);
    w.sign_in(&mut w.browser(), "old@example.com", PASSWORD).await.expect(400);
    thief.submit("/code", &[("code", &stolen), ("password", "ganz neues Passwort")]).await.expect(410);

    // An address somebody else has: the same page, and only its owner learns why.
    b.get("/account/email").await;
    b.submit("/account/email", &[("email", "taken@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await.expect(200);
    assert!(digits_in(&w.mails.next("taken@example.com").await).is_none());
}

#[tokio::test]
async fn signing_out_here_and_everywhere() {
    let w = World::new().await;
    let mut p = w.player("everywhere@example.com").await;
    p.browser.get("/account").await;
    p.browser.submit("/account/sign-out", &[]).await.expect(200);
    p.browser.get("/account").await.expect(303);
    p.game.call("GET", "/api/me", None).await.expect(200);
    w.sign_in(&mut p.browser, "everywhere@example.com", PASSWORD).await.expect(200);
    p.browser.get("/account").await.expect(200);
    p.browser.submit("/account/sign-out-everywhere", &[]).await.expect(200);
    p.game.call("GET", "/api/me", None).await.expect(401);
    assert_eq!(w.number("SELECT count(*) FROM sessions").await, 0);
}

#[tokio::test]
async fn deleting_the_account_leaves_nothing_behind() {
    let w = World::new().await;
    let other = w.player("stays@example.com").await;
    let mut p = w.player("gone@example.com").await;
    let turn = uuid();
    for g in [&p.game, &other.game] {
        g.claim(&turn).await.expect(200);
        g.save(&turn, "journey", None, json!({ "n": 1 })).await;
        let lost = json!({ "version": uuid(), "played_at": 5, "data": { "n": 2 } });
        g.call("POST", "/api/saves/journey/earlier", Some(lost)).await.expect(204);
    }
    // Something in every table: an open code for the game, and digits on their way.
    p.browser.get(&authorize("godot", CALLBACK)).await;
    p.browser.submit("/continue", &[]).await.expect(200);
    let mut b = w.browser();
    for path in ["/forgot", "/sign-up"] {
        b.get(path).await;
        b.submit(path, &[("email", "gone@example.com"), ("password", PASSWORD)]).await.expect(303);
    }
    let data = p.browser.get("/account/data").await.expect(200);
    assert!(data.header("content-disposition").starts_with("attachment"));
    let data = data.json();
    assert_eq!(
        (&data["email"], &data["saves"][0]["data"]["n"], &data["earlier_saves"][0]["data"]["n"]),
        (&json!("gone@example.com"), &json!(1), &json!(2))
    );
    assert!(!data.to_string().contains("argon2"));
    let names: Vec<&String> = data.as_object().unwrap().keys().collect();
    assert_eq!(names, ["created", "earlier_saves", "email", "language", "last_used", "saves", "signed_in"]);

    let id = p.game.account.clone();
    p.browser.get("/account/delete").await;
    p.browser.submit("/account/delete", &[("password", "ganz falsch geraten")]).await.expect(400);
    p.browser.submit("/account/delete", &[("password", PASSWORD)]).await.expect(200);
    p.game.call("GET", "/api/me", None).await.expect(401);
    let tables: Vec<String> =
        sqlx::query_scalar("SELECT tablename::text FROM pg_tables WHERE schemaname = 'echolot' AND tablename <> 'migrations'")
            .fetch_all(&w.db)
            .await
            .unwrap();
    assert_eq!(tables.len(), 8);
    for table in &tables {
        let left = w
            .number(&format!(
                "SELECT count(*) FROM {table} AS t WHERE t::text LIKE '%{id}%' OR t::text ILIKE '%gone@example.com%'"
            ))
            .await;
        assert_eq!(left, 0, "{table}");
    }
    for table in ["accounts", "saves", "save_history", "plays"] {
        assert_eq!(w.number(&format!("SELECT count(*) FROM {table}")).await, 1, "{table}");
    }
    other.game.call("GET", "/api/me", None).await.expect(200);
    w.sign_in(&mut w.browser(), "gone@example.com", PASSWORD).await.expect(400);
}

#[tokio::test]
async fn the_same_address_twice_at_once() {
    let w = World::new().await;
    let mut both = Vec::new();
    for _ in 0..2 {
        let mut b = w.browser();
        b.get("/sign-up").await;
        b.submit("/sign-up", &[("email", "race@example.com"), ("password", PASSWORD)]).await.expect(303);
        b.follow().await;
        both.push((b, w.mails.digits("race@example.com").await));
    }
    let [(mut a, x), (mut b, y)] = <[_; 2]>::try_from(both).ok().unwrap();
    let (x, y) = ([("code", x.as_str())], [("code", y.as_str())]);
    let (one, two) = tokio::join!(a.submit("/code", &x), b.submit("/code", &y));
    let mut status = [one.status, two.status];
    status.sort();
    assert_eq!(status, [303, 409]);
    assert_eq!(w.number("SELECT count(*) FROM accounts").await, 1);
}

#[tokio::test]
async fn both_languages() {
    let w = World::new().await;
    let mut b = w.browser();
    b.extra = vec![("Accept-Language".into(), "de-DE,de;q=0.9,en;q=0.5".into())];
    let page = b.get("/sign-in").await.body;
    assert!(page.contains("<html lang=\"de\">") && page.contains("Passwort vergessen") && page.contains("/sign-in?lang=en"));
    assert!(b.get("/sign-in?lang=en").await.body.contains("Forgotten password"));
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", "de@example.com"), ("password", PASSWORD)]).await.expect(303);
    assert!(w.mails.next("de@example.com").await.contains("Willkommen an Bord"));
    assert!(b.get("/nothing").await.expect(404).body.contains("Hier ist nichts"));
}

/// Every form there is, sent from elsewhere or without its token, does nothing.
#[tokio::test]
async fn every_form_refuses_others() {
    let w = World::new().await;
    let p = w.player("all@example.com").await;
    let turn = uuid();
    p.game.claim(&turn).await.expect(200);
    let first = p.game.save(&turn, "journey", None, json!({ "n": 1 })).await;
    p.game.save(&turn, "journey", Some(&first), json!({ "n": 2 })).await;
    let mut new = w.browser();
    new.get("/sign-up").await;
    new.submit("/sign-up", &[("email", "new@example.com"), ("password", PASSWORD)]).await.expect(303);
    let state = async || {
        let sql = "SELECT string_agg(t, '|' ORDER BY t) FROM (SELECT s::text FROM saves s UNION ALL SELECT h::text FROM save_history h
             UNION ALL SELECT m::text FROM mail_codes m UNION ALL SELECT a::text FROM accounts a UNION ALL SELECT s::text FROM sessions s
             UNION ALL SELECT l::text FROM login_codes l UNION ALL SELECT turn::text FROM plays) AS x (t)";
        sqlx::query_scalar::<_, String>(sql).fetch_one(&w.db).await.unwrap()
    };
    let before = state().await;
    let fields = [("email", "other@example.com"), ("password", PASSWORD), ("new", "ganz neues Passwort"), ("code", "123456")];
    for (page, form) in [
        (goal("/sign-in"), "/sign-in"),
        (goal("/sign-up"), "/sign-up"),
        (goal("/forgot"), "/forgot"),
        ("/code".into(), "/code"),
        ("/code".into(), "/code/again"),
        (goal("/authorize"), "/continue"),
        ("/account".into(), "/account/restore"),
        ("/account".into(), "/account/sign-out"),
        ("/account".into(), "/account/sign-out-everywhere"),
        ("/account/email".into(), "/account/email"),
        ("/account/password".into(), "/account/password"),
        ("/account/delete".into(), "/account/delete"),
    ] {
        let mut b = if page == "/code" { new.clone() } else { p.browser.clone() };
        b.get(&page).await.expect(200);
        let (action, hidden) = b.form(form, 0);
        assert_eq!(hidden[0].0, "token", "{form}");
        let mut foreign = b.clone();
        foreign.origin = "https://evil.example".into();
        foreign.send(&action, &hidden, &fields).await.expect(403);
        foreign.origin = "null".into();
        foreign.send(&action, &hidden, &fields).await.expect(403);
        b.send(&action, &hidden[1..], &fields).await.expect(403);
        // A form as large as none of ours is refused with a page that says so.
        let large = b.send(&action, &hidden, &[("email", &"x".repeat(9000))]).await.expect(413);
        assert!(large.body.contains("That is too much"), "{}", large.body);
    }
    assert_eq!(state().await, before);
}

#[tokio::test]
async fn digits_end_after_half_an_hour_and_work_once() {
    let w = World::new().await;
    let mut b = w.browser();
    b.get("/sign-up").await;
    b.submit("/sign-up", &[("email", "late@example.com"), ("password", PASSWORD)]).await.expect(303);
    b.follow().await.expect(200);
    let left = w.number("SELECT extract(epoch FROM expires_at - now())::bigint FROM mail_codes").await;
    assert!((1700..=1800).contains(&left), "{left}");
    let digits = w.mails.digits("late@example.com").await;
    let page = b.clone();
    w.sql("UPDATE mail_codes SET expires_at = now() - interval '1 second'").await;
    page.clone().submit("/code", &[("code", &digits)]).await.expect(410);
    page.clone().submit("/code/again", &[]).await.expect(410);
    w.sql("UPDATE mail_codes SET expires_at = now() + interval '1 minute'").await;
    let (mut one, mut two) = (page.clone(), page.clone());
    let fields = [("code", digits.as_str())];
    let (one, two) = tokio::join!(one.submit("/code", &fields), two.submit("/code", &fields));
    let mut status = [one.status, two.status];
    status.sort();
    assert_eq!(status, [303, 410]);
    page.clone().submit("/code", &fields).await.expect(410);
}

#[tokio::test]
async fn a_new_address_looks_the_same_whether_somebody_has_it() {
    let w = World::new().await;
    w.player("known@example.com").await;
    let mut results = Vec::new();
    for (i, email) in ["known@example.com", "other@example.com"].into_iter().enumerate() {
        let mut b = w.player(&format!("asks{i}@example.com")).await.browser;
        let mut all = Vec::new();
        b.get("/account/email").await;
        all.push(b.submit("/account/email", &[("email", email), ("password", PASSWORD)]).await.expect(303));
        all.push(b.follow().await.expect(200));
        all.push(b.submit("/code", &[("code", "wrong!")]).await.expect(400));
        all.push(b.submit("/code/again", &[]).await.expect(303));
        all.push(b.follow().await);
        for _ in 0..4 {
            let page = b.page.clone();
            all.push(b.submit("/code", &[("code", "wrong!")]).await);
            b.page = page;
        }
        results.push(all.iter().map(|a| seen(a, email)).collect::<Vec<_>>());
    }
    assert_eq!(results[0], results[1]);
}

#[tokio::test]
async fn cookies_and_headers_behind_https() {
    let mut w = World::empty().await;
    let extra = [("PUBLIC_URL", "https://login.example.com"), ("WEB_URL", "https://game.example.com")];
    let i = w.start(&extra).await;
    let mut b = Browser::new(w.services[i].port);
    b.origin = "https://login.example.com".into();
    let mut cookies = Vec::new();
    let mut keep = |a: &Answer| cookies.extend(a.headers.iter().filter(|h| h.0 == "set-cookie").map(|h| h.1.clone()));
    keep(&b.get("/sign-up").await);
    keep(&b.submit("/sign-up", &[("email", "s@example.com"), ("password", PASSWORD)]).await.expect(303));
    b.follow().await;
    let digits = w.mails.digits("s@example.com").await;
    keep(&b.submit("/code", &[("code", &digits)]).await.expect(303));
    for name in ["form", "mail", "login", "known"] {
        let mine: Vec<&String> = cookies.iter().filter(|c| c.starts_with(&format!("__Host-echolot-{name}="))).collect();
        assert!(!mine.is_empty(), "{name}");
        for cookie in mine {
            assert!(cookie.contains("; Path=/; HttpOnly; SameSite=Lax") && cookie.ends_with("; Secure"), "{cookie}");
        }
    }
    assert!(cookies.iter().all(|c| c.starts_with("__Host-")));
}

/// Also the answers that never reach a page carry the headers that lock it down.
#[tokio::test]
async fn errors_are_locked_down_too() {
    let w = World::new().await;
    let mut p = w.player("errors@example.com").await;
    let game = p.game.clone();
    let b = &mut p.browser;
    b.get("/account").await;
    let (action, hidden) = b.form("/account/sign-out", 0);
    let large = [("x", &*"x".repeat(9000))];
    let mut answers = vec![
        b.send(&action, &[], &[]).await.expect(403),
        b.send("/style.css", &[], &[]).await.expect(405),
        b.send(&action, &hidden, &large).await.expect(413),
        game.call("PATCH", "/api/me", None).await.expect(404),
        game.raw("PUT", "/api/saves/journey", &[b'x'; 70_000]).await.expect(413),
        game.call("GET", "/api/nothing", None).await.expect(404),
    ];
    for _ in 0..41 {
        b.get("/sign-in").await;
        answers.truncate(6);
        answers.push(b.submit("/sign-in", &[("email", "n@example.com"), ("password", "ganz falsch geraten")]).await);
    }
    assert_eq!(answers[6].status, 429);
    // The page that asks for patience shows the way that is open at once.
    assert!(answers[6].body.contains("href=\"/forgot?lang=en\""), "{}", answers[6].body);
    w.sql("ALTER TABLE accounts RENAME TO away").await;
    answers.push(b.get("/account").await.expect(503));
    answers.push(game.call("GET", "/api/me", None).await.expect(503));
    for a in answers {
        let what = format!("{} {}", a.status, a.body);
        assert!(a.header("content-security-policy").contains("default-src 'none'"), "{what}");
        assert_eq!((a.header("referrer-policy"), a.header("x-content-type-options")), ("no-referrer", "nosniff"), "{what}");
        assert_eq!((a.header("x-frame-options"), a.header("cache-control")), ("DENY", "no-store"), "{what}");
    }
}

#[tokio::test]
async fn a_token_of_a_game_opens_no_page() {
    let w = World::new().await;
    let p = w.player("token@example.com").await;
    let mut b = w.browser();
    b.cookies.insert("echolot-login".into(), p.game.token.clone());
    for path in ["/account", "/account/email", "/account/password", "/account/delete", "/account/data"] {
        assert!(b.get(path).await.expect(303).header("location").starts_with("/sign-in"));
    }
    assert!(b.get(&authorize("godot", CALLBACK)).await.expect(200).body.contains("action=\"/sign-in"));
}
