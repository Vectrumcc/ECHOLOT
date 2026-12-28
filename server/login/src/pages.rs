//! The pages a player sees in the browser: sign up, sign in, the six digits, forgotten password, and the way back to the game. Without
//! any script. Nothing here says whether an address has an account: same text, same time, same limits.

pub mod account;
mod goal;
pub mod texts;
mod tries;
mod visit;

use askama::Template;
use axum::Router;
use axum::extract::Path;
use axum::http::header::{CACHE_CONTROL, CONTENT_TYPE, RETRY_AFTER};
use axum::http::{HeaderValue, StatusCode};
use axum::response::{IntoResponse, Response};
use axum::routing::{get, post};
use uuid::Uuid;

use crate::db::{Tx, act_as, alone, reason, seen, show};
use crate::limits::Try;
use crate::mail::Mail;
use crate::secrets::{Busy, Weak, digits, hash, same, token, weak};
use crate::{App, log};
use goal::Goal;
use texts::{Lang, email, masked};
use tries::Who;
use visit::{Cookie, Posted, Visit, html};

pub fn routes() -> Router<App> {
    Router::new()
        .route("/", get(|v: Visit| async move { v.lead("/account") }))
        .route("/authorize", get(authorize))
        .route("/continue", post(go_on))
        .route("/sign-in", get(sign_in_page).post(sign_in))
        .route("/sign-up", get(sign_up_page).post(sign_up))
        .route("/forgot", get(forgot_page).post(forgot))
        .route("/code", get(code_page).post(code))
        .route("/code/again", post(again))
        .merge(account::routes())
        .route("/style.css", get(|| async { file("text/css; charset=utf-8", include_bytes!("../templates/style.css")) }))
        .route("/fonts/{name}", get(font))
}

type Shown = Result<Response, Broken>;

/// Not this time. The page for it comes from `error`.
pub enum Broken {
    /// The database or the computer cannot do it right now.
    Down,
    /// Too many requests; the seconds until it goes on.
    TooMany(u64),
}

impl From<sqlx::Error> for Broken {
    fn from(e: sqlx::Error) -> Self {
        log(&format!("A page failed: {}", reason(&e)));
        Self::Down
    }
}

impl From<Busy> for Broken {
    fn from(_: Busy) -> Self {
        log("Too many passwords at once.");
        Self::Down
    }
}

impl IntoResponse for Broken {
    fn into_response(self) -> Response {
        match self {
            Self::Down => StatusCode::SERVICE_UNAVAILABLE.into_response(),
            Self::TooMany(wait) => (StatusCode::TOO_MANY_REQUESTS, [(RETRY_AFTER, HeaderValue::from(wait))]).into_response(),
        }
    }
}

// ---------- Templates ----------

#[derive(Template)]
#[template(path = "sign_in.html")]
struct SignIn<'a> {
    v: &'a Visit,
    note: &'a str,
    email: &'a str,
}

#[derive(Template)]
#[template(path = "sign_up.html")]
struct SignUp<'a> {
    v: &'a Visit,
    note: &'a str,
    email: &'a str,
}

#[derive(Template)]
#[template(path = "forgot.html")]
struct Forgot<'a> {
    v: &'a Visit,
    note: &'a str,
    email: &'a str,
}

#[derive(Template)]
#[template(path = "code.html")]
struct Code<'a> {
    v: &'a Visit,
    note: &'a str,
    email: &'a str,
    /// The digits are for a new password, which is typed in along with them.
    password: bool,
    again: bool,
}

#[derive(Template)]
#[template(path = "continue.html")]
struct Continue<'a> {
    v: &'a Visit,
    email: String,
}

#[derive(Template)]
#[template(path = "go.html")]
struct Go<'a> {
    v: &'a Visit,
    to: String,
}

/// Also for errors, when nothing is known but the language.
#[derive(Template)]
#[template(path = "message.html")]
struct Message<'a> {
    v: Plain,
    title: &'a str,
    text: &'a str,
    link: Option<(String, &'a str)>,
}

struct Plain {
    lang: Lang,
}

