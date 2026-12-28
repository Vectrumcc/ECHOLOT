//! The saves. A game may only write while it has the turn, and only on top of the state it knows; everything that loses is kept.

use axum::Json;
use axum::extract::Path;
use axum::http::StatusCode;
use axum::response::IntoResponse;
use serde::{Deserialize, Serialize};
use serde_json::json;
use serde_json::value::RawValue;
use uuid::Uuid;

use super::{Answer, Game, MOST_DATA, No, Sent, play, raw};
use crate::db::Tx;

#[derive(Serialize, Default)]
pub struct All {
    journey: Option<Save>,
    crew: Option<Save>,
    crews: Option<Save>,
}

#[derive(Serialize)]
pub struct Save {
    version: Uuid,
    played_at: i64,
    data: Option<Box<RawValue>>,
    by: String,
}

#[derive(Serialize)]
struct Conflict {
    error: &'static str,
    save: Option<Save>,
}

type Row = (String, Uuid, i64, Option<String>, String);

impl From<Row> for Save {
    fn from((_, version, played_at, data, by): Row) -> Self {
        // It was checked when it came in.
        Self { version, played_at, data: data.and_then(|d| RawValue::from_string(d).ok()), by }
    }
}

pub async fn all(tx: &mut Tx) -> sqlx::Result<All> {
    let mut all = All::default();
    for row in read(tx, None).await? {
        match row.0.as_str() {
            "journey" => all.journey = Some(row.into()),
            "crew" => all.crew = Some(row.into()),
            _ => all.crews = Some(row.into()),
        }
    }
    Ok(all)
}

async fn read(tx: &mut Tx, slot: Option<&str>) -> sqlx::Result<Vec<Row>> {
    sqlx::query_as(
        "SELECT slot, version, (extract(epoch FROM played_at) * 1000)::bigint, data::text, written_by FROM saves
         WHERE slot = $1 OR $1 IS NULL",
    )
    .bind(slot)
    .fetch_all(&mut **tx)
    .await
}

#[derive(Deserialize)]
struct Upload<'a> {
    turn: Uuid,
    base: Option<Uuid>,
    version: Uuid,
    played_at: i64,
    #[serde(borrow)]
    data: &'a RawValue,
    keep: Option<Keep>,
}

#[derive(Deserialize, Clone, Copy, PartialEq)]
#[serde(rename_all = "lowercase")]
enum Keep {
    New,
    Aside,
}

#[derive(Deserialize)]
struct Lost<'a> {
    version: Uuid,
    played_at: i64,
    #[serde(borrow)]
    data: &'a RawValue,
}

pub async fn store(Path(slot): Path<String>, Sent(Game { mut tx, who }, body): Sent) -> Answer {
    let slot = known(&slot)?;
    let u: Upload = body.read()?;
    let data = checked(slot, u.data)?;
    check_time(u.played_at)?;

    let mine = play::has(&mut tx, &who, u.turn).await?;
    let current: Option<Save> = read(&mut tx, Some(slot)).await?.pop().map(Save::from);
    if current.as_ref().is_some_and(|c| c.version == u.version) {
        // It arrived the first time already, only the answer was lost.
        tx.commit().await?;
        return if mine { stored(u.version) } else { Err(No::Gone) };
    }
    if !mine {
        // Somebody else plays by now. The state is not lost, the player can bring it back.
        if let (Some(data), true) = (data, slot != "crews") {
            set_aside(&mut tx, slot, u.version, data, u.played_at, &who.client).await?;
        }
        tx.commit().await?;
        return Err(No::Gone);
    }
    if current.as_ref().map(|c| c.version) != u.base {
        tx.commit().await?;
        return raw(StatusCode::CONFLICT, &Conflict { error: "conflict", save: current });
    }

    if slot != "crews" && current.is_some_and(|c| c.data.is_some()) {
        match u.keep {
            Some(Keep::New) => keep(&mut tx, slot, "new").await?,
            Some(Keep::Aside) => keep(&mut tx, slot, "aside").await?,
            None => keep_hour(&mut tx, slot).await?,
        }
    }
    write(&mut tx, slot, u.version, data, u.played_at, &who.client).await?;
    tx.commit().await?;
    stored(u.version)
}

