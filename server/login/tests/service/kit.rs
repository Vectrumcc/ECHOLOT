//! A world for one test: a database of its own, the real service as a program of its own, a mail server that keeps everything, browsers
//! and games.

use std::collections::HashMap;
use std::io::{BufRead, BufReader};
use std::process::{Child, Command, Stdio};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use serde_json::{Value, json};
use sqlx::postgres::{PgConnectOptions, PgPoolOptions};
use sqlx::{AssertSqlSafe, ConnectOptions, PgPool};
use tokio::io::{AsyncBufReadExt, AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use uuid::Uuid;

pub const VERIFIER: &str = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
pub const CHALLENGE: &str = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
pub const CALLBACK: &str = "http://127.0.0.1:50123/callback";
pub const WEB_CALLBACK: &str = "http://127.0.0.1:4280/auth/callback";
pub const STATE: &str = "abcdefghijklmnop-_12";
pub const PASSWORD: &str = "zehn Fische im Eis";
pub const PASS_SECRET: &str = "test-secret-only-for-the-tests-0123456789";

pub struct World {
    pub db: PgPool,
    pub name: String,
    pub base: PgConnectOptions,
    pub mails: Mails,
    pub services: Vec<Running>,
}

pub struct Running {
    pub child: Child,
    pub port: u16,
    pub log: Arc<Mutex<String>>,
}

impl World {
    /// Only the database and the mail server.
    pub async fn empty() -> Self {
        let url = std::env::var("TEST_DATABASE_URL").expect(
            "TEST_DATABASE_URL: administrator of a PostgreSQL 17 for the tests, postgres://user:password@127.0.0.1:port/postgres",
        );
        let base: PgConnectOptions = url.parse().expect("TEST_DATABASE_URL");
        let name = format!("echolot_test_{}", Uuid::new_v4().simple());
        let admin = PgPoolOptions::new().max_connections(1).connect_with(base.clone()).await.expect("database for the tests");
        let version: i32 =
            sqlx::query_scalar("SELECT current_setting('server_version_num')::int / 10000").fetch_one(&admin).await.unwrap();
        assert_eq!(version, 17, "the tests need PostgreSQL 17");
        // Roles belong to the whole server, so all test runs share them.
        sqlx::raw_sql(
            "SELECT pg_advisory_lock(4711);
             DO $$ BEGIN
               IF to_regrole('echolot_owner') IS NULL THEN CREATE ROLE echolot_owner LOGIN PASSWORD 'test-owner'; END IF;
               IF to_regrole('echolot_app') IS NULL THEN CREATE ROLE echolot_app LOGIN PASSWORD 'test-app'; END IF;
             END $$;
             SELECT pg_advisory_unlock(4711);",
        )
        .execute(&admin)
        .await
        .unwrap();
        sqlx::raw_sql(AssertSqlSafe(format!("CREATE DATABASE {name}"))).execute(&admin).await.unwrap();
        sqlx::raw_sql(AssertSqlSafe(format!("GRANT CREATE ON DATABASE {name} TO echolot_owner"))).execute(&admin).await.unwrap();
        admin.close().await;
        let options = base.clone().database(&name).options([("search_path", "echolot,public")]);
        let db = PgPoolOptions::new().max_connections(3).connect_with(options).await.unwrap();
        Self { db, name, base, mails: Mails::start().await, services: Vec::new() }
    }

    pub async fn new() -> Self {
        let mut w = Self::empty().await;
        w.start(&[]).await;
        w
    }

    /// Address of the database of this test for one of the two roles.
    pub fn url(&self, role: &str) -> String {
        let password = if role == "echolot_app" { "test-app" } else { "test-owner" };
        format!("postgres://{role}:{password}@{}:{}/{}", self.base.get_host(), self.base.get_port(), self.name)
    }

    pub fn command(&self, port: u16, extra: &[(&str, &str)]) -> Command {
        let mut c = Command::new(env!("CARGO_BIN_EXE_echolot-login"));
        c.env_clear()
            .env("PUBLIC_URL", format!("http://127.0.0.1:{port}"))
            .env("WEB_URL", "http://127.0.0.1:4280")
            .env("DATABASE_URL", self.url("echolot_app"))
            .env("OWNER_DATABASE_URL", self.url("echolot_owner"))
            // Every browser of the tests has an address of its own, as behind a proxy.
            .env("TRUSTED_PROXY", "127.0.0.1")
            .env("SMTP_HOST", "127.0.0.1")
            .env("SMTP_PORT", self.mails.port.to_string())
            .env("MAIL_FROM", "ECHOLOT <echolot@example.com>")
            .env("PASS_SECRET", PASS_SECRET)
            .env("PORT", port.to_string())
            .envs(extra.iter().copied())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped());
        c
    }

    /// A port that was free a moment ago can be the outgoing line of another test by now: then the next one.
    pub async fn start(&mut self, extra: &[(&str, &str)]) -> usize {
        for _ in 0..5 {
            let port = free_port();
            let mut child = self.command(port, extra).spawn().unwrap();
            let log = Arc::new(Mutex::new(String::new()));
            let out = child.stdout.take().unwrap();
            let err = child.stderr.take().unwrap();
            follow(out, log.clone());
            follow(err, log.clone());
            self.services.push(Running { child, port, log });
            let i = self.services.len() - 1;
            for _ in 0..600 {
                if self.log(i).contains(" listens on ") {
                    return i;
                }
                if self.log(i).contains("address in use") {
                    break;
                }
                tokio::time::sleep(Duration::from_millis(50)).await;
            }
            assert!(self.log(i).contains("address in use"), "the service does not start: {}", self.log(i));
            self.services.pop();
        }
        panic!("no free port");
    }

    pub fn log(&self, i: usize) -> String {
        self.services[i].log.lock().unwrap().clone()
    }

    pub fn port(&self) -> u16 {
        self.services[0].port
    }

    /// Plain SQL as the administrator, for looking behind the scenes and for turning clocks.
    pub async fn sql(&self, sql: &str) -> u64 {
        sqlx::raw_sql(AssertSqlSafe(sql.to_owned()))
            .execute(&self.db)
            .await
            .unwrap_or_else(|e| panic!("{sql}: {e}"))
            .rows_affected()
    }

    pub async fn number(&self, sql: &str) -> i64 {
        sqlx::query_scalar(AssertSqlSafe(sql.to_owned())).fetch_one(&self.db).await.unwrap_or_else(|e| panic!("{sql}: {e}"))
    }

    pub fn browser(&self) -> Browser {
        Browser::new(self.port())
    }

    /// Somebody new, signed up through the pages and signed in to a game.
    pub async fn player(&self, email: &str) -> Player {
        let mut browser = self.browser();
        let code = self.sign_up(&mut browser, email).await;
        let game = self.exchange(&code).await;
        Player { browser, game }
    }

    /// From /authorize to the code for the game.
    pub async fn sign_up(&self, b: &mut Browser, email: &str) -> String {
        b.get(&authorize("godot", CALLBACK)).await.expect(200);
        b.get(&goal("/sign-up")).await.expect(200);
        b.submit("/sign-up", &[("email", email), ("password", PASSWORD)]).await.expect(303);
        b.follow().await.expect(200);
        let digits = self.mails.digits(email).await;
        b.submit("/code", &[("code", &digits)]).await.expect(200).code()
    }

    pub async fn sign_in(&self, b: &mut Browser, email: &str, password: &str) -> Answer {
        b.get(&goal("/sign-in")).await.expect(200);
        b.submit("/sign-in", &[("email", email), ("password", password)]).await
    }

    pub async fn exchange(&self, code: &str) -> Game {
        let body = json!({ "client": "godot", "code": code, "verifier": VERIFIER, "redirect_uri": CALLBACK });
        let answer = Game::new(self.port(), "").call("POST", "/api/token", Some(body)).await.expect(200).json();
        let mut game = Game::new(self.port(), answer["token"].as_str().unwrap());
        game.account = answer["account"].as_str().unwrap().to_owned();
        game
    }
}

