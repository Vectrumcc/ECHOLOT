# ECHOLOT login

Accounts and saves of the players. Both versions of the game open its pages in the browser to sign in, and keep the progress of the player here. It is the only program that reaches the database.

## Try it out on your own computer

With Rust and a PostgreSQL 17 on this computer. Once, as the administrator of the database:

```
psql postgres://postgres@127.0.0.1:5432/postgres -c 'CREATE DATABASE echolot'
psql postgres://postgres@127.0.0.1:5432/echolot -v ON_ERROR_STOP=1 -v owner=test-owner -v app=test-app -f setup.sql
```

If the server has the two roles already, a further database only needs `GRANT CREATE ON DATABASE … TO echolot_owner`. Then, in this folder:

```
PUBLIC_URL=http://127.0.0.1:8080 WEB_URL=http://127.0.0.1:4280 \
DATABASE_URL=postgres://echolot_app:test-app@127.0.0.1:5432/echolot \
OWNER_DATABASE_URL=postgres://echolot_owner:test-owner@127.0.0.1:5432/echolot \
PASS_SECRET=only-for-trying-out-0123456789-0123456789 cargo run
```

Once `listens on` is in the log, it is ready, with its tables. Without a mail server it writes the six digits into the log: `For j…@example.com: the digits are 123456`. Another `PORT` also belongs into `PUBLIC_URL`. Every address may try only so many times (see "Limits"); in tests set `TRUSTED_PROXY=127.0.0.1` and send another `X-Forwarded-For` for each player.

## Interface

All addresses below `PUBLIC_URL`. JSON in UTF-8. Times are milliseconds since 1970. Games send `Authorization: Bearer <token>`. Errors are `{"error":"<word>"}`: 400 `bad_request`, 401 `signed_out`, 404 `not_found`, 409 `conflict`, 410 `gone`, 413 `too_large`, 429 `slow_down` with `Retry-After`, 503 `unavailable`.

| Request | Answer |
|---|---|
| `GET /authorize?client=godot\|web&redirect_uri=…&state=…&code_challenge=…&code_challenge_method=S256&lang=de\|en` | the pages; at the end back to `redirect_uri?code=…&state=…`, or `?error=access_denied&state=…` |
| `POST /api/token` `{"client","code","verifier","redirect_uri"}` | `{"token","account","email"}`; `account` is only for naming the local folder, `email` is masked |
| `GET /api/me` | `{"account","email","now"}` |
| `POST /api/sign-out` | 204; also ends the browser session it came from |
| `GET /api/time` (without a session) | `{"now"}` |
| `POST /api/play` `{"turn"}` | 200 `{"now","saves":{"journey":S,"crew":S,"crews":S}}`, or 202 `{"wait":true}`: ask again after half a second with the same turn |
| `GET /api/play/{turn}` | `{"wanted":true\|false,"now"}`, or 410 |
| `DELETE /api/play/{turn}` | 204, also if it is gone already |
| `PUT /api/saves/{slot}` `{"turn","base","version","played_at","data","keep"}` | 200 `{"version"}`; 409 `{"error":"conflict","save":S}`; 410 if the turn is gone, the state then lies under the earlier saves |
| `POST /api/saves/{slot}/earlier` `{"version","played_at","data"}` | 204; for the state that lost, slots `journey` and `crew` |
| `GET /api/pass` | `{"pass","expires"}`, valid for 24 hours |
| `GET /healthz` (without a session) | `ok`, or 503 if the database does not answer |

**Saves**
- The slots are `journey`, `crew` and `crews`.
- `S` is `null` or `{"version","played_at","data","by"}`. `data` is the save of the game as JSON, or `null` if the player has none any more. `by` is `godot` or `web`.
- `version` is a random UUID made by the game, `base` the version the state builds on, or `null`. Sending the same `version` again answers 200. `keep` is optional and puts the state that is being replaced under the earlier saves: `"new"` when a new journey replaces the old one, `"aside"` when this computer won a conflict (it then sends the version of the server as `base`).
- A `played_at` in the future counts as now.
- Whoever writes to `crews` without the turn gets 410 as well, but nothing is put aside there: the game still has its journeys and merges them the next time it starts.
- Earlier saves: one state per hour of play, the last 10, and for 90 days whatever was set aside. Bringing one back on the account page gives it a new version and the time now, and takes the turn away from a running game.

**Turns**
- `turn` is a random UUID made by the game. Claiming a turn one already has answers 200 again.
- The service gives out a turn if nobody has one, if the other one let go, if the other one has not asked for 10 seconds, or if somebody has been waiting for 8 seconds. Of two waiting ones the later wins, the earlier gets 410.

**Signing in**
- `redirect_uri`: `client=godot` only `http://127.0.0.1:<port 1024–65535>/callback`; `client=web` only `<WEB_URL>/auth/callback` or `http://127.0.0.1:<port 1024–65535>/auth/callback`.
- `state` is 16 to 200 characters of `A–Z a–z 0–9 - _`. A request to `/authorize` with a wrong value shows a page that says so and never leads anywhere else.
- `code` works once and for 60 seconds; whatever is wrong with it, the answer is 400. `code_challenge` = base64url(SHA-256(verifier)) without `=`. Test value: verifier `dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk`, challenge `E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM`.
- The way back is an ordinary change of page, never a request by a script: Chrome asks for permission when a public page contacts a program on the same computer. Browsers apply `form-action` to redirects too, so a form leads to a page of our own first, and that page leads on (`<meta http-equiv="refresh">` and a visible link).

**Pass** for the crew relay: `v1.<seconds since 1970 when it ends>.<16 random bytes, base64url>.<seal>`, seal = base64url(HMAC-SHA256(`PASS_SECRET`, `echolot-pass.` + everything before the last dot)), base64url without `=`. It contains nothing about the player. Compare in constant time. Test value with the secret `test-secret-only-for-the-tests-0123456789`: `v1.2000000000.AAECAwQFBgcICQoLDA0ODw.NrnS2WeVnwTBt_4dHQjLLXaHrHFOJmJVBFzesSbyz7g`
