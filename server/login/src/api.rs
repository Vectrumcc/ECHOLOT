//! What the games ask for. The interface is in README.md.

mod play;
pub mod saves;

use std::time::{SystemTime, UNIX_EPOCH};

use axum::body::{Bytes, to_bytes};
use axum::extract::{FromRequest, FromRequestParts, Request, State};
use axum::http::header::{AUTHORIZATION, CONTENT_TYPE, RETRY_AFTER};
use axum::http::request::Parts;
use axum::http::{HeaderValue, StatusCode};
use axum::response::{IntoResponse, Response};
use axum::routing::{get, post, put};
use axum::{Json, Router};
use serde::{Deserialize, Serialize};
use serde_json::json;
use uuid::Uuid;

use crate::db::{Signed, Tx, act_as, alone, reason, seen};
use crate::pages::texts::masked;
use crate::secrets::{challenge, hash, is_token, pass, same, token};
use crate::{App, log};

/// 64 KB for a save, and a little for what is around it.
const MOST_DATA: usize = 64 * 1024;
const MOST_BODY: usize = MOST_DATA + 1024;

pub fn routes() -> Router<App> {
    Router::new()
        .route("/token", post(exchange))
        .route("/me", get(me))
        .route("/sign-out", post(sign_out))
        .route("/time", get(|| async { Json(json!({ "now": now() })) }))
        .route("/play", post(play::claim))
        .route("/play/{turn}", get(play::ask).delete(play::let_go))
        .route("/saves/{slot}", put(saves::store))
        .route("/saves/{slot}/earlier", post(saves::earlier))
        .route("/pass", get(relay_pass))
        .fallback(|| async { StatusCode::NOT_FOUND })
}

pub fn now() -> i64 {
    SystemTime::now().duration_since(UNIX_EPOCH).map_or(0, |d| d.as_millis() as i64)
}

/// Answers that are not the wished one. The words are part of the interface.
#[derive(Debug, PartialEq)]
pub enum No {
    Bad,
    SignedOut,
    NotFound,
    Gone,
    TooLarge,
    SlowDown(u64),
    Unavailable,
}

type Answer<T = Response> = Result<T, No>;

impl IntoResponse for No {
    fn into_response(self) -> Response {
        let status = match self {
            Self::Bad => StatusCode::BAD_REQUEST,
            Self::SignedOut => StatusCode::UNAUTHORIZED,
            Self::NotFound => StatusCode::NOT_FOUND,
            Self::Gone => StatusCode::GONE,
            Self::TooLarge => StatusCode::PAYLOAD_TOO_LARGE,
            Self::SlowDown(_) => StatusCode::TOO_MANY_REQUESTS,
            Self::Unavailable => StatusCode::SERVICE_UNAVAILABLE,
        };
        let mut answer = error(status);
        if let Self::SlowDown(seconds) = self {
            answer.headers_mut().insert(RETRY_AFTER, HeaderValue::from(seconds));
        }
        answer
    }
}

pub fn error(status: StatusCode) -> Response {
    let (status, word) = match status {
        StatusCode::UNAUTHORIZED => (status, "signed_out"),
        StatusCode::CONFLICT => (status, "conflict"),
        StatusCode::GONE => (status, "gone"),
        StatusCode::PAYLOAD_TOO_LARGE => (status, "too_large"),
        StatusCode::TOO_MANY_REQUESTS => (status, "slow_down"),
        // A wrong method: here is nothing of that kind either.
        StatusCode::NOT_FOUND | StatusCode::METHOD_NOT_ALLOWED => (StatusCode::NOT_FOUND, "not_found"),
        s if s.is_client_error() => (StatusCode::BAD_REQUEST, "bad_request"),
        _ => (StatusCode::SERVICE_UNAVAILABLE, "unavailable"),
    };
    (status, Json(json!({ "error": word }))).into_response()
}

impl From<sqlx::Error> for No {
    fn from(e: sqlx::Error) -> Self {
        // The account or the session was deleted while this request was on its way.
        if e.as_database_error().is_some_and(|d| d.is_foreign_key_violation()) {
            return Self::SignedOut;
        }
        // Text the database cannot take, although it is JSON.
        if e.as_database_error().and_then(|d| d.code()).is_some_and(|c| c.starts_with("22")) {
            return Self::Bad;
        }
        log(&format!("A request of a game failed: {}", reason(&e)));
        Self::Unavailable
    }
}

/// A game that is signed in, with a transaction that sees its account and nothing else.
pub struct Game {
    pub tx: Tx,
    pub who: Signed,
}

impl FromRequestParts<App> for Game {
    type Rejection = No;

    async fn from_request_parts(parts: &mut Parts, app: &App) -> Answer<Self> {
        let header = parts.headers.get(AUTHORIZATION).and_then(|v| v.to_str().ok()).unwrap_or_default();
        let token = header.split_once(' ').filter(|(kind, _)| kind.eq_ignore_ascii_case("bearer")).map(|(_, t)| t.trim());
        let token = token.filter(|t| is_token(t)).ok_or(No::SignedOut)?;
        let (tx, who) = app.db.with_token(token, &["godot", "web"]).await?.ok_or(No::SignedOut)?;
        app.limits.request(who.session).map_err(No::SlowDown)?;
        Ok(Self { tx, who })
    }
}

/// The body, at most as large as a save. It is read before the database is asked, so that a slow line holds no transaction open.
pub struct Body(Bytes);

