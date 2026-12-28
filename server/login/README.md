# ECHOLOT login

Accounts and saves of the players. Both versions of the game open its pages in the browser to sign in, and keep the progress of the player here. It is the only program that reaches the database.

It is written in Rust and needs a PostgreSQL 17. It keeps passwords, sessions and codes only as hashes. Row level security in the database keeps the players apart: even a fault in the service cannot show anybody the rows of somebody else. Its log contains no e-mail addresses, no addresses of players, no codes and no saves.

All names below are placeholders: put your own in place of `login.example.com`.

## With ServerOS

[ServerOS](https://serveros.com) brings the reverse proxy, https and the database.

1. Point the subdomain's DNS (A record) at the server.
2. Install **PostgreSQL 17** from the catalogue, with a database `echolot`. It stays inside the server: no address, no open port.
3. Run `setup.sql` once, as the administrator of this database, with two new long passwords of letters and digits:

   ```
   psql -U ADMINISTRATOR -d echolot -v ON_ERROR_STOP=1 -v owner=PASSWORD1 -v app=PASSWORD2 -f setup.sql
   ```

   It creates the two roles of the service. The service itself creates its tables when it starts, and never gets the password of the administrator.
4. On the machine's page: **Deploy service → Your own code**, enter the address of this repository, **Continue**. The branch is `main`. The folder stays the main folder of the repository, because the service takes its fonts from the game.
5. Under **Address** choose **Your domain** and enter the subdomain.
6. Under **Settings** add what `.env.example` lists. `TRUSTED_PROXY=172.16.0.0/12` are Docker's own networks. `PASS_SECRET` is the same as for the crew relay.
7. Under **Advanced**: **Build with** *Its Dockerfile*, **Dockerfile** `server/login/Dockerfile`, **Port your app listens on** `8080`, **Health check** path `/healthz`.
8. **Deploy**, then check it: `curl https://login.example.com/healthz` answers `ok`.

If a new version causes trouble, go back to the one before with **Code only**. Never take the database back with it: the players would lose what they have played since. The tables only ever grow, so an older version works with them.

If it does not start, the log says why in one sentence.

## With Docker and a reverse proxy of your own

1. Copy the repository to the server and run `setup.sql` in your PostgreSQL 17, as above.
2. In the main folder: `docker build -f server/login/Dockerfile -t echolot-login .`
3. Copy `.env.example` to `.env`, fill it in, and start the service in the network of the database:

   ```
   docker run -d --name echolot-login --restart unless-stopped --network NETWORK --env-file .env -p 127.0.0.1:8080:8080 \
     --read-only --cap-drop ALL --security-opt no-new-privileges --memory 256m echolot-login
   ```

4. Let the reverse proxy forward the subdomain. It has to add the address of the player to `X-Forwarded-For`, as Caddy does by itself:

   ```
   login.example.com {
       reverse_proxy 127.0.0.1:8080
   }
   ```

Several instances may run at the same time, also of two versions during an update.

## Settings

| Variable | Meaning |
|---|---|
| `PUBLIC_URL` | Address of this service, without a path. https, except on `127.0.0.1` and `localhost`. Required |
| `WEB_URL` | Address of the browser version. Only there and to the player's own computer the pages lead back. Required |
| `DATABASE_URL` | The database as `echolot_app`. Required. The connection is not encrypted, so the database belongs on the same server |
| `OWNER_DATABASE_URL` | The database as `echolot_owner`, for the tables and for clearing away. Required |
| `TRUSTED_PROXY` | Addresses or networks of the proxy, separated by commas. Only from there `X-Forwarded-For` is believed, and its last entry counts. If it is missing, all players count as one computer and share its limits |
| `SMTP_HOST`, `SMTP_PORT` | Mail server. Port 465 is encrypted from the start, on every other port (587 by default) it has to offer STARTTLS. Only a mail server on `127.0.0.1` or `localhost` is spoken to without encryption |
| `SMTP_USER`, `SMTP_PASSWORD` | Its account, if it needs one |
| `MAIL_FROM` | Sender, for example `ECHOLOT <echolot@example.com>`. Replies should reach somebody |
| `PASS_SECRET` | At least 32 random characters, the same as for the crew relay. Required |
| `LISTEN` | Address to listen on, by default `127.0.0.1`; `0.0.0.0` in the container |
| `PORT` | By default `8080` |

Without mail settings the service only starts if `PUBLIC_URL` is on `127.0.0.1` or `localhost`. Then it writes the six digits into the log.

## Limits

| What | How often |
|---|---|
| Wrong passwords | For one e-mail address 10 in 15 minutes from one computer, and 60 an hour from all strangers together. 40 tries in 15 minutes from one computer, whatever the address |
| Wrong digits | 5 for one mail code, 40 tries in 15 minutes from one computer |
| Mails | To one e-mail address 6 a day from one computer, and 12 a day from all strangers together. 3 for one sign-up. 15 sign-ups and 20 other mails an hour from one computer |
| A browser that has signed in to the account before | 10 wrong passwords in 15 minutes and 12 mails a day, counted for this browser alone |
| Whoever is signed in | 10 wrong passwords in 15 minutes and 6 mails a day, counted for the account |
| Requests of a game, and of a browser that is signed in | 600 a minute |
| Passwords being checked | 2 at once, 40 waiting |
| Size | 64 KB for a save, 8 KB for a form |
| Mails on their way | 5 at once. If the mail server says "later" or does not answer, there are five more tries within 22 minutes; what it refuses for good is not tried again |
| Time | 30 seconds for a request; a line on which nobody reads the answer for 30 seconds is closed |
| Lines | 1000 at once, 100 of them from one computer that is not the proxy |

They hold for addresses with and without an account alike, so that nobody can find out which ones have one. What counts for an e-mail address is kept in the database and survives a restart. A whole household counts as one computer, also with IPv6.

Strangers cannot keep the owner of an account out: one computer alone never uses up what is left for the others, and a browser that has signed in before has limits of its own. It is recognised by a cookie that stays after signing out and opens nothing. One weakness remains: while many computers attack the same address at the same time, its owner cannot sign in from a computer or browser that is new to the account. It has to wait until the attack is over, for the password up to an hour, for a mail up to a day. Games that are signed in already go on.

## What is stored, and for how long

- the e-mail address, the password as a hash (Argon2id, 64 MiB, 3 passes), language, and the day of the last use
- where the player is signed in, until 90 days after the last use. The browser keeps a cookie for 400 days that says it was here before
- the saves; the last ten hours of play; and for 90 days whatever was set aside or replaced by a new journey, at most a hundred for each slot
- for at most a day, how often somebody tried an e-mail address. Address and computer are only there as a hash with a secret key
- nothing else: no names, no addresses of computers, no statistics

Accounts that nobody uses for two years are deleted, with a mail 30 days before. On the account page (`/account`) players bring earlier saves back, change their e-mail address and password, sign out everywhere, download everything and delete the account with all that belongs to it.

## Try it out on your own computer

With Docker, in this folder: `docker compose up -d --build`. Then `http://localhost:8080` works without any settings, and `docker compose logs login` shows the six digits. `docker compose down -v` removes everything again.

Or with Rust and a PostgreSQL 17 on this computer. Once, as the administrator of the database:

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

## Tests

```
TEST_DATABASE_URL=postgres://ADMINISTRATOR:PASSWORD@127.0.0.1:5432/postgres cargo test
```

They need a PostgreSQL 17 that is there for nothing else: every test makes a database of its own and drops it afterwards, and the roles `echolot_owner` and `echolot_app` are created with the passwords `test-owner` and `test-app` and stay. The service runs as a program of its own, mails go to a small mail server in the test. `cargo fmt --check`, `cargo clippy --all-targets -- -D warnings` and `cargo audit` have to be clean.

A new table goes into a new file in `migrations/` and into the list in `src/db.rs`, with forced row level security and rules of its own; a test fails if they are missing.

## Measured

| | |
|---|---|
| Building the image from nothing, on 4 CPU cores | 160 to 200 s, at most 760 MB of memory |
| Size of the image | 11 MB |
| Memory of the service at rest | 3 MB |
| Memory with 38 sign-ins at the same moment | at most 132 MB |

Checking a password takes 64 MB, and only two are checked at once. 256 MB are plenty for the service.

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
