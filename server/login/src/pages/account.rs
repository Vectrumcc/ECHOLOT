//! The account page: earlier saves, address, password, sessions, one's own data, and the way out.

use askama::Template;
use axum::Router;
use axum::http::StatusCode;
use axum::http::header::{CONTENT_DISPOSITION, CONTENT_TYPE};
use axum::response::{IntoResponse, Response};
use axum::routing::{get, post};
use serde::Serialize;
use serde_json::Value;
use serde_json::value::RawValue;
use uuid::Uuid;

use super::texts::{Lang, ago, email};
use super::visit::{Cookie, Posted, Visit};
use super::{Shown, Wish, ask_for_digits, check_password};
use crate::App;
use crate::api::saves::bring_back;
use crate::db::{Count, Signed, Tx, count_mail, forget};
use crate::limits::Try;
use crate::mail::Mail;
use crate::secrets::digits;

pub fn routes() -> Router<App> {
    Router::new()
        .route("/account", get(page))
        .route("/account/restore", post(restore))
        .route("/account/email", get(email_page).post(change_email))
        .route("/account/password", get(password_page).post(change_password))
        .route("/account/delete", get(delete_page).post(delete))
        .route("/account/data", get(data))
        .route("/account/sign-out", post(sign_out))
        .route("/account/sign-out-everywhere", post(sign_out_everywhere))
}

#[derive(Template)]
#[template(path = "account.html")]
struct Account<'a> {
    v: &'a Visit,
    email: String,
    done: &'a str,
    saves: Vec<Earlier>,
}

struct Earlier {
    id: Uuid,
    title: String,
    about: String,
}

#[derive(Clone, Copy, PartialEq)]
enum Change {
    Email,
    Password,
    Delete,
}

/// The three forms that ask for the password.
#[derive(Template)]
#[template(path = "change.html")]
struct Form<'a> {
    v: &'a Visit,
    what: Change,
    note: &'a str,
    /// The present address, and what was typed in as the new one.
    me: &'a str,
    email: &'a str,
}

impl Form<'_> {
    fn path(&self) -> &'static str {
        match self.what {
            Change::Email => "/account/email",
            Change::Password => "/account/password",
            Change::Delete => "/account/delete",
        }
    }
}

async fn page(v: Visit) -> Shown {
    let Some((mut tx, who)) = v.signed_in().await? else { return Ok(v.lead("/sign-in")) };
    let email = address(&mut tx, &who).await?;
    let rows: Vec<(Uuid, String, String, String, i64)> = sqlx::query_as(
        "SELECT h.id, h.slot, h.why, h.data::text, (extract(epoch FROM now() - h.played_at) * 1000)::bigint FROM save_history AS h
         WHERE NOT EXISTS (SELECT FROM saves AS s WHERE s.slot = h.slot AND s.version = h.version)
         ORDER BY h.played_at DESC LIMIT 50",
    )
    .fetch_all(&mut *tx)
    .await?;
    tx.commit().await?;
    let done = match v.query.get("done").map(String::as_str) {
        Some("restore") => v.t(
            "Der Spielstand ist wieder da. Läuft das Spiel gerade, wähle dort „Hier weiterspielen“.",
            "The save is back. If the game is running, choose “Continue here” there.",
        ),
        Some("email") => v.t("Deine neue Adresse gilt.", "Your new address is valid."),
        Some("password") => v.t(
            "Dein neues Passwort gilt. Überall sonst bist du abgemeldet.",
            "Your new password is valid. Everywhere else you are signed out.",
        ),
        _ => "",
    };
    let saves = rows.into_iter().map(|(id, slot, why, data, age)| earlier(v.lang, id, &slot, &why, &data, age)).collect();
    let mut page = v.show(StatusCode::OK, &Account { v: &v, email, done, saves });
    v.keep_session(&mut page);
    Ok(page)
}

