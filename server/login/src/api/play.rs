//! Whose turn it is: only one game of an account plays. Every step first locks the one row of the account in `plays`, so two games that
//! ask at the same moment come one after the other, also with two instances of the service.

use axum::Json;
use axum::extract::Path;
use axum::http::StatusCode;
use axum::response::IntoResponse;
use serde::{Deserialize, Serialize};
use serde_json::json;
use uuid::Uuid;

use super::{Answer, Game, No, Sent, now, raw, saves};
use crate::db::{Signed, Tx};

#[derive(Deserialize)]
struct Claim {
    turn: Uuid,
}

#[derive(sqlx::FromRow)]
pub struct Row {
    pub turn: Option<Uuid>,
    /// Not heard from for ten seconds: crashed, or without a connection.
    silent: bool,
    wanted_by: Option<Uuid>,
    /// It has had eight seconds to save and let go.
    waited: bool,
    beaten: Vec<Uuid>,
}

/// Also the first step of everything that writes saves (db::alone).
/// clock_timestamp and not now(): now() is when the transaction began, and it may have waited for the lock since.
pub async fn lock(tx: &mut Tx, who: &Signed) -> sqlx::Result<Row> {
    sqlx::query_as(
        "INSERT INTO plays AS p (account_id, session_id) VALUES ($1, $2)
         ON CONFLICT (account_id) DO UPDATE SET account_id = excluded.account_id
         RETURNING turn, seen_at < clock_timestamp() - interval '10 seconds' AS silent,
                   wanted_by, coalesce(wanted_at <= clock_timestamp() - interval '8 seconds', false) AS waited, beaten",
    )
    .bind(who.account)
    .bind(who.session)
    .fetch_one(&mut **tx)
    .await
}

pub async fn claim(Sent(Game { mut tx, who }, body): Sent) -> Answer {
    let Claim { turn } = body.read()?;
    let mut row = lock(&mut tx, &who).await?;

    // A later one came while this one waited. It is told once; if the player then asks again, that counts as a new wish.
    if row.beaten.contains(&turn) {
        sqlx::query("UPDATE plays SET beaten = array_remove(beaten, $1)").bind(turn).execute(&mut *tx).await?;
        tx.commit().await?;
        return Err(No::Gone);
    }
    if row.turn == Some(turn) {
        sqlx::query("UPDATE plays SET seen_at = clock_timestamp(), session_id = $1").bind(who.session).execute(&mut *tx).await?;
        return given(tx).await;
    }

    let mine = row.wanted_by == Some(turn);
    if let Some(earlier) = row.wanted_by.filter(|_| !mine) {
        row.beaten.push(earlier);
        // Whoever never asks again would stay in the list forever.
        let old = row.beaten.len().saturating_sub(10);
        row.beaten.drain(..old);
    }
    if row.turn.is_none() || row.silent || (mine && row.waited) {
        sqlx::query(
            "UPDATE plays SET turn = $1, session_id = $2, seen_at = clock_timestamp(), wanted_by = NULL, wanted_at = NULL, beaten = $3",
        )
        .bind(turn)
        .bind(who.session)
        .bind(&row.beaten)
        .execute(&mut *tx)
        .await?;
        return given(tx).await;
    }
    if !mine {
        sqlx::query("UPDATE plays SET wanted_by = $1, wanted_at = clock_timestamp(), beaten = $2")
            .bind(turn)
            .bind(&row.beaten)
            .execute(&mut *tx)
            .await?;
    }
    tx.commit().await?;
    Ok((StatusCode::ACCEPTED, Json(json!({ "wait": true }))).into_response())
}

/// The saves are read in the same transaction as the turn: nothing of the game before can come in between.
async fn given(mut tx: Tx) -> Answer {
    let saves = saves::all(&mut tx).await?;
    tx.commit().await?;
    raw(StatusCode::OK, &Given { now: now(), saves })
}

#[derive(Serialize)]
struct Given {
    now: i64,
    saves: saves::All,
}

fn turn(text: &str) -> Answer<Uuid> {
    text.parse().map_err(|_| No::Bad)
}

/// "I am still here. Does anybody want to play?"
pub async fn ask(Path(text): Path<String>, Game { mut tx, .. }: Game) -> Answer {
    let wanted: Option<bool> =
        sqlx::query_scalar("UPDATE plays SET seen_at = clock_timestamp() WHERE turn = $1 RETURNING wanted_by IS NOT NULL")
            .bind(turn(&text)?)
            .fetch_optional(&mut *tx)
            .await?;
    tx.commit().await?;
    let wanted = wanted.ok_or(No::Gone)?;
    Ok(Json(json!({ "wanted": wanted, "now": now() })).into_response())
}

/// Saved and gone. Whoever was only waiting stops waiting.
pub async fn let_go(Path(text): Path<String>, Game { mut tx, .. }: Game) -> Answer {
    sqlx::query(
        "UPDATE plays SET turn = nullif(turn, $1), beaten = array_remove(beaten, $1),
           wanted_at = CASE WHEN wanted_by = $1 THEN NULL ELSE wanted_at END, wanted_by = nullif(wanted_by, $1)",
    )
    .bind(turn(&text)?)
    .execute(&mut *tx)
    .await?;
    tx.commit().await?;
    Ok(StatusCode::NO_CONTENT.into_response())
}

/// Takes the turn away from whoever has it: something about the saves was changed from outside the games.
pub async fn end(tx: &mut Tx) -> sqlx::Result<()> {
    sqlx::query("UPDATE plays SET turn = NULL").execute(&mut **tx).await?;
    Ok(())
}

/// Does this game have the turn? Nobody else gets it until the transaction is over.
pub async fn has(tx: &mut Tx, who: &Signed, turn: Uuid) -> sqlx::Result<bool> {
    lock(tx, who).await?;
    let seen = sqlx::query("UPDATE plays SET seen_at = clock_timestamp() WHERE turn = $1").bind(turn).execute(&mut **tx).await?;
    Ok(seen.rows_affected() == 1)
}