impl Plain {
    fn t<'a>(&self, de: &'a str, en: &'a str) -> &'a str {
        self.lang.t(de, en)
    }

    fn other(&self) -> Option<String> {
        None
    }
}

impl Message<'_> {
    fn answer(&self, status: StatusCode) -> Response {
        html(status, self)
    }
}

/// The page for an error that so far is only a number.
pub fn error(status: StatusCode, l: Lang) -> Response {
    let (title, text) = match status {
        s if s.is_server_error() => (
            l.t("Gerade geht es nicht", "Not right now"),
            l.t(
                "Der Server antwortet nicht. Versuch es in einer Minute noch einmal.",
                "The server does not answer. Try again in a minute.",
            ),
        ),
        StatusCode::TOO_MANY_REQUESTS => (
            l.t("Einen Moment Geduld", "A moment of patience"),
            l.t("Das ging zu schnell. In einer Minute geht es weiter.", "That was too fast. It goes on in a minute."),
        ),
        StatusCode::PAYLOAD_TOO_LARGE => (
            l.t("Das ist zu viel", "That is too much"),
            l.t(
                "Eine Eingabe war zu lang. Geh zurück und kürze sie.",
                "Something you typed in was too long. Go back and shorten it.",
            ),
        ),
        _ => (l.t("Hier ist nichts", "Nothing here"), l.t("Diese Seite gibt es nicht.", "This page does not exist.")),
    };
    Message { v: Plain { lang: l }, title, text, link: None }.answer(status)
}

// ---------- Files ----------

fn file(kind: &'static str, bytes: &'static [u8]) -> Response {
    ([(CONTENT_TYPE, kind), (CACHE_CONTROL, "public, max-age=3600")], bytes).into_response()
}

/// The fonts of the game (SIL Open Font License 1.1, apps/web/public/assets/fonts).
async fn font(Path(name): Path<String>) -> Response {
    macro_rules! fonts {
        ($($name:literal),*) => {
            [$(($name, include_bytes!(concat!("../../../apps/web/public/assets/fonts/", $name)) as &[u8])),*]
        };
    }
    let fonts = fonts![
        "barlow-latin-400-normal.woff2",
        "barlow-latin-500-normal.woff2",
        "barlow-latin-ext-400-normal.woff2",
        "barlow-latin-ext-500-normal.woff2",
        "barlow-condensed-latin-400-normal.woff2"
    ];
    match fonts.iter().find(|f| f.0 == name) {
        Some((_, bytes)) => file("font/woff2", bytes),
        None => StatusCode::NOT_FOUND.into_response(),
    }
}

// ---------- Signing in ----------

/// Where the game sends the browser to.
async fn authorize(v: Visit) -> Shown {
    if v.goal.is_none() {
        return Ok(v.lead("/account"));
    }
    match v.signed_in().await? {
        Some((mut tx, who)) => {
            let email: String =
                sqlx::query_scalar("SELECT email FROM accounts WHERE id = $1").bind(who.account).fetch_one(&mut *tx).await?;
            tx.commit().await?;
            let mut page = v.show(StatusCode::OK, &Continue { v: &v, email: masked(&email) });
            v.keep_session(&mut page);
            Ok(page)
        }
        None => Ok(v.show(StatusCode::OK, &SignIn { v: &v, note: "", email: "" })),
    }
}

impl Visit {
    /// The browser forgets a cookie 90 days after it was set, so it is set again whenever it is used.
    fn keep_session(&self, page: &mut Response) {
        if let Some(token) = self.cookie(Cookie::Session) {
            self.set(page, Cookie::Session, token);
        }
    }

