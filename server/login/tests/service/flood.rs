//! Thousands of broken requests to every address: the service keeps running and its memory does not grow without end.

use std::time::Duration;

use rand::RngExt;
use serde_json::json;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::TcpStream;

use crate::kit::*;

const PATHS: &[&str] = &[
    "/",
    "/authorize",
    "/continue",
    "/sign-in",
    "/sign-up",
    "/forgot",
    "/code",
    "/code/again",
    "/account",
    "/account/restore",
    "/account/email",
    "/account/password",
    "/account/delete",
    "/account/data",
    "/account/sign-out",
    "/account/sign-out-everywhere",
    "/style.css",
    "/fonts/x",
    "/healthz",
    "/api/token",
    "/api/me",
    "/api/sign-out",
    "/api/time",
    "/api/play",
    "/api/play/x",
    "/api/saves/journey",
    "/api/saves/x/earlier",
    "/api/pass",
];

fn noise(length: usize) -> Vec<u8> {
    let mut bytes = vec![0; length];
    rand::rng().fill(&mut bytes[..]);
    bytes
}

fn memory(id: u32) -> u64 {
    let status = std::fs::read_to_string(format!("/proc/{id}/status")).unwrap();
    let line = status.lines().find(|l| l.starts_with("VmRSS:")).unwrap();
    line.split_whitespace().nth(1).unwrap().parse::<u64>().unwrap() / 1024
}

