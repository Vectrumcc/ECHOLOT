//! The database: start, tables, and transactions that say who is asking. Row level security does the rest (migrations/001_tables.sql).

use std::time::Duration;

use sqlx::postgres::{PgConnectOptions, PgConnection, PgPoolOptions};
use sqlx::{Connection, PgPool, Postgres, Transaction};
use uuid::Uuid;

use crate::log;
use crate::secrets::hash;

pub type Tx = Transaction<'static, Postgres>;

const MIGRATIONS: &[(&str, &str)] = &[("001_tables", include_str!("../migrations/001_tables.sql"))];

#[derive(Clone)]
pub struct Db {
    pool: PgPool,
}

/// Whose token it was. The transaction it comes with already sees the rows of this account and no others.
pub struct Signed {
    pub session: Uuid,
    pub account: Uuid,
    pub client: String,
}

impl Db {
    /// Creates the tables if they are missing and refuses to work if the rules of the database do not hold for the service.
    pub async fn start(app: &PgConnectOptions, owner: &PgConnectOptions) -> Result<Self, String> {
        migrate(owner).await?;
        let options = app.clone().options([
            ("search_path", "echolot"),
            ("statement_timeout", "10s"),
            ("lock_timeout", "5s"),
            ("idle_in_transaction_session_timeout", "15s"),
        ]);
        let pool = PgPoolOptions::new()
            .max_connections(10)
            .acquire_timeout(Duration::from_secs(5))
            .connect_with(options)
            .await
            .map_err(|e| format!("DATABASE_URL: {}", reason(&e)))?;
        check(&pool).await?;
        Ok(Self { pool })
    }

    /// Without an account and without a key: nothing can be seen yet.
    pub async fn begin(&self) -> sqlx::Result<Tx> {
        self.pool.begin().await
    }

    /// For somebody who is not signed in and shows a key: only the row of this key can be seen.
    pub async fn with_key(&self, key: &str) -> sqlx::Result<Tx> {
        let mut tx = self.pool.begin().await?;
        show(&mut tx, key).await?;
        Ok(tx)
    }

    /// For an account that has just been proven.
    pub async fn with_account(&self, account: Uuid) -> sqlx::Result<Tx> {
        let mut tx = self.pool.begin().await?;
        act_as(&mut tx, account).await?;
        Ok(tx)
    }

    /// For the owner of a session token. The account always comes from here, never from what a request says.
    pub async fn with_token(&self, token: &str, clients: &[&str]) -> sqlx::Result<Option<(Tx, Signed)>> {
        let mut tx = self.begin().await?;
        let Some((who, stale)) = signed(&mut tx, token, clients).await? else { return Ok(None) };
        if !stale {
            return Ok(Some((tx, who)));
        }
        // Not at every request: games ask every few seconds. In a transaction of its own, so that the request itself begins without locks.
        seen(&mut tx, who.account).await?;
        sqlx::query("UPDATE sessions SET used_at = now(), expires_at = now() + interval '90 days' WHERE id = $1")
            .bind(who.session)
            .execute(&mut *tx)
            .await?;
        tx.commit().await?;
        let mut tx = self.begin().await?;
        Ok(signed(&mut tx, token, clients).await?.map(|(who, _)| (tx, who)))
    }

    pub async fn alive(&self) -> bool {
        let ask = sqlx::query("SELECT 1").execute(&self.pool);
        matches!(tokio::time::timeout(Duration::from_secs(3), ask).await, Ok(Ok(_)))
    }
}

/// Whose token is this? From then on the transaction sees this account. True = not used for an hour.
async fn signed(tx: &mut Tx, token: &str, clients: &[&str]) -> sqlx::Result<Option<(Signed, bool)>> {
    let key = hash(&["session", token]);
    show(tx, &key).await?;
    let found: Option<(Uuid, Uuid, String, bool)> = sqlx::query_as(
        "SELECT id, account_id, client, used_at < now() - interval '1 hour' FROM sessions
         WHERE token = $1 AND expires_at > now()",
    )
    .bind(&key)
    .fetch_optional(&mut **tx)
    .await?;
    let Some((session, account, client, stale)) = found.filter(|f| clients.contains(&f.2.as_str())) else {
        return Ok(None);
    };
    act_as(tx, account).await?;
    Ok(Some((Signed { session, account, client }, stale)))
}

