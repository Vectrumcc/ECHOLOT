//! One look at a page: language, cookies, where it came from, and the check of every form.

use std::collections::HashMap;
use std::net::IpAddr;

use askama::Template;
use axum::body::to_bytes;
use axum::extract::{FromRequest, FromRequestParts, Request};
use axum::http::header::{CONTENT_TYPE, COOKIE, LOCATION, ORIGIN, RETRY_AFTER, SET_COOKIE};
use axum::http::request::Parts;
use axum::http::{HeaderMap, HeaderValue, StatusCode};
use axum::response::{IntoResponse, Response};
use url::form_urlencoded;
use uuid::Uuid;

use super::goal::Goal;
use super::texts::{Lang, soon};
use super::{Broken, Message, Plain};
use crate::App;
use crate::db::{Signed, Tx};
use crate::secrets::{is_token, same, seal, token};
use crate::server::{Peer, sender};

/// A page and its forms need little; everything longer is not from one of our pages.
const MOST_FORM: usize = 8 * 1024;

/// Cookies. `Mail` belongs to the six digits, `Form` to the token in every form. `Known` stays after signing out and says which accounts
/// this browser has signed in to before; it opens nothing and only gives it limits of its own (tries.rs).
#[derive(Clone, Copy)]
pub enum Cookie {
    Session,
    Mail,
    Form,
    Known,
}

/// So many accounts a browser remembers.
const MOST_KNOWN: usize = 5;

pub struct Visit {
    pub app: App,
    pub lang: Lang,
    pub goal: Option<Goal>,
    pub from: IpAddr,
    pub query: HashMap<String, String>,
    path: String,
    cookies: HashMap<String, String>,
    form: String,
}

impl Visit {
    fn read(parts: &Parts, app: &App) -> Result<Self, Response> {
        let query = form(parts.uri.query().unwrap_or_default().as_bytes());
        let lang = Lang::of(parts.uri.query(), &parts.headers);
        let goal = Goal::read(&query, &app.settings).map_err(|()| {
            Message {
                v: Plain { lang },
                title: lang.t("So geht es nicht weiter", "This leads nowhere"),
                text: lang.t(
                    "Diese Adresse ist unvollständig oder falsch. Geh zurück ins Spiel und wähle noch einmal „Anmelden“.",
                    "This address is incomplete or wrong. Go back to the game and choose “Sign in” again.",
                ),
                link: None,
            }
            .answer(StatusCode::BAD_REQUEST)
        })?;
        let peer = parts.extensions.get::<Peer>().expect("the server sets it");
        let mut visit = Self {
            from: sender(app, *peer, &parts.headers),
            app: app.clone(),
            lang,
            goal,
            query,
            path: parts.uri.path().to_owned(),
            cookies: cookies(&parts.headers),
            form: String::new(),
        };
        visit.form = visit.cookie(Cookie::Form).map_or_else(token, str::to_owned);
        Ok(visit)
    }

    /// Only what we once set ourselves looks like this.
    pub fn cookie(&self, which: Cookie) -> Option<&str> {
        self.cookies.get(&self.name(which)).map(String::as_str).filter(|v| is_token(v))
    }

    /// __Host-: the browser takes it only over https and only from this very address, not from a neighbour below the same domain.
    fn name(&self, which: Cookie) -> String {
        let name = match which {
            Cookie::Session => "echolot-login",
            Cookie::Mail => "echolot-mail",
            Cookie::Form => "echolot-form",
            Cookie::Known => "echolot-known",
        };
        if self.app.settings.https() { format!("__Host-{name}") } else { name.to_owned() }
    }

    /// An empty value takes the cookie away.
    pub fn set(&self, answer: &mut Response, which: Cookie, value: &str) {
        let time = match which {
            _ if value.is_empty() => "; Max-Age=0",
            Cookie::Session => "; Max-Age=7776000",
            Cookie::Mail => "; Max-Age=3600",
            Cookie::Form => "",
            // Browsers keep nothing for longer than 400 days.
            Cookie::Known => "; Max-Age=34560000",
        };
        let secure = if self.app.settings.https() { "; Secure" } else { "" };
        let text = format!("{}={value}; Path=/; HttpOnly; SameSite=Lax{time}{secure}", self.name(which));
        answer.headers_mut().append(SET_COOKIE, HeaderValue::from_str(&text).expect("only plain characters"));
    }