/// What a player recognises an earlier save by. The save is the player's own, so every field may be missing or anything else.
fn earlier(l: Lang, id: Uuid, slot: &str, why: &str, data: &str, age: i64) -> Earlier {
    let data: Value = serde_json::from_str(data).unwrap_or_default();
    let save = if slot == "crew" { &data["save"] } else { &data };
    let title: String = save["title"].as_str().unwrap_or_default().chars().take(80).collect();
    let title = if !title.is_empty() {
        title
    } else if save["done"] == true {
        l.t("Freie Erkundung", "Free exploration").into()
    } else {
        l.t("Ohne Namen", "Without a name").into()
    };
    let mut about = vec![ago(l, age)];
    if let Some(seconds) = save["playTime"].as_f64().filter(|s| (60.0..1e8).contains(s)) {
        let minutes = (seconds / 60.0) as u64;
        let (hours, minutes) = (minutes / 60, minutes % 60);
        let time = if hours == 0 { format!("{minutes} min") } else { format!("{hours} h {minutes} min") };
        about.push(if l == Lang::De { format!("{time} gespielt") } else { format!("{time} played") });
    }
    if slot == "crew" {
        about.push(l.t("mit einer Mannschaft", "with a crew").into());
    }
    match why {
        "new" => about.push(l.t("vor einer neuen Reise", "before a new journey").into()),
        "aside" => about.push(l.t("beiseitegelegt", "set aside").into()),
        _ => {}
    }
    Earlier { id, title, about: about.join(" · ") }
}

async fn address(tx: &mut Tx, who: &Signed) -> sqlx::Result<String> {
    sqlx::query_scalar("SELECT email FROM accounts WHERE id = $1").bind(who.account).fetch_one(&mut **tx).await
}

async fn restore(p: Posted) -> Shown {
    let v = &p.v;
    let Some((mut tx, _)) = v.signed_in().await? else { return Ok(v.lead("/sign-in")) };
    let found = match p.get("id").parse() {
        Ok(id) => bring_back(&mut tx, id).await?,
        Err(_) => false,
    };
    if !found {
        return Ok(v.message(
            StatusCode::NOT_FOUND,
            v.t("Diesen Spielstand gibt es nicht mehr", "This save no longer exists"),
            v.t("Vielleicht ist er inzwischen abgelaufen.", "It may have expired meanwhile."),
            Some(("/account", v.t("Zum Konto", "To the account"))),
        ));
    }
    tx.commit().await?;
    Ok(done(v, "restore"))
}

/// Back to the account page, which then says what has happened.
fn done(v: &Visit, what: &str) -> Response {
    let mut page = v.lead("/account");
    let to = format!("{}&done={what}", v.to("/account"));
    page.headers_mut().insert(axum::http::header::LOCATION, to.parse().expect("an address"));
    page
}

async fn form_page(v: Visit, what: Change) -> Shown {
    let Some((mut tx, who)) = v.signed_in().await? else { return Ok(v.lead("/sign-in")) };
    let me = address(&mut tx, &who).await?;
    tx.commit().await?;
    Ok(v.show(StatusCode::OK, &Form { v: &v, what, note: "", me: &me, email: "" }))
}

async fn email_page(v: Visit) -> Shown {
    form_page(v, Change::Email).await
}

async fn password_page(v: Visit) -> Shown {
    form_page(v, Change::Password).await
}

async fn delete_page(v: Visit) -> Shown {
    form_page(v, Change::Delete).await
}

/// Who is signed in, once they have typed in their password again.
struct Proven {
    who: Signed,
    email: String,
    hash: String,
}

/// Err = the answer: signed out, wrong password or too many tries.
async fn prove(p: &Posted, what: Change) -> Result<Result<Proven, Response>, super::Broken> {
    let v = &p.v;
    let Some((mut tx, who)) = v.signed_in().await? else { return Ok(Err(v.lead("/sign-in"))) };
    let email = address(&mut tx, &who).await?;
    tx.commit().await?;
    let found = match check_password(v, &email.to_lowercase(), p.get("password")).await? {
        Ok(found) => found.filter(|(account, _)| *account == who.account),
        Err(slow) => return Ok(Err(slow)),
    };
    Ok(match found {
        Some((_, hash)) => Ok(Proven { who, email, hash }),
        None => Err(refuse(p, what, &email, v.t("Das Passwort stimmt nicht.", "The password is wrong."))),
    })
}

fn refuse(p: &Posted, what: Change, me: &str, note: &str) -> Response {
    p.v.show(StatusCode::BAD_REQUEST, &Form { v: &p.v, what, note, me, email: p.get("email") })
}

async fn change_password(p: Posted) -> Shown {
    let v = &p.v;
    let what = Change::Password;
    let me = match prove(&p, what).await? {
        Ok(me) => me,
        Err(answer) => return Ok(answer),
    };
    if let Some(note) = v.weak(p.get("new"), &me.email.to_lowercase()) {
        return Ok(refuse(&p, what, &me.email, note));
    }
    let new = v.app.passwords.hash(p.get("new")).await?;
    let mut tx = v.app.db.with_account(me.who.account).await?;
    let changed = sqlx::query("UPDATE accounts SET password = $1 WHERE id = $2 AND password = $3")
        .bind(new)
        .bind(me.who.account)
        .bind(me.hash)
        .execute(&mut *tx)
        .await?;
    if changed.rows_affected() == 0 {
        // Changed somewhere else in the same moment.
        return Ok(v.lead("/sign-in"));
    }
    sqlx::query("DELETE FROM sessions WHERE id <> $1").bind(me.who.session).execute(&mut *tx).await?;
    tx.commit().await?;
    Ok(done(v, "password"))
}

