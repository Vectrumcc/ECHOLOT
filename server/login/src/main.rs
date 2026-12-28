//! Accounts and saves of ECHOLOT (README.md).
#![forbid(unsafe_code)]

mod api;
mod db;
mod limits;
mod line;
mod mail;
mod pages;
mod secrets;
mod server;
mod settings;

use std::io::{Read, Write};
use std::net::{IpAddr, Ipv4Addr, Ipv6Addr, SocketAddr, TcpStream};
use std::process::ExitCode;
use std::sync::Arc;
use std::time::Duration;

use tokio::net::TcpListener;
use tokio::sync::mpsc;

use crate::db::Db;
use crate::limits::Limits;
use crate::mail::{Mail, Post};
use crate::secrets::{Keys, Passwords};
use crate::settings::Settings;

/// What every request needs.
pub struct Service {
    settings: Settings,
    keys: Keys,
    db: Db,
    limits: Limits,
    passwords: Passwords,
    mails: mpsc::Sender<Mail>,
}

pub type App = Arc<Service>;

impl Service {
    /// Never waits, so that the time of an answer says nothing about a mail.
    fn send(&self, mail: Mail) {
        if self.mails.try_send(mail).is_err() {
            log("Too many mails are waiting, one was dropped.");
        }
    }
}

/// The log says what the service was started with and what broke. Never e-mails, addresses, tokens, digits or saves.
pub fn log(text: &str) {
    // Not println: it would end the service if nobody reads the log any more.
    writeln!(std::io::stdout(), "{text}").ok();
}

#[tokio::main]
async fn main() -> ExitCode {
    if std::env::args().nth(1).as_deref() == Some("--health") {
        return if healthy() { ExitCode::SUCCESS } else { ExitCode::FAILURE };
    }
    match run().await {
        Ok(()) => ExitCode::SUCCESS,
        Err(text) => {
            writeln!(std::io::stderr(), "{text}").ok();
            ExitCode::FAILURE
        }
    }
}

async fn run() -> Result<(), String> {
    let settings = Settings::read(|name| std::env::var(name).ok())?;
    let post = Post::new(settings.mail.as_ref())?;
    let db = Db::start(&settings.app, &settings.owner).await?;
    let listen = settings.listen;
    let listener = TcpListener::bind(listen).await.map_err(|e| format!("Cannot listen on {listen}: {}", e.kind()))?;
    log(&format!("Login for {} listens on {listen}.", settings.public_url));
    if settings.mail.is_none() {
        log("SMTP_HOST is not set: instead of a mail, six digits go into this log.");
    }
    if settings.proxies.is_empty() {
        log("TRUSTED_PROXY is not set: all players behind a proxy count as one computer and share its limits. See README.md.");
    }
    let tidy = tokio::spawn(db::housekeeping::run(settings.owner.clone(), post.clone()));
    let (mails, sending) = post.start();
    let keys = Keys::new(&settings.pass_secret);
    let service = Service { settings, keys, db, limits: Limits::default(), passwords: Passwords::new(), mails };
    server::serve(listener, Arc::new(service)).await;
    tidy.abort();
    // The last mails still go out, but the end does not wait for them forever.
    tokio::time::timeout(Duration::from_secs(5), sending).await.ok();
    Ok(())
}

/// Health check of the container, without curl in the image.
fn healthy() -> bool {
    let env = |name: &str| std::env::var(name).ok();
    // "Everywhere" is no address one could ask.
    let ip = match env("LISTEN").and_then(|v| v.parse().ok()) {
        None | Some(IpAddr::V4(Ipv4Addr::UNSPECIFIED)) => Ipv4Addr::LOCALHOST.into(),
        Some(IpAddr::V6(Ipv6Addr::UNSPECIFIED)) => Ipv6Addr::LOCALHOST.into(),
        Some(ip) => ip,
    };
    let port = env("PORT").and_then(|v| v.parse().ok()).unwrap_or(8080);
    let ask = || -> std::io::Result<bool> {
        let time = Duration::from_secs(4);
        let mut line = TcpStream::connect_timeout(&SocketAddr::new(ip, port), time)?;
        line.set_read_timeout(Some(time))?;
        line.write_all(b"GET /healthz HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n")?;
        let mut answer = [0; 12];
        line.read_exact(&mut answer)?;
        Ok(&answer == b"HTTP/1.1 200")
    };
    ask().unwrap_or(false)
}