/// Before anything that ends sessions or deletes an account. Everybody locks in the same order, so that no two wait for each other: the
/// row in `plays`, then the account, then the rest. Games that write only need the first, whoever signs in only the second.
pub async fn alone(tx: &mut Tx, account: Uuid) -> sqlx::Result<()> {
    sqlx::query("SELECT FROM plays WHERE account_id = $1 FOR UPDATE").bind(account).execute(&mut **tx).await?;
    sqlx::query("SELECT FROM accounts WHERE id = $1 FOR UPDATE").bind(account).execute(&mut **tx).await?;
    Ok(())
}

/// From now on this transaction sees the row that belongs to this key, instead of the one before.
pub async fn show(tx: &mut Tx, key: &str) -> sqlx::Result<()> {
    sqlx::query("SELECT set_config('echolot.key', $1, true)").bind(key).execute(&mut **tx).await?;
    Ok(())
}

/// From now on this transaction sees the rows of this account, and no longer the row of a key.
pub async fn act_as(tx: &mut Tx, account: Uuid) -> sqlx::Result<()> {
    sqlx::query("SELECT set_config('echolot.account', $1, true), set_config('echolot.key', '', true)")
        .bind(account.to_string())
        .execute(&mut **tx)
        .await?;
    Ok(())
}

/// The account is in use: the two years begin again.
pub async fn seen(tx: &mut Tx, account: Uuid) -> sqlx::Result<()> {
    sqlx::query("UPDATE accounts SET seen_at = now(), reminded_at = NULL WHERE id = $1 AND seen_at < now() - interval '1 day'")
        .bind(account)
        .execute(&mut **tx)
        .await?;
    Ok(())
}

/// Counts something that may only happen so often in so many seconds.
pub struct Counter {
    pub key: String,
    pub most: i32,
    pub seconds: f64,
}

/// Counts one more: many at the same moment wait for each other here. `Some` = too many, with the seconds until it goes on. Changes the
/// key of the transaction.
pub async fn count(tx: &mut Tx, counter: &Counter) -> sqlx::Result<Option<u64>> {
    show(tx, &counter.key).await?;
    let (count, wait): (i32, f64) = sqlx::query_as(
        "INSERT INTO limits AS l (key, count, expires_at) VALUES ($1, 1, now() + make_interval(secs => $2))
         ON CONFLICT (key) DO UPDATE SET
           count = CASE WHEN l.expires_at < now() THEN 1 ELSE least(l.count, 1000000) + 1 END,
           expires_at = CASE WHEN l.expires_at < now() THEN excluded.expires_at ELSE l.expires_at END
         RETURNING count, extract(epoch FROM expires_at - now())::float8",
    )
    .bind(&counter.key)
    .bind(counter.seconds)
    .fetch_one(&mut **tx)
    .await?;
    Ok((count > counter.most).then(|| wait.max(1.0).ceil() as u64))
}

/// One less.
pub async fn take_back(tx: &mut Tx, counter: &Counter) -> sqlx::Result<()> {
    show(tx, &counter.key).await?;
    sqlx::query("UPDATE limits SET count = greatest(count - 1, 0) WHERE key = $1").bind(&counter.key).execute(&mut **tx).await?;
    Ok(())
}

/// From the beginning.
pub async fn forget(tx: &mut Tx, counter: &Counter) -> sqlx::Result<()> {
    show(tx, &counter.key).await?;
    sqlx::query("DELETE FROM limits WHERE key = $1").bind(&counter.key).execute(&mut **tx).await?;
    Ok(())
}

/// Error in the words of the log: messages of the database can contain what a player has typed in.
pub fn reason(e: &sqlx::Error) -> String {
    match e {
        sqlx::Error::Database(d) => match d.code().as_deref() {
            Some("28P01" | "28000") => "the database refuses this user or password.".into(),
            Some("3D000") => "this database does not exist.".into(),
            code => format!("error {} of the database.", code.unwrap_or("without a number")),
        },
        sqlx::Error::Io(e) => format!("the database cannot be reached ({}).", e.kind()),
        sqlx::Error::PoolTimedOut => "the database does not answer.".into(),
        sqlx::Error::Tls(_) => "the database wants an encrypted connection, which this service cannot do.".into(),
        _ => "the database gave an answer that makes no sense.".into(),
    }
}