/// One broken request. Whatever comes back is fine, except for a fault of the service.
async fn broken(port: u16, token: &str, i: usize) -> Option<u16> {
    let path = PATHS[i % PATHS.len()];
    let r = |n: usize| rand::rng().random_range(0..n);
    let method = ["GET", "POST", "PUT", "DELETE", "PATCH", "HEAD", "BREW"][r(7)];
    let mut line = TcpStream::connect(("127.0.0.1", port)).await.ok()?;
    let sign = if r(2) == 0 { format!("Authorization: Bearer {token}\r\n") } else { String::new() };
    let query = ["", "?client=godot", "?%ff%00=%", "?lang=de&lang=en", "?client=web&redirect_uri=%0d%0aX:1&state=%00"][r(5)];
    let body = match r(6) {
        0 => noise(300),
        1 => b"{\"turn\":\"\",\"data\":{\"a\":\"\\u0000\"}}".to_vec(),
        2 => "[".repeat(60_000).into_bytes(),
        3 => format!("{{\"turn\":\"{}\",\"base\":null,\"version\":\"{}\",\"played_at\":1e300,\"data\":{{}}}}", uuid(), uuid())
            .into_bytes(),
        4 => b"token=%ff&email=%00%0d%0a&password=%&code=&id=".to_vec(),
        _ => Vec::new(),
    };
    let request = match r(8) {
        // No http at all.
        0 => noise(500),
        // Says more than it sends, and goes.
        1 => format!("{method} {path} HTTP/1.1\r\nHost: x\r\n{sign}Content-Length: 5000\r\n\r\nabc").into_bytes(),
        2 => format!("{method} {path} HTTP/1.1\r\nHost: x\r\n{sign}Transfer-Encoding: chunked\r\n\r\nzz\r\n").into_bytes(),
        3 => format!("{method} {path}{query} HTTP/1.1\r\nCookie: {}\r\n\r\n", "a=b; ".repeat(9000)).into_bytes(),
        4 => {
            let mut b = format!("{method} {path}{query} HTTP/1.1\r\nHost: x\r\nCookie: echolot-login=").into_bytes();
            b.extend(noise(43).iter().map(|b| b | 0x80));
            b.extend(b"\r\n\r\n");
            b
        }
        _ => {
            let head = format!(
                "{method} {path}{query} HTTP/1.1\r\nHost: x\r\n{sign}X-Forwarded-For: ü,,1\r\nConnection: close\r\nContent-Length: {}\r\n\r\n",
                body.len()
            );
            [head.into_bytes(), body].concat()
        }
    };
    line.write_all(&request).await.ok();
    line.shutdown().await.ok();
    let mut answer = Vec::new();
    tokio::time::timeout(Duration::from_secs(40), line.read_to_end(&mut answer)).await.expect("no answer in time").ok();
    String::from_utf8_lossy(&answer).split(' ').nth(1).and_then(|s| s.parse().ok())
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn thousands_of_broken_requests() {
    let w = World::new().await;
    let p = w.player("flood@example.com").await;
    let (port, id) = (w.port(), w.services[0].child.id());
    let turn = uuid();
    p.game.claim(&turn).await.expect(200);
    p.game.save(&turn, "journey", None, json!({ "n": 1 })).await;

    let round = async |requests: usize| {
        let workers: Vec<_> = (0..32)
            .map(|k| {
                let token = p.game.token.clone();
                tokio::spawn(async move {
                    let mut answers = Vec::new();
                    for i in (k..requests).step_by(32) {
                        // Signing out would be a valid request, and the end of this test.
                        let token = if PATHS[i % PATHS.len()].contains("sign-out") { "x" } else { token.as_str() };
                        answers.extend(broken(port, token, i).await);
                    }
                    answers
                })
            })
            .collect();
        let mut all = Vec::new();
        for worker in workers {
            all.extend(worker.await.unwrap());
        }
        all
    };
    let mut answers = round(4000).await;
    let warm = memory(id);
    answers.extend(round(12_000).await);
    let after = memory(id);
    assert!(answers.len() > 8000, "{}", answers.len());
    let faults = answers.iter().filter(|s| **s >= 500).count();
    assert_eq!(faults, 0, "{}", w.log(0));
    assert!(!w.log(0).contains("fault"), "{}", w.log(0));
    assert!(after < warm + 25, "memory: {warm} MB, then {after} MB");

    // And everything is as before.
    w.sql("UPDATE plays SET turn = NULL").await;
    let saves = p.game.claim(&turn).await;
    let saves = if saves.status == 429 {
        tokio::time::sleep(Duration::from_secs(61)).await;
        p.game.claim(&turn).await
    } else {
        saves
    };
    assert_eq!(saves.expect(200).json()["saves"]["journey"]["data"], json!({ "n": 1 }));
    w.player("after@example.com").await;
}

/// Whoever opens lines and says nothing loses them again and keeps nobody out.
#[tokio::test]
async fn silent_lines() {
    let w = World::new().await;
    let mut silent = Vec::new();
    for _ in 0..200 {
        let mut line = TcpStream::connect(("127.0.0.1", w.port())).await.unwrap();
        line.write_all(b"POST /api/token HTTP/1.1\r\nHost:").await.unwrap();
        silent.push(line);
    }
    http(w.port(), "GET", "/healthz", &[], b"").await.unwrap().expect(200);
    let mut rest = Vec::new();
    let closed = tokio::time::timeout(Duration::from_secs(30), silent[0].read_to_end(&mut rest)).await;
    assert!(closed.is_ok(), "still open");
}

/// Lines that ask for a lot and never read the answer.
async fn deaf(port: u16, lines: usize) -> Vec<TcpStream> {
    let request = b"GET /fonts/barlow-latin-400-normal.woff2 HTTP/1.1\r\nHost: x\r\n\r\n".repeat(400);
    let mut all = Vec::new();
    for _ in 0..lines {
        let line = tokio::net::TcpSocket::new_v4().unwrap();
        line.set_recv_buffer_size(4096).unwrap();
        let mut line = line.connect(([127, 0, 0, 1], port).into()).await.unwrap();
        tokio::time::timeout(Duration::from_millis(5), line.write_all(&request)).await.ok();
        all.push(line);
    }
    all
}

fn open_lines(id: u32) -> usize {
    let all = std::fs::read_dir(format!("/proc/{id}/fd")).unwrap();
    all.filter(|f| {
        f.as_ref().is_ok_and(|f| std::fs::read_link(f.path()).is_ok_and(|to| to.to_string_lossy().starts_with("socket:")))
    })
    .count()
}

#[tokio::test]
async fn whoever_never_reads_loses_the_line() {
    let w = World::new().await;
    let id = w.services[0].child.id();
    let before = open_lines(id);
    let _lines = deaf(w.port(), 60).await;
    for i in 0.. {
        if open_lines(id) >= before + 50 {
            break;
        }
        assert!(i < 50, "{before}, then {}", open_lines(id));
        tokio::time::sleep(Duration::from_millis(100)).await;
    }
    tokio::time::sleep(Duration::from_secs(40)).await;
    assert!(open_lines(id) <= before + 5, "{before}, then {}", open_lines(id));
}

/// All places are taken, and nobody reads: it still ends when it is told to.
#[tokio::test]
async fn it_ends_even_when_it_is_full() {
    let mut w = World::new().await;
    let mut lines = Vec::new();
    for _ in 0..1005 {
        lines.push(TcpStream::connect(("127.0.0.1", w.port())).await.unwrap());
    }
    tokio::time::sleep(Duration::from_secs(1)).await;
    let id = w.services[0].child.id().to_string();
    assert!(std::process::Command::new("kill").arg(&id).status().unwrap().success());
    for _ in 0..120 {
        if let Some(status) = w.services[0].child.try_wait().unwrap() {
            assert!(status.success());
            return;
        }
        tokio::time::sleep(Duration::from_millis(100)).await;
    }
    panic!("still running");
}

/// An account with as many earlier saves as it can have, each as large as it can be.
async fn full_history(w: &World, email: &str) -> Player {
    let p = w.player(email).await;
    for i in 0..200 {
        let lost = json!({ "version": uuid(), "played_at": i * 60_000, "data": { "title": format!("Nr. {i}."), "x": "x".repeat(65_000) } });
        p.game.call("POST", &format!("/api/saves/{}/earlier", ["journey", "crew"][i % 2]), Some(lost)).await.expect(204);
    }
    w.sql("INSERT INTO save_history SELECT gen_random_uuid(), account_id, slot, gen_random_uuid(), data, now(), 'godot', 'hour', now() - n * interval '1 hour'
           FROM (SELECT DISTINCT ON (slot) * FROM save_history) h, generate_series(1, 10) n").await;
    p
}

#[tokio::test]
async fn a_full_history_can_be_seen_and_downloaded() {
    let w = World::new().await;
    let mut p = full_history(&w, "full@example.com").await;
    // Only what somebody recognises a save by is taken out of it: for a crew that is one level further down.
    let page = p.browser.get("/account").await.expect(200).body;
    assert_eq!(page.matches("action=\"/account/restore").count(), 220);
    assert!(page.contains("<b>Nr. 0.</b>") && page.contains("<b>Nr. 198.</b>"));
    let all = p.browser.get("/account/data").await.expect(200).json();
    let earlier = all["earlier_saves"].as_array().unwrap();
    assert_eq!(earlier.len(), 220);
    assert!(earlier.iter().all(|s| s["data"]["x"].as_str().unwrap().len() == 65_000));
    assert_eq!(all["saves"], json!([]));
}

#[tokio::test]
async fn many_downloads_nobody_reads() {
    let w = World::new().await;
    let p = full_history(&w, "slow@example.com").await;
    let id = w.services[0].child.id();
    let before = memory(id);
    let cookies: Vec<String> = p.browser.cookies.iter().map(|(n, v)| format!("{n}={v}")).collect();
    let mut lines = Vec::new();
    for _ in 0..40 {
        for path in ["/account/data", "/account"] {
            let line = tokio::net::TcpSocket::new_v4().unwrap();
            line.set_recv_buffer_size(4096).unwrap();
            let mut line = line.connect(([127, 0, 0, 1], w.port()).into()).await.unwrap();
            line.write_all(format!("GET {path} HTTP/1.1\r\nHost: x\r\nCookie: {}\r\n\r\n", cookies.join("; ")).as_bytes())
                .await
                .unwrap();
            lines.push(line);
        }
    }
    let mut most = 0;
    for _ in 0..50 {
        most = most.max(memory(id));
        tokio::time::sleep(Duration::from_millis(100)).await;
    }
    assert!(most < before + 60, "{before} MB, then {most} MB");
    // They hold no connection to the database either.
    p.game.call("GET", "/api/me", None).await.expect(200);
}

#[tokio::test]
async fn too_many_requests_of_one_browser() {
    let w = World::new().await;
    let mut p = w.player("fast@example.com").await;
    let mut slowed = None;
    for _ in 0..620 {
        let answer = p.browser.get("/account").await;
        if answer.status == 429 {
            slowed = Some(answer);
            break;
        }
    }
    let slowed = slowed.expect("nothing slows it down");
    assert!((1..=61).contains(&slowed.header("retry-after").parse::<u64>().unwrap()));
    assert!(slowed.body.contains("A moment of patience"));
    // The game of the same player goes on.
    p.game.call("GET", "/api/me", None).await.expect(200);
}

/// Without a proxy in between, one computer cannot take all the places.
#[tokio::test]
async fn one_computer_gets_so_many_lines() {
    let mut w = World::empty().await;
    w.start(&[("TRUSTED_PROXY", "192.0.2.1")]).await;
    let mut lines = Vec::new();
    for _ in 0..100 {
        lines.push(TcpStream::connect(("127.0.0.1", w.port())).await.unwrap());
    }
    tokio::time::sleep(Duration::from_millis(300)).await;
    assert!(http(w.port(), "GET", "/healthz", &[], b"").await.is_err());
    lines.truncate(50);
    tokio::time::sleep(Duration::from_millis(300)).await;
    http(w.port(), "GET", "/healthz", &[], b"").await.unwrap().expect(200);
}

#[tokio::test]
async fn too_many_requests_of_one_game() {
    let w = World::new().await;
    let p = w.player("fast@example.com").await;
    let mut slowed = None;
    for _ in 0..620 {
        let answer = p.game.call("GET", "/api/me", None).await;
        if answer.status == 429 {
            slowed = Some(answer);
            break;
        }
    }
    let slowed = slowed.expect("nothing slows it down");
    assert_eq!(slowed.json(), json!({ "error": "slow_down" }));
    assert!((1..=61).contains(&slowed.header("retry-after").parse::<u64>().unwrap()));
}