pub async fn earlier(Path(slot): Path<String>, Sent(Game { mut tx, who }, body): Sent) -> Answer {
    let slot = known(&slot).ok().filter(|s| *s != "crews").ok_or(No::NotFound)?;
    let lost: Lost = body.read()?;
    let data = checked(slot, lost.data)?.ok_or(No::Bad)?;
    check_time(lost.played_at)?;
    play::lock(&mut tx, &who).await?;
    set_aside(&mut tx, slot, lost.version, data, lost.played_at, &who.client).await?;
    tx.commit().await?;
    Ok(StatusCode::NO_CONTENT.into_response())
}

fn stored(version: Uuid) -> Answer {
    Ok(Json(json!({ "version": version })).into_response())
}

fn known(slot: &str) -> Answer<&'static str> {
    ["journey", "crew", "crews"].into_iter().find(|s| *s == slot).ok_or(No::NotFound)
}

/// None = the player has no save any more.
fn checked<'a>(slot: &str, data: &'a RawValue) -> Answer<Option<&'a str>> {
    let text = data.get();
    if text.len() > MOST_DATA {
        return Err(No::TooLarge);
    }
    let fits = match text.as_bytes().first() {
        Some(b'{') => slot != "crews",
        Some(b'[') => slot == "crews",
        _ => text == "null",
    };
    if !fits || !shallow(text) {
        return Err(No::Bad);
    }
    Ok((text != "null").then_some(text))
}

/// Saves are a few levels deep. The database would refuse thousands of brackets with an error that looks like a fault.
fn shallow(json: &str) -> bool {
    let (mut depth, mut text, mut escaped) = (0, false, false);
    json.bytes().all(|b| {
        match b {
            _ if escaped => escaped = false,
            b'\\' if text => escaped = true,
            b'"' => text = !text,
            b'{' | b'[' if !text => depth += 1,
            b'}' | b']' if !text => depth -= 1,
            _ => {}
        }
        depth <= 64
    })
}

/// Between 1970 and the year 3000; what lies in the future becomes now when it is written.
fn check_time(played_at: i64) -> Answer<()> {
    if (0..=32_503_680_000_000).contains(&played_at) { Ok(()) } else { Err(No::Bad) }
}

async fn write(tx: &mut Tx, slot: &str, version: Uuid, data: Option<&str>, played_at: i64, by: &str) -> sqlx::Result<()> {
    sqlx::query(
        "INSERT INTO saves (account_id, slot, version, data, played_at, written_by)
         VALUES (me(), $1, $2, $3::json, least(to_timestamp($4::float8 / 1000), clock_timestamp()), $5)
         ON CONFLICT (account_id, slot) DO UPDATE SET version = excluded.version, data = excluded.data,
           played_at = excluded.played_at, written_by = excluded.written_by, updated_at = now()",
    )
    .bind(slot)
    .bind(version)
    .bind(data)
    .bind(played_at)
    .bind(by)
    .execute(&mut **tx)
    .await?;
    Ok(())
}

async fn set_aside(tx: &mut Tx, slot: &str, version: Uuid, data: &str, played_at: i64, by: &str) -> sqlx::Result<()> {
    sqlx::query(
        "INSERT INTO save_history (id, account_id, slot, version, data, played_at, written_by, why)
         VALUES ($1, me(), $2, $3, $4::json, least(to_timestamp($5::float8 / 1000), clock_timestamp()), $6, 'aside')
         ON CONFLICT (account_id, slot, version) DO UPDATE SET why = 'aside', kept_at = now()",
    )
    .bind(Uuid::new_v4())
    .bind(slot)
    .bind(version)
    .bind(data)
    .bind(played_at)
    .bind(by)
    .execute(&mut **tx)
    .await?;
    trim(tx, slot).await
}