    fn weak(&self, password: &str, email_key: &str) -> Option<&'static str> {
        let l = self.lang;
        weak(password, email_key).map(|w| match w {
            Weak::Short => l.t("Das Passwort braucht mindestens 10 Zeichen.", "The password needs at least 10 characters."),
            Weak::Long => l.t("Das Passwort ist zu lang.", "The password is too long."),
            Weak::Common => l.t(
                "Dieses Passwort ist zu leicht zu erraten. Nimm ein anderes.",
                "This password is too easy to guess. Choose another one.",
            ),
        })
    }

    fn no_address(&self) -> &'static str {
        self.lang.t("Das ist keine E-Mail-Adresse.", "This is not an e-mail address.")
    }

    /// The digits have expired, were tried too often or never existed: the same page for all of it.
    fn spent(&self) -> Response {
        let mut page = self.message(
            StatusCode::GONE,
            self.t("Die Ziffern gelten nicht mehr", "The digits are no longer valid"),
            self.t(
                "Sie gelten 30 Minuten und für fünf Versuche. Fang noch einmal an, dann bekommst du neue.",
                "They are valid for 30 minutes and five tries. Start again and you will get new ones.",
            ),
            Some(("/sign-in", self.t("Noch einmal anfangen", "Start again"))),
        );
        self.set(&mut page, Cookie::Mail, "");
        page
    }
}

/// "Continue as j…@example.com"
async fn go_on(p: Posted) -> Shown {
    let v = &p.v;
    let (Some(goal), Some((mut tx, who))) = (&v.goal, v.signed_in().await?) else {
        return Ok(v.lead("/sign-in"));
    };
    let page = go(v, goal, &mut tx, who.account, who.session).await?;
    tx.commit().await?;
    Ok(page)
}

/// Back to the game with a code. A page of its own, because browsers refuse to lead a form on to another address.
async fn go(v: &Visit, goal: &Goal, tx: &mut Tx, account: Uuid, session: Uuid) -> sqlx::Result<Response> {
    // First the account, as everybody else: with it whoever is ending this session is let through before.
    sqlx::query("SELECT FROM accounts WHERE id = $1 FOR KEY SHARE").bind(account).execute(&mut **tx).await?;
    // It has just been ended somewhere else.
    let there = sqlx::query("SELECT FROM sessions WHERE id = $1 FOR KEY SHARE").bind(session).fetch_optional(&mut **tx).await?;
    if there.is_none() {
        return Ok(v.lead("/sign-in"));
    }
    // Clicking again and again must not fill the table until the next clearing away.
    sqlx::query("DELETE FROM login_codes WHERE account_id = $1 AND expires_at < now()").bind(account).execute(&mut **tx).await?;
    let code = token();
    sqlx::query(
        "INSERT INTO login_codes (code, account_id, session_id, client, redirect_uri, challenge, expires_at)
         VALUES ($1, $2, $3, $4, $5, $6, now() + interval '60 seconds')",
    )
    .bind(hash(&["code", &code]))
    .bind(account)
    .bind(session)
    .bind(goal.client)
    .bind(&goal.redirect_uri)
    .bind(&goal.challenge)
    .execute(&mut **tx)
    .await?;
    Ok(v.show(StatusCode::OK, &Go { v, to: goal.back("code", &code) }))
}

/// Whoever comes here has just proven that the account is theirs. A new session for this browser, and on to the game.
async fn arrive(v: &Visit, mut tx: Tx, account: Uuid) -> Shown {
    let (session, token) = (Uuid::new_v4(), token());
    sqlx::query(
        "INSERT INTO sessions (id, account_id, token, client, expires_at) VALUES ($1, $2, $3, 'browser', now() + interval '90 days')",
    )
    .bind(session)
    .bind(account)
    .bind(hash(&["session", &token]))
    .execute(&mut *tx)
    .await?;
    seen(&mut tx, account).await?;
    let mut page = match &v.goal {
        Some(goal) => go(v, goal, &mut tx, account, session).await?,
        None => v.lead("/account"),
    };
    tx.commit().await?;
    v.set(&mut page, Cookie::Session, &token);
    v.set(&mut page, Cookie::Mail, "");
    v.remember(&mut page, account);
    // The one before in this browser is replaced.
    if let Some((mut tx, before)) = v.session().await? {
        alone(&mut tx, before.account).await?;
        sqlx::query("DELETE FROM sessions WHERE id = $1").bind(before.session).execute(&mut *tx).await?;
        tx.commit().await?;
    }
    Ok(page)
}