async fn change_email(p: Posted) -> Shown {
    let v = &p.v;
    let what = Change::Email;
    let me = match prove(&p, what).await? {
        Ok(me) => me,
        Err(answer) => return Ok(answer),
    };
    let Some((new, key)) = email(p.get("email")) else { return Ok(refuse(&p, what, &me.email, v.no_address())) };
    if let Err(wait) = v.app.limits.take(Try::Mail, v.from) {
        return Ok(v.slow_down(wait, ""));
    }
    // Two limits: for the one who gets the mail, and for the account that asks for it.
    let mut tx = v.app.db.with_key(&key).await?;
    let taken: Option<Uuid> =
        sqlx::query_scalar("SELECT id FROM accounts WHERE email_key = $1").bind(&key).fetch_optional(&mut *tx).await?;
    let mut slow = count_mail(&mut tx, &key).await?;
    if slow.is_none() {
        slow = count_mail(&mut tx, &me.who.account.to_string()).await?;
    }
    if let Some(wait) = slow {
        tx.commit().await?;
        return Ok(v.slow_down(wait, ""));
    }
    let number = digits();
    let digits = taken.is_none().then(|| number.clone());
    let wish = Wish { purpose: "email", account: Some(me.who.account), email: &new, password: None, digits };
    let page = ask_for_digits(v, tx, wish).await?;
    v.app.send(if taken.is_some() { Mail::known(&new, v.lang) } else { Mail::new_address(&new, v.lang, &number) });
    Ok(page)
}

/// The digits for a new address were right. They only count in the browser that is signed in to this account.
pub async fn finish_email(v: &Visit, digits: Tx, account: Uuid, email: &str, key: &str) -> Shown {
    let Some((mut tx, _)) = v.signed_in().await?.filter(|(_, who)| who.account == account) else { return Ok(v.spent()) };
    let (before, lang): (String, String) =
        sqlx::query_as("SELECT email, lang FROM accounts WHERE id = $1 FOR UPDATE").bind(account).fetch_one(&mut *tx).await?;
    let changed = sqlx::query("UPDATE accounts SET email = $1, email_key = $2 WHERE id = $3").bind(email).bind(key).bind(account);
    if let Err(e) = changed.execute(&mut *tx).await {
        // Meanwhile somebody has signed up with it.
        let taken = e.as_database_error().is_some_and(|d| d.is_unique_violation());
        return if taken { Ok(v.spent()) } else { Err(e.into()) };
    }
    digits.commit().await?;
    tx.commit().await?;
    v.app.send(Mail::moved(&before, Lang::from(lang.as_str())));
    let mut page = done(v, "email");
    v.set(&mut page, Cookie::Mail, "");
    Ok(page)
}

async fn delete(p: Posted) -> Shown {
    let v = &p.v;
    let me = match prove(&p, Change::Delete).await? {
        Ok(me) => me,
        Err(answer) => return Ok(answer),
    };
    let mut tx = v.app.db.with_account(me.who.account).await?;
    // Everything else hangs on this row and goes with it.
    sqlx::query("DELETE FROM accounts WHERE id = $1").bind(me.who.account).execute(&mut *tx).await?;
    for what in [Count::Password, Count::Digits] {
        forget(&mut tx, what, &me.email.to_lowercase()).await?;
    }
    tx.commit().await?;
    let mut page = v.message(
        StatusCode::OK,
        v.t("Dein Konto ist gelöscht", "Your account is deleted"),
        v.t("Mit allen Spielständen. Gute Reise.", "With all saves. Safe travels."),
        Some(("/sign-up", v.t("Neues Konto anlegen", "Create a new account"))),
    );
    v.set(&mut page, Cookie::Session, "");
    Ok(page)
}

fn signed_out(v: &Visit) -> Response {
    let mut page = v.message(
        StatusCode::OK,
        v.t("Du bist abgemeldet", "You are signed out"),
        "",
        Some(("/sign-in", v.t("Wieder anmelden", "Sign in again"))),
    );
    v.set(&mut page, Cookie::Session, "");
    page
}