impl Drop for World {
    fn drop(&mut self) {
        for s in &mut self.services {
            if std::thread::panicking() {
                println!("log of the service:\n{}", s.log.lock().unwrap());
            }
            s.child.kill().ok();
            s.child.wait().ok();
        }
        let (base, name) = (self.base.clone(), self.name.clone());
        // Also after a failed test, when nothing asynchronous runs here any more.
        std::thread::spawn(move || {
            tokio::runtime::Builder::new_current_thread().enable_all().build().unwrap().block_on(async {
                let mut c = base.connect().await.unwrap();
                sqlx::raw_sql(AssertSqlSafe(format!("DROP DATABASE IF EXISTS {name} WITH (FORCE)")))
                    .execute(&mut c)
                    .await
                    .unwrap();
            });
        })
        .join()
        .ok();
    }
}

fn follow(from: impl std::io::Read + Send + 'static, to: Arc<Mutex<String>>) {
    std::thread::spawn(move || {
        for line in BufReader::new(from).lines().map_while(Result::ok) {
            to.lock().unwrap().push_str(&(line + "\n"));
        }
    });
}

pub fn free_port() -> u16 {
    std::net::TcpListener::bind("127.0.0.1:0").unwrap().local_addr().unwrap().port()
}

pub fn authorize(client: &str, redirect_uri: &str) -> String {
    format!(
        "/authorize?client={client}&redirect_uri={}&state={STATE}&code_challenge={CHALLENGE}&code_challenge_method=S256&lang=en",
        encode(redirect_uri)
    )
}