async fn sign_in_page(v: Visit) -> Response {
    v.show(StatusCode::OK, &SignIn { v: &v, note: "", email: "" })
}

async fn sign_in(p: Posted) -> Shown {
    let v = &p.v;
    let again = |note| Ok(v.show(StatusCode::BAD_REQUEST, &SignIn { v, note, email: p.get("email") }));
    let Some((_, key)) = email(p.get("email")) else { return again(v.no_address()) };
    let mut tx = v.app.db.with_key(&key).await?;
    let found: Option<(Uuid, String)> =
        sqlx::query_as("SELECT id, password FROM accounts WHERE email_key = $1").bind(&key).fetch_optional(&mut *tx).await?;
    let who = v.who(&key, found.as_ref().map(|f| f.0));
    let right = match check_password(v, tx, who, found.as_ref().map(|f| f.1.as_str()), p.get("password")).await? {
        Ok(right) => right,
        Err(slow) => return Ok(slow),
    };
    let wrong = v.t("E-Mail oder Passwort stimmen nicht.", "E-mail or password is wrong.");
    let Some((account, hash)) = found.filter(|_| right) else { return again(wrong) };

    let mut tx = v.app.db.with_account(account).await?;
    // The password may have been changed while this one was checked. This waits for it and keeps the next change waiting.
    let still = sqlx::query("SELECT FROM accounts WHERE id = $1 AND password = $2 FOR NO KEY UPDATE").bind(account).bind(hash);
    if still.fetch_optional(&mut *tx).await?.is_none() {
        return again(wrong);
    }
    arrive(v, tx, account).await
}

/// Is the password right? Err = the page that asks for patience. Counted before it is checked, and for every address in the same way,
/// whether it has an account (`hash`) or not.
async fn check_password(
    v: &Visit,
    mut tx: Tx,
    who: Who<'_>,
    hash: Option<&str>,
    password: &str,
) -> Result<Result<bool, Response>, Broken> {
    let hint = v.t("Mit „Passwort vergessen“ kommst du sofort hinein.", "With “Forgotten password” you get in at once.");
    if let Err(wait) = v.take(Try::Password, who) {
        return Ok(Err(v.slow_down(wait, hint)));
    }
    let slow = v.count_password(&mut tx, who).await?;
    tx.commit().await?;
    if let Some(wait) = slow {
        return Ok(Err(v.slow_down(wait, hint)));
    }
    if !v.app.passwords.right(password, hash).await? {
        return Ok(Ok(false));
    }
    let mut tx = v.app.db.begin().await?;
    v.password_was_right(&mut tx, who).await?;
    tx.commit().await?;
    Ok(Ok(true))
}

// ---------- The six digits ----------

/// What the six digits are for.
struct Wish<'a> {
    purpose: &'static str,
    /// None = nobody has this address.
    account: Option<Uuid>,
    email: &'a str,
    password: Option<String>,
    /// None = no digits can be right, and only the mail says why.
    digits: Option<String>,
}

/// Remembers the digits and leads to the page where they are typed in. The caller sends the mail.
async fn ask_for_digits(v: &Visit, mut tx: Tx, wish: Wish<'_>) -> Shown {
    let secret = token();
    let key = hash(&["mail", &secret]);
    show(&mut tx, &key).await?;
    sqlx::query(
        "INSERT INTO mail_codes (secret, purpose, account_id, email, password, lang, code, expires_at)
         VALUES ($1, $2, $3, $4, $5, $6, $7, now() + interval '30 minutes')",
    )
    .bind(&key)
    .bind(wish.purpose)
    .bind(wish.account)
    .bind(wish.email)
    .bind(wish.password)
    .bind(v.lang.code())
    .bind(wish.digits.map(|d| hash(&["digits", &secret, &d])))
    .execute(&mut *tx)
    .await?;
    tx.commit().await?;
    let mut page = v.lead("/code");
    v.set(&mut page, Cookie::Mail, &secret);
    Ok(page)
}