    /// The number this browser got when it signed in to this account before.
    pub fn known(&self, account: Uuid) -> Option<Uuid> {
        self.remembered().find(|(a, ..)| *a == account).map(|(_, browser, _)| browser)
    }

    /// Account, number of the browser, and the entry itself. Only what we have sealed ourselves counts.
    fn remembered(&self) -> impl Iterator<Item = (Uuid, Uuid, &str)> {
        let all = self.cookies.get(&self.name(Cookie::Known)).map_or("", String::as_str);
        all.split('~').take(MOST_KNOWN).filter_map(|entry| {
            let (front, sealed) = entry.rsplit_once('.')?;
            let (account, browser) = front.split_once('.')?;
            same(sealed, &seal(&self.app.keys.known, front)).then_some(())?;
            Some((account.parse().ok()?, browser.parse().ok()?, entry))
        })
    }

    /// Somebody has signed in to this account here.
    pub fn remember(&self, answer: &mut Response, account: Uuid) {
        let front = format!("{}.{}", account.simple(), self.known(account).unwrap_or_else(Uuid::new_v4).simple());
        let entry = format!("{front}.{}", seal(&self.app.keys.known, &front));
        let others = self.remembered().filter(|(a, ..)| *a != account).map(|(.., entry)| entry);
        let all: Vec<&str> = std::iter::once(entry.as_str()).chain(others).take(MOST_KNOWN).collect();
        self.set(answer, Cookie::Known, &all.join("~"));
    }

    /// The account no longer exists.
    pub fn no_longer(&self, answer: &mut Response, account: Uuid) {
        let others: Vec<&str> = self.remembered().filter(|(a, ..)| *a != account).map(|(.., entry)| entry).collect();
        self.set(answer, Cookie::Known, &others.join("~"));
    }

    /// The account whose browser this is, with a transaction that sees it.
    pub async fn signed_in(&self) -> Result<Option<(Tx, Signed)>, Broken> {
        let found = self.session().await?;
        if let Some((_, who)) = &found {
            self.app.limits.request(who.session).map_err(Broken::TooMany)?;
        }
        Ok(found)
    }

    /// The same without counting, for one answer that needs several transactions.
    pub async fn session(&self) -> sqlx::Result<Option<(Tx, Signed)>> {
        match self.cookie(Cookie::Session) {
            Some(token) => self.app.db.with_token(token, &["browser"]).await,
            None => Ok(None),
        }
    }

    // ---------- Used by the pages ----------

    pub fn t<'a>(&self, de: &'a str, en: &'a str) -> &'a str {
        self.lang.t(de, en)
    }

    /// Address of another page, with the way back to the game and the language.
    pub fn to(&self, path: &str) -> String {
        self.address(path, self.lang)
    }

    fn address(&self, path: &str, lang: Lang) -> String {
        let goal = self.goal.as_ref().map(|g| g.query() + "&").unwrap_or_default();
        format!("{path}?{goal}lang={}", lang.code())
    }

    /// This page in the other language.
    pub fn other(&self) -> Option<String> {
        let path = match self.path.as_str() {
            "/code/again" => "/code",
            "/continue" => return None,
            path => path,
        };
        Some(self.address(path, if self.lang == Lang::De { Lang::En } else { Lang::De }))
    }

    /// The hidden token of a form: only a page that knows the cookie can make it, and it fits no other form.
    pub fn token(&self, path: &str) -> String {
        seal(&self.form, path)
    }

    pub fn cancel(&self) -> Option<String> {
        self.goal.as_ref().map(|g| g.back("error", "access_denied"))
    }

    // ---------- Answers ----------

    pub fn show(&self, status: StatusCode, page: &impl Template) -> Response {
        let mut answer = html(status, page);
        if self.cookie(Cookie::Form).is_none() {
            self.set(&mut answer, Cookie::Form, &self.form);
        }
        answer
    }

    /// On to another page of ours.
    pub fn lead(&self, path: &str) -> Response {
        let to = HeaderValue::from_str(&self.to(path)).expect("an address");
        (StatusCode::SEE_OTHER, [(LOCATION, to)]).into_response()
    }