impl Body {
    pub fn read<'a, T: Deserialize<'a>>(&'a self) -> Answer<T> {
        serde_json::from_slice(&self.0).map_err(|_| No::Bad)
    }
}

impl<S: Send + Sync> FromRequest<S> for Body {
    type Rejection = No;

    async fn from_request(request: Request, _: &S) -> Answer<Self> {
        let length = request.headers().get("content-length").and_then(|v| v.to_str().ok()?.parse::<u64>().ok());
        if length.is_some_and(|l| l > MOST_BODY as u64) {
            return Err(No::TooLarge);
        }
        match to_bytes(request.into_body(), MOST_BODY).await {
            Ok(bytes) => Ok(Self(bytes)),
            // Either too long or cut off; whoever was cut off does not read the answer.
            Err(_) => Err(No::TooLarge),
        }
    }
}

/// A game that is signed in, and what it sent.
pub struct Sent(pub Game, pub Body);

impl FromRequest<App> for Sent {
    type Rejection = No;

    async fn from_request(request: Request, app: &App) -> Answer<Self> {
        let (mut parts, body) = request.into_parts();
        if !parts.headers.contains_key(AUTHORIZATION) {
            return Err(No::SignedOut);
        }
        let head = Request::from_parts(parts.clone(), body);
        let body = Body::from_request(head, app).await?;
        Ok(Self(Game::from_request_parts(&mut parts, app).await?, body))
    }
}

#[derive(Deserialize)]
struct Exchange<'a> {
    client: &'a str,
    code: &'a str,
    verifier: &'a str,
    redirect_uri: &'a str,
}

/// The code from the browser for a session. The code is gone afterwards, whether everything else was right or not.
async fn exchange(State(app): State<App>, body: Body) -> Answer {
    let e: Exchange = body.read()?;
    if !is_token(e.code) || !(43..=128).contains(&e.verifier.len()) {
        return Err(No::Bad);
    }
    let key = hash(&["code", e.code]);
    let mut tx = app.db.with_key(&key).await?;
    let account: Option<Uuid> =
        sqlx::query_scalar("SELECT account_id FROM login_codes WHERE code = $1").bind(&key).fetch_optional(&mut *tx).await?;
    let account = account.ok_or(No::Bad)?;
    act_as(&mut tx, account).await?;
    // Waits for a change of the password that is going on: it takes the code away together with the session behind it. Not FOR SHARE: two
    // at once could then not both note in the account that it is in use.
    let email: Option<String> = sqlx::query_scalar("SELECT email FROM accounts WHERE id = $1 FOR NO KEY UPDATE")
        .bind(account)
        .fetch_optional(&mut *tx)
        .await?;
    let code: Option<(Uuid, String, String, String, bool)> = sqlx::query_as(
        "DELETE FROM login_codes WHERE code = $1 RETURNING session_id, client, redirect_uri, challenge, expires_at > now()",
    )
    .bind(&key)
    .fetch_optional(&mut *tx)
    .await?;
    let (Some(email), Some((browser, client, redirect_uri, wanted, in_time))) = (email, code) else {
        return Err(No::Bad);
    };
    let right = client == e.client && redirect_uri == e.redirect_uri && same(&wanted, &challenge(e.verifier));
    if !in_time || !right {
        tx.commit().await?;
        return Err(No::Bad);
    }
    let token = token();
    sqlx::query(
        "INSERT INTO sessions (id, account_id, token, client, parent, expires_at) VALUES ($1, $2, $3, $4, $5, now() + interval '90 days')",
    )
    .bind(Uuid::new_v4())
    .bind(account)
    .bind(hash(&["session", &token]))
    .bind(client)
    .bind(browser)
    .execute(&mut *tx)
    .await?;
    seen(&mut tx, account).await?;
    tx.commit().await?;
    Ok(Json(json!({ "token": token, "account": account, "email": masked(&email) })).into_response())
}

async fn me(Game { mut tx, who }: Game) -> Answer {
    let email: String =
        sqlx::query_scalar("SELECT email FROM accounts WHERE id = $1").bind(who.account).fetch_one(&mut *tx).await?;
    tx.commit().await?;
    Ok(Json(json!({ "account": who.account, "email": masked(&email), "now": now() })).into_response())
}

/// Also ends the session of the browser it was signed in with, otherwise the next one at this computer would only have to click
/// "Continue".
async fn sign_out(Game { mut tx, who }: Game) -> Answer {
    alone(&mut tx, who.account).await?;
    sqlx::query("DELETE FROM sessions WHERE id = $1 OR id = (SELECT parent FROM sessions WHERE id = $1)")
        .bind(who.session)
        .execute(&mut *tx)
        .await?;
    tx.commit().await?;
    Ok(StatusCode::NO_CONTENT.into_response())
}

async fn relay_pass(State(app): State<App>, Game { tx, .. }: Game) -> Answer {
    tx.commit().await?;
    let expires = now() / 1000 + 24 * 3600;
    let pass = pass(&app.settings.pass_secret, expires, rand::random());
    Ok(Json(json!({ "pass": pass, "expires": expires * 1000 })).into_response())
}

/// JSON that is already text goes out as it is.
fn raw(status: StatusCode, value: &impl Serialize) -> Answer {
    let text = serde_json::to_string(value).map_err(|_| No::Unavailable)?;
    Ok((status, [(CONTENT_TYPE, "application/json")], text).into_response())
}