/// Connects as echolot_owner. While the database is still starting, it waits for a while.
async fn owner(options: &PgConnectOptions) -> Result<PgConnection, String> {
    let options = options.clone().options([("search_path", "echolot"), ("lock_timeout", "60s")]);
    for _ in 0..30 {
        match PgConnection::connect_with(&options).await {
            Ok(c) => return Ok(c),
            Err(sqlx::Error::Database(e)) if e.code().as_deref() != Some("57P03") => {
                return Err(format!("OWNER_DATABASE_URL: {}", reason(&sqlx::Error::Database(e))));
            }
            Err(e) => log(&format!("Waiting for the database: {}", reason(&e))),
        }
        tokio::time::sleep(Duration::from_secs(1)).await;
    }
    Err("OWNER_DATABASE_URL: the database cannot be reached.".into())
}

async fn migrate(options: &PgConnectOptions) -> Result<(), String> {
    let mut c = owner(options).await?;
    let failed = |e: sqlx::Error| format!("The tables cannot be created: {}", reason(&e));
    let mut tx = c.begin().await.map_err(failed)?;
    // Two instances may start at the same moment: the second one waits here and then finds everything done.
    sqlx::query("SELECT pg_advisory_xact_lock(hashtext('echolot tables'))").execute(&mut *tx).await.map_err(failed)?;
    let there: bool =
        sqlx::query_scalar("SELECT to_regnamespace('echolot') IS NOT NULL").fetch_one(&mut *tx).await.map_err(failed)?;
    if !there {
        let made = sqlx::raw_sql(
            "CREATE SCHEMA echolot; GRANT USAGE ON SCHEMA echolot TO echolot_app;
             CREATE TABLE echolot.migrations (name text PRIMARY KEY, done_at timestamptz NOT NULL DEFAULT now());",
        );
        made.execute(&mut *tx).await.map_err(|e| format!("{} Has setup.sql been run?", failed(e)))?;
    }
    for (name, sql) in MIGRATIONS {
        let new = sqlx::query("INSERT INTO echolot.migrations (name) VALUES ($1) ON CONFLICT DO NOTHING").bind(*name);
        if new.execute(&mut *tx).await.map_err(failed)?.rows_affected() == 1 {
            sqlx::raw_sql(*sql).execute(&mut *tx).await.map_err(failed)?;
        }
    }
    tx.commit().await.map_err(failed)?;
    c.close().await.ok();
    Ok(())
}

/// Row level security is worth nothing for a superuser, for the owner of a table that does not force it, and for a table without it.
async fn check(pool: &PgPool) -> Result<(), String> {
    let failed = |e: sqlx::Error| format!("The rules of the database cannot be checked: {}", reason(&e));
    let (superuser, bypass): (bool, bool) =
        sqlx::query_as("SELECT rolsuper, rolbypassrls FROM pg_roles WHERE rolname = current_user")
            .fetch_one(pool)
            .await
            .map_err(failed)?;
    if superuser {
        return Err("DATABASE_URL is a superuser: then nothing separates the players from each other. Use echolot_app.".into());
    }
    if bypass {
        return Err(
            "The user in DATABASE_URL has BYPASSRLS: then nothing separates the players from each other. Take it away.".into()
        );
    }
    // Member of the owner counts as owner.
    let owned: Option<String> = sqlx::query_scalar(
        "SELECT c.oid::regclass::text FROM pg_class c
         WHERE c.relkind IN ('r', 'p') AND pg_has_role(c.relowner, 'MEMBER') ORDER BY 1 LIMIT 1",
    )
    .fetch_optional(pool)
    .await
    .map_err(failed)?;
    if let Some(table) = owned {
        return Err(format!(
            "The user in DATABASE_URL owns the table {table}: then it can switch the rules off. Use echolot_app."
        ));
    }
    let open: Option<String> = sqlx::query_scalar(
        "SELECT c.relname::text FROM pg_class c
         WHERE c.relnamespace = 'echolot'::regnamespace AND c.relkind IN ('r', 'p') AND c.relname <> 'migrations'
           AND NOT (c.relrowsecurity AND c.relforcerowsecurity) ORDER BY 1 LIMIT 1",
    )
    .fetch_optional(pool)
    .await
    .map_err(failed)?;
    if let Some(table) = open {
        return Err(format!("The table {table} has no forced row level security: everybody could read it."));
    }
    let list: bool = sqlx::query_scalar(
        "SELECT has_table_privilege(c.oid, 'SELECT, INSERT, UPDATE, DELETE') FROM pg_class c
         WHERE c.relnamespace = 'echolot'::regnamespace AND c.relname = 'migrations'",
    )
    .fetch_one(pool)
    .await
    .map_err(failed)?;
    if list {
        return Err("The user in DATABASE_URL can reach the list of migrations. Take the right away.".into());
    }
    Ok(())
}