async fn sign_up_page(v: Visit) -> Response {
    v.show(StatusCode::OK, &SignUp { v: &v, note: "", email: "" })
}

async fn sign_up(p: Posted) -> Shown {
    let v = &p.v;
    let again = |note| Ok(v.show(StatusCode::BAD_REQUEST, &SignUp { v, note, email: p.get("email") }));
    let Some((email, key)) = email(p.get("email")) else { return again(v.no_address()) };
    if let Some(note) = v.weak(p.get("password"), &key) {
        return again(note);
    }
    if let Err(wait) = v.take(Try::SignUp, Who::Stranger(&key)) {
        return Ok(v.slow_down(wait, ""));
    }
    let password = v.app.passwords.hash(p.get("password")).await?;

    let mut tx = v.app.db.with_key(&key).await?;
    let account: Option<Uuid> =
        sqlx::query_scalar("SELECT id FROM accounts WHERE email_key = $1").bind(&key).fetch_optional(&mut *tx).await?;
    if let Some(wait) = v.count_mail(&mut tx, v.who(&key, account)).await? {
        tx.commit().await?;
        return Ok(v.slow_down(wait, ""));
    }
    let number = digits();
    let digits = account.is_none().then(|| number.clone());
    let page =
        ask_for_digits(v, tx, Wish { purpose: "sign-up", account, email: &email, password: Some(password), digits }).await?;
    v.app.send(if account.is_some() { Mail::known(&email, v.lang) } else { Mail::sign_up(&email, v.lang, &number) });
    Ok(page)
}

async fn forgot_page(v: Visit) -> Response {
    v.show(StatusCode::OK, &Forgot { v: &v, note: "", email: "" })
}

async fn forgot(p: Posted) -> Shown {
    let v = &p.v;
    let Some((email, key)) = email(p.get("email")) else {
        return Ok(v.show(StatusCode::BAD_REQUEST, &Forgot { v, note: v.no_address(), email: p.get("email") }));
    };
    let mut tx = v.app.db.with_key(&key).await?;
    let account: Option<Uuid> =
        sqlx::query_scalar("SELECT id FROM accounts WHERE email_key = $1").bind(&key).fetch_optional(&mut *tx).await?;
    let who = v.who(&key, account);
    if let Err(wait) = v.take(Try::Mail, who) {
        return Ok(v.slow_down(wait, ""));
    }
    if let Some(wait) = v.count_mail(&mut tx, who).await? {
        tx.commit().await?;
        return Ok(v.slow_down(wait, ""));
    }
    let number = digits();
    let digits = account.is_some().then(|| number.clone());
    let page = ask_for_digits(v, tx, Wish { purpose: "password", account, email: &email, password: None, digits }).await?;
    // Somebody without an account gets no mail: they never asked us for anything.
    if account.is_some() {
        v.app.send(Mail::password(&email, v.lang, &number));
    }
    Ok(page)
}

async fn code_page(v: Visit) -> Shown {
    let Some(secret) = v.cookie(Cookie::Mail) else { return Ok(v.spent()) };
    let key = hash(&["mail", secret]);
    let mut tx = v.app.db.with_key(&key).await?;
    let open: Option<(String, String, bool)> =
        sqlx::query_as("SELECT purpose, email, sent < 3 FROM mail_codes WHERE secret = $1 AND tries < 5 AND expires_at > now()")
            .bind(&key)
            .fetch_optional(&mut *tx)
            .await?;
    tx.commit().await?;
    let Some((purpose, email, again)) = open else { return Ok(v.spent()) };
    Ok(v.show(StatusCode::OK, &Code { v: &v, note: "", email: &email, password: purpose == "password", again }))
}

#[derive(sqlx::FromRow)]
struct Open {
    purpose: String,
    account_id: Option<Uuid>,
    email: String,
    password: Option<String>,
    lang: String,
    code: Option<String>,
    tries: i32,
    sent: i32,
}