pub fn goal(path: &str) -> String {
    authorize("godot", CALLBACK).replace("/authorize", path)
}

pub fn encode(text: &str) -> String {
    url::form_urlencoded::byte_serialize(text.as_bytes()).collect()
}

pub fn uuid() -> String {
    Uuid::new_v4().to_string()
}

pub fn now() -> i64 {
    std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_millis() as i64
}

// ---------- HTTP ----------

#[derive(Debug, Clone)]
pub struct Answer {
    pub status: u16,
    pub headers: Vec<(String, String)>,
    pub body: String,
}

impl Answer {
    #[track_caller]
    pub fn expect(self, status: u16) -> Self {
        assert_eq!(self.status, status, "{:?}\n{}", self.headers, self.body);
        self
    }

    pub fn header(&self, name: &str) -> &str {
        self.headers.iter().find(|h| h.0 == name).map(|h| h.1.as_str()).unwrap_or_default()
    }

    #[track_caller]
    pub fn json(&self) -> Value {
        serde_json::from_str(&self.body).unwrap_or_else(|e| panic!("{e}: {}", self.body))
    }

    /// The code in the address that leads back to the game.
    #[track_caller]
    pub fn code(&self) -> String {
        let at = self.body.find("code=").unwrap_or_else(|| panic!("no code: {}", self.body)) + 5;
        self.body[at..at + 43].to_owned()
    }
}

pub async fn http(port: u16, method: &str, path: &str, headers: &[(String, String)], body: &[u8]) -> std::io::Result<Answer> {
    let mut line = TcpStream::connect(("127.0.0.1", port)).await?;
    let mut head =
        format!("{method} {path} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\nContent-Length: {}\r\n", body.len());
    for (name, value) in headers {
        head += &format!("{name}: {value}\r\n");
    }
    line.write_all((head + "\r\n").as_bytes()).await?;
    // Whoever refuses a long body may close the line before all of it is there.
    line.write_all(body).await.ok();
    let mut all = Vec::new();
    line.read_to_end(&mut all).await.ok();
    let text = String::from_utf8_lossy(&all);
    let (head, body) = text.split_once("\r\n\r\n").ok_or(std::io::ErrorKind::UnexpectedEof)?;
    let mut lines = head.lines();
    let status = lines.next().and_then(|l| l.split(' ').nth(1)?.parse().ok()).ok_or(std::io::ErrorKind::InvalidData)?;
    let headers = lines.filter_map(|l| l.split_once(": ")).map(|(n, v)| (n.to_ascii_lowercase(), v.to_owned())).collect();
    let headers: Vec<(String, String)> = headers;
    let chunked = headers.iter().any(|h| h.0 == "transfer-encoding" && h.1 == "chunked");
    let body = if chunked { unchunk(body).ok_or(std::io::ErrorKind::UnexpectedEof)? } else { body.to_owned() };
    Ok(Answer { status, headers, body })
}

/// None = the answer was cut off before its end.
fn unchunk(mut body: &str) -> Option<String> {
    let mut all = String::new();
    loop {
        let (length, rest) = body.split_once("\r\n")?;
        let length = usize::from_str_radix(length, 16).ok()?;
        if length == 0 {
            return Some(all);
        }
        all += rest.get(..length)?;
        body = rest.get(length..)?.strip_prefix("\r\n")?;
    }
}

/// Keeps cookies and sends the forms of the page it has open, like a real one.
#[derive(Clone)]
pub struct Browser {
    pub port: u16,
    pub from: String,
    pub cookies: HashMap<String, String>,
    pub origin: String,
    pub extra: Vec<(String, String)>,
    pub page: String,
    pub location: String,
}

impl Browser {
    pub fn new(port: u16) -> Self {
        let r = Uuid::new_v4().into_bytes();
        Self {
            port,
            from: format!("10.{}.{}.{}", r[0], r[1], r[2]),
            cookies: HashMap::new(),
            origin: format!("http://127.0.0.1:{port}"),
            extra: Vec::new(),
            page: String::new(),
            location: String::new(),
        }
    }