/// Once an hour: whatever has expired goes. The rules of the database let this user see nothing else.
pub mod housekeeping {
    use super::*;
    use crate::mail::{Mail, Post, Sent};
    use crate::pages::texts::Lang;

    pub async fn run(options: PgConnectOptions, post: Post) {
        loop {
            if let Err(e) = tidy(&options, &post).await {
                log(&format!("Clearing away failed, next try in an hour: {}", reason(&e)));
            }
            tokio::time::sleep(Duration::from_secs(3600)).await;
        }
    }

    async fn tidy(options: &PgConnectOptions, post: &Post) -> sqlx::Result<()> {
        // Gives way at once: what is in use now is not in the way next hour either.
        let options = options.clone().options([("search_path", "echolot"), ("lock_timeout", "500ms")]);
        let mut c = PgConnection::connect_with(&options).await?;
        for sql in [
            "DELETE FROM limits WHERE expires_at < now()",
            "DELETE FROM login_codes WHERE expires_at < now()",
            "DELETE FROM mail_codes WHERE expires_at < now()",
            "DELETE FROM sessions WHERE expires_at < now()",
            "DELETE FROM save_history WHERE why <> 'hour' AND kept_at < now() - interval '90 days'",
            // Two years, and at least 30 days after the mail.
            "DELETE FROM accounts WHERE seen_at < now() - interval '730 days' AND reminded_at < now() - interval '30 days'",
        ] {
            sqlx::query(sql).execute(&mut c).await?;
        }
        remind(&mut c, post).await?;
        c.close().await
    }

    /// Mails to accounts nobody has used for almost two years. No transaction is open while one is on its way.
    async fn remind(c: &mut PgConnection, post: &Post) -> sqlx::Result<()> {
        // Belongs to the connection. If another instance has it, that one sends the mails.
        let mine = sqlx::query_scalar("SELECT pg_try_advisory_lock(hashtext('echolot reminders'))");
        if !mine.fetch_one(&mut *c).await? {
            return Ok(());
        }
        let (mut last, mut silent, mut refused) = (Uuid::nil(), 0, Vec::new());
        // If the mail server is gone, it is for everybody.
        while silent < 3 {
            let next: Option<(Uuid, String, String)> = sqlx::query_as(
                "SELECT id, email, lang FROM accounts WHERE seen_at < now() - interval '700 days' AND reminded_at IS NULL AND id > $1
                 ORDER BY id LIMIT 1",
            )
            .bind(last)
            .fetch_optional(&mut *c)
            .await?;
            let Some((id, email, lang)) = next else { break };
            last = id;
            let sent = post.deliver(&Mail::unused(&email, Lang::from(lang.as_str()))).await;
            silent = if sent == Sent::NoAnswer { silent + 1 } else { 0 };
            // Everybody else is asked again in an hour.
            match sent {
                Sent::Yes => reminded(c, id).await?,
                Sent::Never => refused.push(id),
                Sent::Later | Sent::NoAnswer => {}
            }
        }
        // Whoever has no mailbox any more counts as reminded. If the mail server takes nothing at all, for example because our password
        // for it is wrong, nobody has been warned.
        if post.works() {
            for id in refused {
                reminded(c, id).await?;
            }
        }
        Ok(())
    }

    async fn reminded(c: &mut PgConnection, account: Uuid) -> sqlx::Result<()> {
        sqlx::query("UPDATE accounts SET reminded_at = now() WHERE id = $1").bind(account).execute(&mut *c).await?;
        Ok(())
    }
}