async fn sign_out(p: Posted) -> Shown {
    if let Some((mut tx, who)) = p.v.signed_in().await? {
        sqlx::query("DELETE FROM sessions WHERE id = $1").bind(who.session).execute(&mut *tx).await?;
        tx.commit().await?;
    }
    Ok(signed_out(&p.v))
}

async fn sign_out_everywhere(p: Posted) -> Shown {
    if let Some((mut tx, who)) = p.v.signed_in().await? {
        // Whoever is signing in right now is let through first and then ended as well.
        sqlx::query("SELECT FROM accounts WHERE id = $1 FOR UPDATE").bind(who.account).execute(&mut *tx).await?;
        sqlx::query("DELETE FROM sessions WHERE account_id = $1").bind(who.account).execute(&mut *tx).await?;
        tx.commit().await?;
    }
    Ok(signed_out(&p.v))
}

// ---------- One's own data ----------

#[derive(Serialize)]
struct Everything {
    email: String,
    language: String,
    created: String,
    last_used: String,
    signed_in: Vec<Session>,
    saves: Vec<Saved>,
    earlier_saves: Vec<Saved>,
}

#[derive(Serialize, sqlx::FromRow)]
struct Session {
    client: String,
    since: String,
    last_used: String,
}

#[derive(Serialize)]
struct Saved {
    slot: String,
    played_at: String,
    written_by: String,
    #[serde(skip_serializing_if = "Option::is_none")]
    why: Option<String>,
    data: Option<Box<RawValue>>,
}

type SavedRow = (String, String, String, Option<String>, Option<String>);

impl From<SavedRow> for Saved {
    fn from((slot, played_at, written_by, why, data): SavedRow) -> Self {
        Self { slot, played_at, written_by, why, data: data.and_then(|d| RawValue::from_string(d).ok()) }
    }
}

async fn data(v: Visit) -> Shown {
    let Some((mut tx, who)) = v.signed_in().await? else { return Ok(v.lead("/sign-in")) };
    sqlx::query("SELECT set_config('TimeZone', 'UTC', true), set_config('DateStyle', 'ISO', true)").execute(&mut *tx).await?;
    let (email, language, created, last_used): (String, String, String, String) =
        sqlx::query_as("SELECT email, lang, created_at::text, seen_at::text FROM accounts WHERE id = $1")
            .bind(who.account)
            .fetch_one(&mut *tx)
            .await?;
    let signed_in =
        sqlx::query_as("SELECT client, created_at::text AS since, used_at::text AS last_used FROM sessions ORDER BY created_at")
            .fetch_all(&mut *tx)
            .await?;
    let saves: Vec<SavedRow> =
        sqlx::query_as("SELECT slot, played_at::text, written_by, NULL::text, data::text FROM saves ORDER BY slot")
            .fetch_all(&mut *tx)
            .await?;
    let earlier: Vec<SavedRow> =
        sqlx::query_as("SELECT slot, played_at::text, written_by, why, data::text FROM save_history ORDER BY played_at")
            .fetch_all(&mut *tx)
            .await?;
    tx.commit().await?;
    let all = Everything {
        email,
        language,
        created,
        last_used,
        signed_in,
        saves: saves.into_iter().map(Saved::from).collect(),
        earlier_saves: earlier.into_iter().map(Saved::from).collect(),
    };
    let text = serde_json::to_string_pretty(&all).map_err(|_| super::Broken)?;
    let headers = [(CONTENT_TYPE, "application/json"), (CONTENT_DISPOSITION, "attachment; filename=\"echolot.json\"")];
    Ok((headers, text).into_response())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn names_of_earlier_saves() {
        let name = |slot: &str, data: &str| {
            let e = earlier(Lang::De, Uuid::nil(), slot, "aside", data, 3 * 3_600_000);
            (e.title, e.about)
        };
        assert_eq!(
            name("journey", r#"{"title":"Unter dem Eis","playTime":15600}"#),
            ("Unter dem Eis".into(), "vor 3 Stunden · 4 h 20 min gespielt · beiseitegelegt".into())
        );
        assert_eq!(name("crew", r#"{"save":{"title":"","done":true}}"#).0, "Freie Erkundung");
        for odd in ["{}", "[]", "1", r#"{"title":7,"playTime":"x","save":[]}"#, r#"{"playTime":-1}"#, "broken"] {
            assert_eq!(name("journey", odd).0, "Ohne Namen", "{odd}");
            assert_eq!(name("crew", odd).0, "Ohne Namen", "{odd}");
        }
    }
}