async fn code(p: Posted) -> Shown {
    let v = &p.v;
    let Some(secret) = v.cookie(Cookie::Mail) else { return Ok(v.spent()) };
    let secret_key = hash(&["mail", secret]);
    let mut tx = v.app.db.with_key(&secret_key).await?;
    let open: Option<(String, Option<Uuid>, i32)> =
        sqlx::query_as("SELECT email, account_id, sent FROM mail_codes WHERE secret = $1")
            .bind(&secret_key)
            .fetch_optional(&mut *tx)
            .await?;
    tx.commit().await?;
    if let Err(wait) = v.take(Try::Digits, v.who("", open.as_ref().and_then(|o| o.1))) {
        return Ok(v.slow_down(wait, ""));
    }
    let Some((email, _, sent)) = open else { return Ok(v.spent()) };

    // The new password comes first: a try is not lost because it was too short, and hashing takes the same time in every case.
    let wanted = p.get("password");
    let new = if wanted.is_empty() {
        None
    } else if let Some(note) = v.weak(wanted, &email.to_lowercase()) {
        return Ok(v.show(StatusCode::BAD_REQUEST, &Code { v, note, email: &email, password: true, again: sent < 3 }));
    } else {
        Some(v.app.passwords.hash(wanted).await?)
    };

    // Counted before it is compared, in one step: several tries at the same moment wait for each other.
    let mut tx = v.app.db.with_key(&secret_key).await?;
    let open: Option<Open> = sqlx::query_as(
        "UPDATE mail_codes SET tries = tries + 1 WHERE secret = $1 AND tries < 5 AND expires_at > now()
         RETURNING purpose, account_id, email, password, lang, code, tries, sent",
    )
    .bind(&secret_key)
    .fetch_optional(&mut *tx)
    .await?;
    tx.commit().await?;
    let Some(open) = open else { return Ok(v.spent()) };
    let typed: String = p.get("code").chars().filter(|c| !c.is_whitespace()).collect();
    let right = same(&hash(&["digits", secret, &typed]), open.code.as_deref().unwrap_or("none can be right"));
    if !right || (open.purpose == "password" && new.is_none()) {
        if open.tries >= 5 {
            return Ok(v.spent());
        }
        let note = v.t("Die Ziffern stimmen nicht.", "The digits are wrong.");
        let page = Code { v, note, email: &open.email, password: open.purpose == "password", again: open.sent < 3 };
        return Ok(v.show(StatusCode::BAD_REQUEST, &page));
    }
    let email_key = open.email.to_lowercase();
    match (open.purpose.as_str(), open.account_id, open.password, new) {
        ("sign-up", None, Some(password), _) => {
            finish_sign_up(v, &secret_key, &open.email, &email_key, &password, &open.lang).await
        }
        ("password", Some(account), _, Some(password)) => finish_password(v, &secret_key, account, &email_key, &password).await,
        ("email", Some(account), ..) => account::finish_email(v, &secret_key, account, &open.email, &email_key).await,
        _ => Ok(v.spent()),
    }
}

/// Uses the right digits up, in the transaction that does what they were for. False = somebody was faster.
async fn spend(tx: &mut Tx, secret_key: &str) -> sqlx::Result<bool> {
    show(tx, secret_key).await?;
    let gone = sqlx::query("DELETE FROM mail_codes WHERE secret = $1").bind(secret_key).execute(&mut **tx).await?;
    Ok(gone.rows_affected() == 1)
}

async fn finish_sign_up(v: &Visit, secret_key: &str, email: &str, key: &str, password: &str, lang: &str) -> Shown {
    let mut tx = v.app.db.begin().await?;
    if !spend(&mut tx, secret_key).await? {
        return Ok(v.spent());
    }
    let account = Uuid::new_v4();
    act_as(&mut tx, account).await?;
    let made = sqlx::query(
        "INSERT INTO accounts (id, email, email_key, password, lang) VALUES ($1, $2, $3, $4, $5) ON CONFLICT DO NOTHING",
    )
    .bind(account)
    .bind(email)
    .bind(key)
    .bind(password)
    .bind(lang)
    .execute(&mut *tx)
    .await?;
    if made.rows_affected() == 1 {
        return arrive(v, tx, account).await;
    }
    // Signed up twice and entered both. The mailbox is theirs, so they may know.
    tx.commit().await?;
    let mut page = v.message(
        StatusCode::CONFLICT,
        v.t("Dieses Konto gibt es schon", "This account exists already"),
        v.t("Melde dich mit deinem Passwort an.", "Sign in with your password."),
        Some(("/sign-in", v.t("Anmelden", "Sign in"))),
    );
    v.set(&mut page, Cookie::Mail, "");
    Ok(page)
}

