# ECHOLOT relay

Passes the state of every player on to the others of the same crew, so that people can play together over the internet by typing nothing but a five-letter code. It is the same class the game uses at home (`apps/godot/core/Crew/Net/Relay.cs`), in a program of its own.

It keeps the newest state of everybody who is there, in memory only. It stores nothing and logs neither names nor codes nor addresses nor messages nor passes.

All names below are placeholders: put your own in place of `relay.example.com`.

## What you need

- a server with Docker and a reverse proxy that already ends https for other sites (Caddy, nginx, Traefik …)
- a subdomain that points to the server

## Setup

1. Copy the repository to the server, or only `server/relay/`, `apps/godot/Directory.Build.props` and `apps/godot/core/Crew/Net/`, in the same folders.
2. In `server/relay/` write the file `.env`:

   ```
   PUBLIC_URL=https://relay.example.com
   PASS_SECRET=...
   ```

   `PASS_SECRET` is the one of the login service (`server/login`). With it only players with an account get in. Without a login service leave the line out: then the relay is open to everybody. Keep the file out of the repository.

3. Start it in the same folder:

   ```
   docker compose up -d --build
   ```

   It now listens on `127.0.0.1:8080`, only for the server itself. If the port is taken, change the first `8080` in `compose.yaml`.

4. Let the reverse proxy forward the subdomain. It has to leave `Host` as it is, let WebSockets through and add the address of the player to `X-Forwarded-For`.

   Caddy does all three by itself:

   ```
   relay.example.com {
       reverse_proxy 127.0.0.1:8080
   }
   ```

   nginx, inside the `server` block of the subdomain:

   ```
   location / {
       proxy_pass http://127.0.0.1:8080;
       proxy_http_version 1.1;
       proxy_set_header Host $host;
       proxy_set_header Upgrade $http_upgrade;
       proxy_set_header Connection "upgrade";
       proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
       proxy_read_timeout 120s;
   }
   ```

5. Check it:

   ```
   curl https://relay.example.com/healthz
   ```

   The answer is `ok`.

6. If it is not the relay the game already knows, tell the game: in the settings under "Relay", or for everybody in the constant `Nets.BuiltInRelay` (`apps/godot/core/Crew/Net/Nets.cs`): `wss://relay.example.com/__crew`.

If the proxy itself runs in a container, put it into the same Docker network, forward to `relay:8080` and set `TRUSTED_PROXY` to the address or the network of the proxy.

## With ServerOS

[ServerOS](https://serveros.com) brings the reverse proxy and https itself; `compose.yaml` is not needed.

1. Point the subdomain's DNS (A record) at the server.
2. On the machine's page: **Deploy service → Your own code**, enter the address of this repository, **Continue**.
3. The branch is `main`. The folder stays the main folder of the repository, because the relay shares its code with the game.
4. Under **Address** choose **Your domain** and enter the subdomain.
5. Under **Settings** add `PUBLIC_URL=https://relay.example.com`, `TRUSTED_PROXY=172.16.0.0/12` (Docker's own networks; the port is only open on the server itself) and `PASS_SECRET` with the value of the login service.
6. Under **Advanced**: **Build with** *Its Dockerfile*, **Dockerfile** `server/relay/Dockerfile`, **Port your app listens on** `8080`, **Health check** path `/healthz`.
7. **Deploy**, then check as in step 5 above.

Run only one instance: crews live in its memory. A new version interrupts the line for a moment; players come back to their seats by themselves.

## Settings

| Variable | Meaning |
|---|---|
| `PUBLIC_URL` | Address the players use, without a path. Only requests with this `Host` and this `Origin` are let in. Required |
| `TRUSTED_PROXY` | Addresses or networks of the proxy, separated by commas. Only from there `X-Forwarded-For` is believed. If it is missing, all players count as one computer, and only 8 can play |
| `PASS_SECRET` | Secret of at least 32 characters, exactly the same as in the login service. If it is missing, everybody can use the relay, and it says so when it starts |
| `LISTEN` | Address to listen on, by default `127.0.0.1`; `0.0.0.0` in the container |
| `PORT` | By default `8080` |

## Who gets in

With `PASS_SECRET` the game has to show a pass in the header `X-Echolot-Pass` when it connects; everybody else gets 401. The login service gives passes to players who are signed in, sealed with the secret and valid for 24 hours (its form is in `server/login/README.md`). The relay checks seal and end by itself: it never asks the login service, and a pass does not tell it who somebody is. Whoever is connected stays so when the pass ends. The clock of the server has to be right.

To change the secret, change it in the login service first and in the relay straight after. Games that still have an old pass fetch a new one by themselves, once. The other way round they fetch it while the login service still seals with the old secret, and crews that lose their connection then cannot come back.

At home, where the game itself is the relay, nobody needs a pass.

## Limits

6 KiB per message, 8 players per room, 60 messages a second and player, 128 connections in all, 8 per address, 10 joins per minute and address into rooms that do not exist (then nobody new gets in from there for the rest of the minute, so codes cannot be guessed). The container gets 128 MB, half a core and no rights; it does not run as root, starts again by itself, and `docker compose ps` shows its health.

## Load test

With 16 crews of four, everybody sending the largest state the game allows ten times a second:

```
PUBLIC_URL=http://127.0.0.1:8080 PASS_SECRET= docker compose up -d --build
node load.mjs --pid $(docker inspect -f '{{.State.Pid}}' $(docker compose ps -q))
```

Do this on a test computer, not on the server while people play. Measured on 2026-12-26 in the container: 56 MB, 16 % of a core, delay 26 ms (99 % below 37 ms), nobody lost.
