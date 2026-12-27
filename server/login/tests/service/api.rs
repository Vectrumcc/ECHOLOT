//! The interface of the games.

use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use hmac::{Hmac, KeyInit, Mac};
use serde_json::{Value, json};
use sha2::Sha256;

use crate::kit::*;

#[tokio::test]
async fn from_the_first_page_to_a_save() {
    let w = World::new().await;
    let p = w.player("johanna@example.com").await;
    let g = &p.game;

    let me = g.call("GET", "/api/me", None).await.expect(200).json();
    assert_eq!((me["email"].as_str(), me["account"].as_str()), (Some("j…@example.com"), Some(g.account.as_str())));
    assert!((me["now"].as_i64().unwrap() - now()).abs() < 5000);

    let turn = uuid();
    let given = g.claim(&turn).await.expect(200).json();
    assert_eq!(given["saves"], json!({ "journey": null, "crew": null, "crews": null }));
    let first = g.save(&turn, "journey", None, json!({ "title": "Aufbruch" })).await;
    // Whatever the game writes comes back exactly as it was, also the order of the fields and long numbers.
    let text = r#"{"z":1.10, "a":123456789012345678901234567890,"ü":"\u0000 \ud83d\ude80 \ud800"}"#;
    let version = uuid();
    let body = format!(r#"{{"turn":"{turn}","base":"{first}","version":"{version}","played_at":1700000000123,"data":{text}}}"#);
    assert_eq!(g.raw("PUT", "/api/saves/journey", body.as_bytes()).await.expect(200).json(), json!({ "version": version }));
    let again = g.claim(&turn).await.expect(200);
    assert!(again.body.contains(text), "{}", again.body);
    let journey = &again.body[again.body.find("\"journey\"").unwrap()..];
    assert!(journey.contains(&version) && journey.contains("1700000000123") && journey.contains(r#""by":"godot""#), "{journey}");
}

#[tokio::test]
async fn the_code_works_once_and_only_as_it_was_ordered() {
    let w = World::new().await;
    let mut p = w.player("code@example.com").await;
    let nobody = Game::new(w.port(), "");
    let good = |code: &str| json!({ "client": "godot", "code": code, "verifier": VERIFIER, "redirect_uri": CALLBACK });

    let mut fresh = async || {
        p.browser.get(&authorize("godot", CALLBACK)).await.expect(200);
        p.browser.submit("/continue", &[]).await.expect(200).code()
    };
    let code = fresh().await;
    nobody.call("POST", "/api/token", Some(good(&code))).await.expect(200);
    let twice = nobody.call("POST", "/api/token", Some(good(&code))).await.expect(400);
    assert_eq!(twice.json(), json!({ "error": "bad_request" }));

    for (field, value) in [
        ("client", "web"),
        ("client", "browser"),
        ("verifier", "wrongwrongwrongwrongwrongwrongwrongwrongwrong"),
        ("verifier", ""),
        ("redirect_uri", "http://127.0.0.1:50124/callback"),
        ("redirect_uri", WEB_CALLBACK),
        ("code", "short"),
    ] {
        let code = fresh().await;
        let mut body = good(&code);
        body[field] = value.into();
        nobody.call("POST", "/api/token", Some(body)).await.expect(400);
        if !["code", "verifier"].contains(&field) || value.len() > 40 {
            // Whoever guessed wrong has used it up.
            nobody.call("POST", "/api/token", Some(good(&code))).await.expect(400);
        }
    }
    let late = fresh().await;
    w.sql("UPDATE login_codes SET expires_at = now() - interval '1 second'").await;
    nobody.call("POST", "/api/token", Some(good(&late))).await.expect(400);

    // Two at the same moment: one of them gets the session.
    let code = fresh().await;
    let (a, b) =
        tokio::join!(nobody.call("POST", "/api/token", Some(good(&code))), nobody.call("POST", "/api/token", Some(good(&code))));
    let mut both = [a.status, b.status];
    both.sort();
    assert_eq!(both, [200, 400]);
}

#[tokio::test]
async fn signing_out_ends_the_browser_too() {
    let w = World::new().await;
    let mut p = w.player("out@example.com").await;
    p.browser.get("/account").await.expect(200);
    let turn = uuid();
    p.game.claim(&turn).await.expect(200);
    p.game.call("POST", "/api/sign-out", None).await.expect(204);
    assert_eq!(p.game.call("GET", "/api/me", None).await.expect(401).json(), json!({ "error": "signed_out" }));
    p.browser.get("/account").await.expect(303);
    assert_eq!(w.number("SELECT count(*) FROM sessions").await, 0);
    assert_eq!(w.number("SELECT count(*) FROM plays").await, 0);
}

#[tokio::test]
async fn sessions_end_90_days_after_their_last_use() {
    let w = World::new().await;
    let p = w.player("days@example.com").await;
    w.sql("UPDATE sessions SET used_at = now() - interval '89 days', expires_at = now() + interval '1 day'").await;
    w.sql("UPDATE accounts SET seen_at = now() - interval '89 days', reminded_at = now()").await;
    p.game.call("GET", "/api/me", None).await.expect(200);
    let left = "SELECT count(*) FROM sessions WHERE client = 'godot' AND expires_at > now() + interval '89 days'";
    assert_eq!(w.number(left).await, 1);
    assert_eq!(
        w.number("SELECT count(*) FROM accounts WHERE seen_at > now() - interval '1 hour' AND reminded_at IS NULL").await,
        1
    );
    w.sql("UPDATE sessions SET expires_at = now() - interval '1 second'").await;
    p.game.call("GET", "/api/me", None).await.expect(401);
}

#[tokio::test]
async fn the_pass_for_the_relay() {
    let w = World::new().await;
    let p = w.player("pass@example.com").await;
    let answer = p.game.call("GET", "/api/pass", None).await.expect(200).json();
    let pass = answer["pass"].as_str().unwrap();
    let (front, seal) = pass.rsplit_once('.').unwrap();
    let mut mac = Hmac::<Sha256>::new_from_slice(PASS_SECRET.as_bytes()).unwrap();
    mac.update(format!("echolot-pass.{front}").as_bytes());
    assert_eq!(seal, URL_SAFE_NO_PAD.encode(mac.finalize().into_bytes()));
    let parts: Vec<&str> = front.split('.').collect();
    let ends: i64 = parts[1].parse().unwrap();
    assert_eq!((parts[0], URL_SAFE_NO_PAD.decode(parts[2]).unwrap().len(), parts.len()), ("v1", 16, 3));
    assert_eq!(answer["expires"].as_i64(), Some(ends * 1000));
    assert!((ends * 1000 - now() - 24 * 3_600_000).abs() < 5000);
    assert_ne!(p.game.call("GET", "/api/pass", None).await.json()["pass"], answer["pass"]);
}

#[tokio::test]
async fn two_uploads_at_once_give_one_conflict() {
    let w = World::new().await;
    let p = w.player("two@example.com").await;
    let g = &p.game;
    let turn = uuid();
    g.claim(&turn).await.expect(200);
    let mut base = None;
    for round in 0..10 {
        let (a, b) = (uuid(), uuid());
        let one = upload(&turn, base.as_deref(), &a, json!({ "round": round, "who": "a" }));
        let two = upload(&turn, base.as_deref(), &b, json!({ "round": round, "who": "b" }));
        let (x, y) = tokio::join!(g.put("journey", one), g.put("journey", two));
        let (won, lost, winner, who) = if x.status == 200 { (x, y, a, "a") } else { (y, x, b, "b") };
        won.expect(200);
        let lost = lost.expect(409).json();
        assert_eq!(
            (&lost["error"], &lost["save"]["version"], &lost["save"]["data"]["who"]),
            (&json!("conflict"), &json!(winner), &json!(who))
        );
        base = Some(winner);
    }
}

#[tokio::test]
async fn the_same_upload_twice_is_fine() {
    let w = World::new().await;
    let p = w.player("twice@example.com").await;
    let g = &p.game;
    let turn = uuid();
    g.claim(&turn).await.expect(200);
    let body = upload(&turn, None, &uuid(), json!({ "n": 1 }));
    let (x, y) = tokio::join!(g.put("crew", body.clone()), g.put("crew", body.clone()));
    x.expect(200);
    y.expect(200);
    g.put("crew", body.clone()).await.expect(200);

    // The turn is gone, but this very state had arrived: nothing to put aside.
    w.sql("UPDATE plays SET turn = NULL").await;
    g.put("crew", body).await.expect(410);
    assert_eq!(w.number("SELECT count(*) FROM save_history").await, 0);
}

#[tokio::test]
async fn what_an_upload_must_look_like() {
    let w = World::new().await;
    let p = w.player("form@example.com").await;
    let g = &p.game;
    let turn = uuid();
    g.claim(&turn).await.expect(200);
    let good = || upload(&turn, None, &uuid(), json!({}));
    let with = |field: &str, value: Value| {
        let mut b = good();
        b[field] = value;
        b
    };
    for (field, value) in [
        ("turn", json!("x")),
        ("version", json!(null)),
        ("base", json!(7)),
        ("played_at", json!(-1)),
        ("played_at", json!("now")),
        ("played_at", json!(9e18)),
        ("data", json!("text")),
        ("data", json!([])),
        ("keep", json!("forever")),
    ] {
        assert_eq!(
            g.put("journey", with(field, value.clone())).await.expect(400).json()["error"],
            "bad_request",
            "{field} {value}"
        );
    }
    let mut none = good();
    none.as_object_mut().unwrap().remove("data");
    g.put("journey", none).await.expect(400);
    g.put("other", good()).await.expect(404);
    g.raw("PUT", "/api/saves/journey", b"{\"turn\":").await.expect(400);
    g.raw("PUT", "/api/saves/journey", b"\xff\xfe").await.expect(400);
    let deep =
        good().to_string().replace("\"data\":{}", &format!("\"data\":{{\"a\":{}{}}}", "[".repeat(30_000), "]".repeat(30_000)));
    g.raw("PUT", "/api/saves/journey", deep.as_bytes()).await.expect(400);

    // 64 KB fit, one more does not.
    let of = |n: usize| with("data", json!({ "a": "x".repeat(n - 8) }));
    assert_eq!(g.put("journey", of(64 * 1024 + 1)).await.expect(413).json()["error"], "too_large");
    g.put("journey", of(1_000_000)).await.expect(413);
    g.put("journey", of(64 * 1024)).await.expect(200);
    assert_eq!(w.number("SELECT count(*) FROM saves").await, 1);

    // Conflict: nothing on the server, but the game builds on something.
    let lost = g.put("crew", with("base", json!(uuid()))).await.expect(409).json();
    assert_eq!(lost, json!({ "error": "conflict", "save": null }));

    // The future counts as now, and null means that there is none any more.
    let (one, two) = (uuid(), uuid());
    let mut body = upload(&turn, None, &one, json!({}));
    body["played_at"] = json!(now() + 86_400_000);
    g.put("crew", body).await.expect(200);
    let crew = &g.claim(&turn).await.json()["saves"]["crew"];
    assert!((crew["played_at"].as_i64().unwrap() - now()).abs() < 5000);
    g.put("crew", upload(&turn, Some(&one), &two, json!(null))).await.expect(200);
    let crew = &g.claim(&turn).await.json()["saves"]["crew"];
    assert_eq!((&crew["data"], &crew["version"]), (&json!(null), &json!(two)));
    g.put("crews", upload(&turn, None, &uuid(), json!([{}, {}]))).await.expect(200);
}

#[tokio::test]
async fn earlier_saves() {
    let w = World::new().await;
    let p = w.player("earlier@example.com").await;
    let g = &p.game;
    let turn = uuid();
    g.claim(&turn).await.expect(200);
    let mut base = g.save(&turn, "journey", None, json!({ "n": 0 })).await;
    let count = async |why: &str| w.number(&format!("SELECT count(*) FROM save_history WHERE why = '{why}'")).await;

    // Within an hour only one of them is kept.
    for n in 1..4 {
        base = g.save(&turn, "journey", Some(&base), json!({ "n": n })).await;
    }
    assert_eq!(count("hour").await, 1);
    // After twelve more hours the last ten.
    for n in 4..16 {
        w.sql("UPDATE save_history SET kept_at = kept_at - interval '61 minutes'").await;
        base = g.save(&turn, "journey", Some(&base), json!({ "n": n })).await;
    }
    assert_eq!(count("hour").await, 10);
    assert_eq!(w.number("SELECT min((data->>'n')::int)::bigint FROM save_history").await, 5);

    let mut new = upload(&turn, Some(&base), &uuid(), json!({ "n": 100 }));
    new["keep"] = json!("new");
    g.put("journey", new.clone()).await.expect(200);
    assert_eq!(w.number("SELECT (data->>'n')::bigint FROM save_history WHERE why = 'new'").await, 15);
    let mut won = upload(&turn, new["version"].as_str(), &uuid(), json!({ "n": 101 }));
    won["keep"] = json!("aside");
    g.put("journey", won).await.expect(200);
    assert_eq!(w.number("SELECT (data->>'n')::bigint FROM save_history WHERE why = 'aside'").await, 100);

    // The state that lost, sent by the game itself. Twice is fine.
    let lost = json!({ "version": uuid(), "played_at": 5, "data": { "n": 200 } });
    g.call("POST", "/api/saves/crew/earlier", Some(lost.clone())).await.expect(204);
    g.call("POST", "/api/saves/crew/earlier", Some(lost.clone())).await.expect(204);
    assert_eq!(count("aside").await, 2);
    g.call("POST", "/api/saves/crews/earlier", Some(lost.clone())).await.expect(404);
    let mut nothing = lost;
    nothing["data"] = json!(null);
    g.call("POST", "/api/saves/crew/earlier", Some(nothing)).await.expect(400);
}

#[tokio::test]
async fn nobody_fills_the_disk_with_earlier_saves() {
    let w = World::new().await;
    let p = w.player("disk@example.com").await;
    for n in 0..110 {
        let lost = json!({ "version": uuid(), "played_at": n, "data": { "n": n } });
        p.game.call("POST", "/api/saves/journey/earlier", Some(lost)).await.expect(204);
    }
    assert_eq!(w.number("SELECT count(*) FROM save_history").await, 100);
}

#[tokio::test]
async fn one_computer_after_the_other() {
    let w = World::new().await;
    let p = w.player("turns@example.com").await;
    let g = &p.game;
    let (first, second) = (uuid(), uuid());
    g.claim(&first).await.expect(200);
    g.claim(&first).await.expect(200);
    assert_eq!(g.ask(&first).await.expect(200).json()["wanted"], false);

    assert_eq!(g.claim(&second).await.expect(202).json(), json!({ "wait": true }));
    g.ask(&second).await.expect(410);
    assert_eq!(g.ask(&first).await.expect(200).json()["wanted"], true);
    // The first saves and lets go: the second goes on from exactly there.
    let version = g.save(&first, "journey", None, json!({ "n": 1 })).await;
    g.claim(&second).await.expect(202);
    g.let_go(&first).await.expect(204);
    g.let_go(&first).await.expect(204);
    let given = g.claim(&second).await.expect(200).json();
    assert_eq!(given["saves"]["journey"]["version"], json!(version));
    assert_eq!(g.ask(&second).await.expect(200).json()["wanted"], false);

    // What the first still sends lies under the earlier saves, except for the slot that is merged.
    g.ask(&first).await.expect(410);
    let late = upload(&first, Some(&version), &uuid(), json!({ "n": 2 }));
    assert_eq!(g.put("journey", late).await.expect(410).json()["error"], "gone");
    g.put("crews", upload(&first, None, &uuid(), json!([{}]))).await.expect(410);
    assert_eq!(w.number("SELECT (data->>'n')::bigint FROM save_history").await, 2);
    assert_eq!(w.number("SELECT count(*) FROM saves").await, 1);
    g.let_go("not-a-turn").await.expect(400);
}

#[tokio::test]
async fn a_computer_that_does_not_answer() {
    let w = World::new().await;
    let p = w.player("silent@example.com").await;
    let g = &p.game;
    let (first, second, third) = (uuid(), uuid(), uuid());

    // Crashed: ten seconds without a question.
    g.claim(&first).await.expect(200);
    w.sql("UPDATE plays SET seen_at = seen_at - interval '9 seconds'").await;
    g.claim(&second).await.expect(202);
    w.sql("UPDATE plays SET seen_at = seen_at - interval '2 seconds'").await;
    g.claim(&second).await.expect(200);
    g.ask(&first).await.expect(410);

    // Still asking, but it does not let go: after eight seconds the one who waits gets it anyway.
    g.claim(&third).await.expect(202);
    w.sql("UPDATE plays SET wanted_at = wanted_at - interval '7 seconds'").await;
    g.ask(&second).await.expect(200);
    g.claim(&third).await.expect(202);
    w.sql("UPDATE plays SET wanted_at = wanted_at - interval '2 seconds'").await;
    g.ask(&second).await.expect(200);
    g.claim(&third).await.expect(200);
    g.ask(&second).await.expect(410);

    // Without a connection for a while, but nobody else came: it goes on.
    w.sql("UPDATE plays SET seen_at = seen_at - interval '1 hour'").await;
    g.ask(&third).await.expect(200);
}

#[tokio::test]
async fn of_two_waiting_ones_the_later_wins() {
    let w = World::new().await;
    let p = w.player("waiting@example.com").await;
    let g = &p.game;
    let (first, earlier, later) = (uuid(), uuid(), uuid());
    g.claim(&first).await.expect(200);
    g.claim(&earlier).await.expect(202);
    g.claim(&later).await.expect(202);
    // It has let go, and the earlier one asks first: it still does not get the turn.
    g.let_go(&first).await.expect(204);
    g.claim(&earlier).await.expect(410);
    g.claim(&later).await.expect(200);

    // Told once. "Continue here" with the same turn is a new wish.
    g.claim(&earlier).await.expect(202);
    // Whoever gives up while waiting does not disturb any longer.
    g.let_go(&earlier).await.expect(204);
    assert_eq!(g.ask(&later).await.expect(200).json()["wanted"], false);
}

#[tokio::test]
async fn many_computers_at_the_same_moment() {
    let w = World::new().await;
    let p = w.player("many@example.com").await;
    let turns: Vec<String> = (0..8).map(|_| uuid()).collect();
    let mut open: Vec<_> = Vec::new();
    for turn in turns.clone() {
        let g = p.game.clone();
        open.push(tokio::spawn(async move { g.claim(&turn).await.status }));
    }
    let mut given = 0;
    for o in open {
        given += (o.await.unwrap() == 200) as i32;
    }
    assert_eq!(given, 1);
    // One by one everybody but the last is told that a later one came.
    let mut waiting = 0;
    for turn in &turns {
        let status = p.game.ask(turn).await.status;
        if status == 200 {
            continue;
        }
        match p.game.claim(turn).await.status {
            202 => waiting += 1,
            410 => {}
            s => panic!("{s}"),
        }
    }
    assert_eq!(waiting, 1);
}