    /// A page with nothing but a text and perhaps a way on.
    pub fn message(&self, status: StatusCode, title: &str, text: &str, link: Option<(&str, &str)>) -> Response {
        let link = link.map(|(path, name)| (self.to(path), name));
        self.show(status, &Message { v: Plain { lang: self.lang }, title, text, link })
    }

    pub fn slow_down(&self, seconds: u64) -> Response {
        self.patience(seconds, "", None)
    }

    /// After too many passwords there is another way in, and it is open at once.
    pub fn slow_password(&self, seconds: u64) -> Response {
        let hint = self.t("Mit „Passwort vergessen“ kommst du sofort hinein.", "With “Forgotten password” you get in at once.");
        self.patience(seconds, hint, Some((self.to("/forgot"), self.t("Passwort vergessen", "Forgotten password"))))
    }

    fn patience(&self, seconds: u64, hint: &str, link: Option<(String, &str)>) -> Response {
        let text = format!(
            "{} {}. {hint}",
            self.t("Das waren zu viele Versuche. Weiter geht es", "Those were too many tries. It goes on"),
            soon(self.lang, seconds)
        );
        let title = self.t("Einen Moment Geduld", "A moment of patience");
        let mut answer =
            self.message(StatusCode::TOO_MANY_REQUESTS, title, text.trim(), link.as_ref().map(|l| (l.0.as_str(), l.1)));
        answer.headers_mut().insert(RETRY_AFTER, HeaderValue::from(seconds));
        answer
    }
}

impl FromRequestParts<App> for Visit {
    type Rejection = Response;

    async fn from_request_parts(parts: &mut Parts, app: &App) -> Result<Self, Response> {
        Self::read(parts, app)
    }
}

/// A form that really comes from one of our own pages.
pub struct Posted {
    pub v: Visit,
    fields: HashMap<String, String>,
}

impl Posted {
    pub fn get(&self, name: &str) -> &str {
        self.fields.get(name).map(String::as_str).unwrap_or_default()
    }
}

impl FromRequest<App> for Posted {
    type Rejection = Response;

    async fn from_request(request: Request, app: &App) -> Result<Self, Response> {
        let (parts, body) = request.into_parts();
        let v = Visit::read(&parts, app)?;
        let body = to_bytes(body, MOST_FORM).await.map_err(|_| StatusCode::PAYLOAD_TOO_LARGE.into_response())?;
        let fields = form(&body);
        let known = v.cookie(Cookie::Form).is_some();
        let sealed = fields.get("token").is_some_and(|t| same(t, &v.token(&v.path)));
        if !(ours(&parts.headers, &app.settings.public_url) && known && sealed) {
            return Err(v.message(
                StatusCode::FORBIDDEN,
                v.t("Diese Seite ist zu alt", "This page is too old"),
                v.t(
                    "Lade sie noch einmal. Dein Browser muss für diese Seite Cookies erlauben.",
                    "Load it again. Your browser has to allow cookies for this page.",
                ),
                Some(("/sign-in", v.t("Zur Anmeldung", "To the sign-in"))),
            ));
        }
        Ok(Self { v, fields })
    }
}

/// Because of our `Referrer-Policy: no-referrer` browsers hide the origin of a form ("null"). They then still say whether it is the same
/// place, and no page can write that header itself.
fn ours(headers: &HeaderMap, public_url: &str) -> bool {
    let get = |name: &str| headers.get(name).and_then(|v| v.to_str().ok());
    match get(ORIGIN.as_str()) {
        Some("null") => get("sec-fetch-site") == Some("same-origin"),
        origin => origin == Some(public_url),
    }
}

fn form(text: &[u8]) -> HashMap<String, String> {
    form_urlencoded::parse(text).into_owned().collect()
}

fn cookies(headers: &HeaderMap) -> HashMap<String, String> {
    let all = headers.get_all(COOKIE).iter().filter_map(|v| v.to_str().ok()).flat_map(|v| v.split(';'));
    all.filter_map(|c| c.trim().split_once('=')).map(|(n, v)| (n.to_owned(), v.to_owned())).collect()
}

pub fn html(status: StatusCode, page: &impl Template) -> Response {
    match page.render() {
        Ok(text) => (status, [(CONTENT_TYPE, "text/html; charset=utf-8")], text).into_response(),
        Err(_) => Broken::Down.into_response(),
    }
}