async fn finish_password(v: &Visit, secret_key: &str, account: Uuid, key: &str, password: &str) -> Shown {
    // As good as knowing the password: whoever tried too often before can sign in again at once.
    let mut tx = v.app.db.begin().await?;
    v.password_was_right(&mut tx, v.who(key, Some(account))).await?;
    tx.commit().await?;

    let mut tx = v.app.db.with_account(account).await?;
    alone(&mut tx, account).await?;
    if !spend(&mut tx, secret_key).await? {
        return Ok(v.spent());
    }
    // Only while the address still belongs to the account: digits sent to an address before are worth nothing any more.
    let changed = sqlx::query("UPDATE accounts SET password = $1 WHERE id = $2 AND email_key = $3")
        .bind(password)
        .bind(account)
        .bind(key)
        .execute(&mut *tx)
        .await?;
    if changed.rows_affected() == 0 {
        return Ok(v.spent());
    }
    sqlx::query("DELETE FROM sessions WHERE account_id = $1").bind(account).execute(&mut *tx).await?;
    arrive(v, tx, account).await
}

/// Another mail, with new digits. The tries before still count.
async fn again(p: Posted) -> Shown {
    let v = &p.v;
    let Some(secret) = v.cookie(Cookie::Mail) else { return Ok(v.spent()) };
    let key = hash(&["mail", secret]);
    let number = digits();
    let mut tx = v.app.db.with_key(&key).await?;
    let open: Option<Open> = sqlx::query_as(
        "UPDATE mail_codes SET sent = sent + 1, code = CASE WHEN code IS NULL THEN NULL ELSE $2 END, expires_at = now() + interval '30 minutes'
         WHERE secret = $1 AND sent < 3 AND tries < 5 AND expires_at > now()
         RETURNING purpose, account_id, email, password, lang, code, tries, sent",
    )
    .bind(&key)
    .bind(hash(&["digits", secret, &number]))
    .fetch_optional(&mut *tx)
    .await?;
    let email_key = open.as_ref().map(|o| o.email.to_lowercase()).unwrap_or_default();
    // For a new address `account_id` is who wants it, not whose it is.
    let owner = open.as_ref().filter(|o| o.purpose == "email").and_then(|o| o.account_id);
    let who = v.who(&email_key, open.as_ref().filter(|_| owner.is_none()).and_then(|o| o.account_id));
    if let Err(wait) = v.take(Try::Mail, who) {
        return Ok(v.slow_down(wait, ""));
    }
    let Some(open) = open else { return Ok(v.spent()) };
    let mut slow = v.count_mail(&mut tx, who).await?;
    if let (None, Some(owner)) = (slow, owner) {
        slow = v.count_mail(&mut tx, Who::Owner(owner)).await?;
    }
    if let Some(wait) = slow {
        // Nothing was sent, so the old digits stay valid.
        tx.rollback().await?;
        return Ok(v.slow_down(wait, ""));
    }
    tx.commit().await?;
    let known = open.code.is_some();
    match open.purpose.as_str() {
        "sign-up" if known => v.app.send(Mail::sign_up(&open.email, v.lang, &number)),
        "sign-up" => v.app.send(Mail::known(&open.email, v.lang)),
        "password" if known => v.app.send(Mail::password(&open.email, v.lang, &number)),
        "email" if known => v.app.send(Mail::new_address(&open.email, v.lang, &number)),
        "email" => v.app.send(Mail::known(&open.email, v.lang)),
        _ => {}
    }
    let mut page = v.lead("/code");
    v.set(&mut page, Cookie::Mail, secret);
    Ok(page)
}