/// Puts the state that is about to be replaced under the earlier saves.
async fn keep(tx: &mut Tx, slot: &str, why: &str) -> sqlx::Result<()> {
    sqlx::query(
        "INSERT INTO save_history (id, account_id, slot, version, data, played_at, written_by, why)
         SELECT $1, account_id, slot, version, data, played_at, written_by, $3 FROM saves WHERE slot = $2 AND data IS NOT NULL
         ON CONFLICT (account_id, slot, version) DO UPDATE SET why = excluded.why, kept_at = now()",
    )
    .bind(Uuid::new_v4())
    .bind(slot)
    .bind(why)
    .execute(&mut **tx)
    .await?;
    trim(tx, slot).await
}

/// One state for every hour in which somebody plays: the one that is being replaced, if the last one was kept an hour ago or more.
async fn keep_hour(tx: &mut Tx, slot: &str) -> sqlx::Result<()> {
    let recent: bool = sqlx::query_scalar(
        "SELECT EXISTS (SELECT FROM save_history WHERE slot = $1 AND why = 'hour' AND kept_at > now() - interval '1 hour')",
    )
    .bind(slot)
    .fetch_one(&mut **tx)
    .await?;
    if recent { Ok(()) } else { keep(tx, slot, "hour").await }
}

/// The last ten hours. What was set aside stays for 90 days, but nobody can fill the disk with it: a hundred for each slot are far more
/// than anybody ever loses.
async fn trim(tx: &mut Tx, slot: &str) -> sqlx::Result<()> {
    sqlx::query(
        "DELETE FROM save_history WHERE id IN (
           SELECT id FROM (
             SELECT id, why, row_number() OVER (PARTITION BY why = 'hour' ORDER BY kept_at DESC, played_at DESC) AS n
             FROM save_history WHERE slot = $1
           ) AS h WHERE n > CASE WHEN why = 'hour' THEN 10 ELSE 100 END)",
    )
    .bind(slot)
    .execute(&mut **tx)
    .await?;
    Ok(())
}

/// Brings an earlier save back, from the account page. It gets a new version and the time now, so that every game takes it over, and the
/// state it replaces is kept. False = there is no such save.
pub async fn bring_back(tx: &mut Tx, id: Uuid) -> sqlx::Result<bool> {
    // First the turn, as when a game writes: an upload that is on its way comes before or after, never in between.
    play::end(tx).await?;
    let slot: Option<String> =
        sqlx::query_scalar("SELECT slot FROM save_history WHERE id = $1").bind(id).fetch_optional(&mut **tx).await?;
    let Some(slot) = slot else { return Ok(false) };
    sqlx::query("UPDATE save_history SET kept_at = now() WHERE id = $1 AND why <> 'hour'").bind(id).execute(&mut **tx).await?;
    let (data, by): (String, String) =
        sqlx::query_as("SELECT data::text, written_by FROM save_history WHERE id = $1").bind(id).fetch_one(&mut **tx).await?;
    keep(tx, &slot, "aside").await?;
    write(tx, &slot, Uuid::new_v4(), Some(&data), super::now(), &by).await?;
    Ok(true)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn depth() {
        assert!(shallow(r#"{"a":[1,"[[[[\"]]{{",{"b":[]}]}"#));
        assert!(shallow(&("[".repeat(64) + &"]".repeat(64))));
        assert!(!shallow(&("[".repeat(65) + &"]".repeat(65))));
        let text = format!("[\"{}\"]", "[".repeat(1000));
        assert!(shallow(&text));
    }

    #[test]
    fn data_fits_its_slot() {
        let check = |slot: &str, json: &str| {
            let raw = RawValue::from_string(json.to_owned()).expect("json");
            checked(slot, &raw).map(|d| d.is_some())
        };
        assert_eq!(check("journey", "{}"), Ok(true));
        assert_eq!(check("crew", "null"), Ok(false));
        assert_eq!(check("crews", "[{}]"), Ok(true));
        for (slot, json) in [("journey", "[]"), ("crews", "{}"), ("journey", "1"), ("journey", "\"x\""), ("crew", "true")] {
            assert_eq!(check(slot, json), Err(No::Bad), "{slot} {json}");
        }
        let large = |n: usize| format!("{{\"a\":\"{}\"}}", "x".repeat(n - 8));
        assert_eq!(check("journey", &large(MOST_DATA)), Ok(true));
        assert_eq!(check("journey", &large(MOST_DATA + 1)), Err(No::TooLarge));
    }
}