    async fn ask(&mut self, method: &str, path: &str, headers: &[(&str, &str)], body: &str) -> Answer {
        let mut all: Vec<(String, String)> = headers.iter().map(|(n, v)| (n.to_string(), v.to_string())).collect();
        all.push(("X-Forwarded-For".into(), self.from.clone()));
        all.extend(self.extra.iter().cloned());
        if !self.cookies.is_empty() {
            let cookies: Vec<String> = self.cookies.iter().map(|(n, v)| format!("{n}={v}")).collect();
            all.push(("Cookie".into(), cookies.join("; ")));
        }
        let answer = http(self.port, method, path, &all, body.as_bytes()).await.unwrap();
        for (_, cookie) in answer.headers.iter().filter(|h| h.0 == "set-cookie") {
            let (name, value) = cookie.split(';').next().unwrap().split_once('=').unwrap();
            if cookie.contains("Max-Age=0") {
                self.cookies.remove(name);
            } else {
                self.cookies.insert(name.into(), value.into());
            }
        }
        self.location = answer.header("location").to_owned();
        if answer.header("content-type").starts_with("text/html") {
            self.page = answer.body.clone();
        }
        answer
    }

    pub async fn get(&mut self, path: &str) -> Answer {
        self.ask("GET", path, &[], "").await
    }

    /// Goes where the last answer leads.
    pub async fn follow(&mut self) -> Answer {
        let to = self.location.clone();
        assert!(to.starts_with('/'), "leads to {to:?}");
        self.get(&to).await
    }

    /// Fills in the form of the open page that goes to `path`.
    pub async fn submit(&mut self, path: &str, fields: &[(&str, &str)]) -> Answer {
        let (action, hidden) = self.form(path, 0);
        self.send(&action, &hidden, fields).await
    }

    pub async fn send(&mut self, action: &str, hidden: &[(String, String)], fields: &[(&str, &str)]) -> Answer {
        let body = url::form_urlencoded::Serializer::new(String::new()).extend_pairs(hidden).extend_pairs(fields).finish();
        let origin = self.origin.clone();
        let headers = [("Origin", origin.as_str()), ("Content-Type", "application/x-www-form-urlencoded")];
        self.ask("POST", action, &headers, &body).await
    }

    /// Address and hidden fields of the n-th form that goes to `path`.
    #[track_caller]
    pub fn form(&self, path: &str, n: usize) -> (String, Vec<(String, String)>) {
        let start = format!("<form method=\"post\" action=\"{path}?");
        let form = self.page.split(&start).nth(n + 1).unwrap_or_else(|| panic!("no form for {path} in {}", self.page));
        let form = form.split("</form>").next().unwrap();
        let action = format!("{path}?{}", unescape(form.split('"').next().unwrap()));
        let hidden = form.split("<input type=\"hidden\" name=\"").skip(1).map(|f| {
            let mut parts = f.split('"');
            (parts.next().unwrap().to_owned(), unescape(parts.nth(1).unwrap()))
        });
        (action, hidden.collect())
    }
}

pub fn unescape(html: &str) -> String {
    html.replace("&#38;", "&").replace("&amp;", "&").replace("&#34;", "\"").replace("&#60;", "<").replace("&#62;", ">")
}

/// The network side of a game.
#[derive(Clone)]
pub struct Game {
    pub port: u16,
    pub token: String,
    pub account: String,
}

impl Game {
    pub fn new(port: u16, token: &str) -> Self {
        Self { port, token: token.into(), account: String::new() }
    }

    pub async fn call(&self, method: &str, path: &str, body: Option<Value>) -> Answer {
        let body = body.map(|b| b.to_string()).unwrap_or_default();
        self.raw(method, path, body.as_bytes()).await
    }

    pub async fn raw(&self, method: &str, path: &str, body: &[u8]) -> Answer {
        let mut headers = vec![("Content-Type".to_owned(), "application/json".to_owned())];
        if !self.token.is_empty() {
            headers.push(("Authorization".into(), format!("Bearer {}", self.token)));
        }
        http(self.port, method, path, &headers, body).await.unwrap()
    }

    pub async fn claim(&self, turn: &str) -> Answer {
        self.call("POST", "/api/play", Some(json!({ "turn": turn }))).await
    }

    pub async fn ask(&self, turn: &str) -> Answer {
        self.call("GET", &format!("/api/play/{turn}"), None).await
    }

    pub async fn let_go(&self, turn: &str) -> Answer {
        self.call("DELETE", &format!("/api/play/{turn}"), None).await
    }

    pub async fn put(&self, slot: &str, body: Value) -> Answer {
        self.call("PUT", &format!("/api/saves/{slot}"), Some(body)).await
    }

    /// Saves on top of `base` and gives back the new version.
    pub async fn save(&self, turn: &str, slot: &str, base: Option<&str>, data: Value) -> String {
        let version = uuid();
        self.put(slot, upload(turn, base, &version, data)).await.expect(200);
        version
    }
}

pub fn upload(turn: &str, base: Option<&str>, version: &str, data: Value) -> Value {
    json!({ "turn": turn, "base": base, "version": version, "played_at": now(), "data": data })
}

pub struct Player {
    pub browser: Browser,
    pub game: Game,
}

// ---------- Mails ----------

/// What the mail server says to a receiver, and how long it thinks about it.
type Mood = (Duration, &'static str);

/// Takes every mail and keeps it.
#[derive(Clone)]
pub struct Mails {
    pub port: u16,
    /// By the first letters of the address.
    moods: Arc<Mutex<HashMap<String, Mood>>>,
    /// Every receiver it was asked for.
    asked: Arc<Mutex<Vec<String>>>,
    all: Arc<Mutex<Vec<(String, String)>>>,
}

impl Mails {
    async fn start() -> Self {
        let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
        let mails = Self {
            port: listener.local_addr().unwrap().port(),
            all: Arc::default(),
            moods: Arc::default(),
            asked: Arc::default(),
        };
        let me = mails.clone();
        tokio::spawn(async move {
            while let Ok((line, _)) = listener.accept().await {
                tokio::spawn(receive(line, me.clone()));
            }
        });
        mails
    }

    /// From now on it behaves like this towards addresses that begin so.
    pub fn mood(&self, start: &str, seconds: u64, answer: &'static str) {
        self.moods.lock().unwrap().insert(start.into(), (Duration::from_secs(seconds), answer));
    }

    pub fn asked(&self, email: &str) -> usize {
        self.asked.lock().unwrap().iter().filter(|a| *a == email).count()
    }

    pub fn to(&self, email: &str) -> Vec<String> {
        self.all.lock().unwrap().iter().filter(|m| m.0 == email).map(|m| m.1.clone()).collect()
    }

    /// Waits for the next mail to this address and takes it out.
    pub async fn next(&self, email: &str) -> String {
        let end = Instant::now() + Duration::from_secs(10);
        while Instant::now() < end {
            {
                let mut all = self.all.lock().unwrap();
                if let Some(i) = all.iter().position(|m| m.0 == email) {
                    return all.remove(i).1;
                }
            }
            tokio::time::sleep(Duration::from_millis(20)).await;
        }
        panic!("no mail to {email}");
    }

    pub async fn digits(&self, email: &str) -> String {
        let mail = self.next(email).await;
        digits_in(&mail).unwrap_or_else(|| panic!("no digits in {mail}"))
    }
}

pub fn digits_in(mail: &str) -> Option<String> {
    mail.lines().map(str::trim).find(|l| l.len() == 6 && l.bytes().all(|b| b.is_ascii_digit())).map(str::to_owned)
}

async fn receive(line: TcpStream, mails: Mails) -> Option<()> {
    let (from, mut to) = line.into_split();
    let mut lines = tokio::io::BufReader::new(from).lines();
    to.write_all(b"220 test\r\n").await.ok()?;
    let mut receiver = String::new();
    while let Some(line) = lines.next_line().await.ok()? {
        let answer = match line.to_ascii_uppercase().split([' ', ':']).next()? {
            "RCPT" => {
                receiver = line.split(['<', '>']).nth(1)?.to_owned();
                mails.asked.lock().unwrap().push(receiver.clone());
                let mood = mails.moods.lock().unwrap().iter().find(|m| receiver.starts_with(m.0.as_str())).map(|m| *m.1);
                let (time, answer) = mood.unwrap_or((Duration::ZERO, "250 ok\r\n"));
                tokio::time::sleep(time).await;
                answer
            }
            "DATA" => {
                to.write_all(b"354 go\r\n").await.ok()?;
                let mut text = String::new();
                loop {
                    let line = lines.next_line().await.ok()??;
                    if line == "." {
                        break;
                    }
                    text += &(line + "\n");
                }
                mails.all.lock().unwrap().push((receiver.clone(), text));
                "250 ok\r\n"
            }
            "QUIT" => return None,
            _ => "250 ok\r\n",
        };
        to.write_all(answer.as_bytes()).await.ok()?;
    }
    None
}
