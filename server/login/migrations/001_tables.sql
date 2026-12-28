-- Runs once, as echolot_owner, in the schema echolot.
--
-- Nobody reaches the data of others. Every request tells the database, for its own transaction only, which account is signed in
-- (echolot.account) and which key was presented (echolot.key: the hash of a token or code, or an e-mail address). The policies below
-- hand out nothing but the rows that belong to them. Without either there are no rows at all.
--
-- Changes come as further files and only ever add something: during an update the old and the new version run side by side.

CREATE FUNCTION me() RETURNS uuid LANGUAGE sql STABLE PARALLEL SAFE AS $$ SELECT nullif(current_setting('echolot.account', true), '')::uuid $$;
CREATE FUNCTION shown() RETURNS text LANGUAGE sql STABLE PARALLEL SAFE AS $$ SELECT nullif(current_setting('echolot.key', true), '') $$;

CREATE TABLE accounts (
  id          uuid PRIMARY KEY,
  email       text NOT NULL CHECK (length(email) BETWEEN 3 AND 254),
  -- In small letters: one address, one account.
  email_key   text NOT NULL UNIQUE,
  password    text NOT NULL, -- hash
  lang        text NOT NULL CHECK (lang IN ('de', 'en')),
  created_at  timestamptz NOT NULL DEFAULT now(),
  -- Last use, to the day. Accounts nobody uses are deleted after two years, with a mail before.
  seen_at     timestamptz NOT NULL DEFAULT now(),
  reminded_at timestamptz
);
CREATE INDEX accounts_seen ON accounts (seen_at);

-- Wrong passwords, wrong digits and mails, counted for each e-mail address. Here and not in memory, so that a restart does not reset
-- them; and not in accounts, so that an address without an account is slowed down in exactly the same way.
CREATE TABLE limits (
  key        text PRIMARY KEY, -- hash of what is counted and the address
  count      int NOT NULL,
  expires_at timestamptz NOT NULL
);
CREATE INDEX limits_expire ON limits (expires_at);

CREATE TABLE sessions (
  id          uuid PRIMARY KEY,
  account_id  uuid NOT NULL REFERENCES accounts ON DELETE CASCADE,
  token       text NOT NULL UNIQUE, -- hash
  -- browser = the pages of this service, godot and web = the two versions of the game.
  client      text NOT NULL CHECK (client IN ('browser', 'godot', 'web')),
  -- The browser session a game was signed in with: signing out in the game ends that one too.
  parent      uuid REFERENCES sessions ON DELETE SET NULL,
  created_at  timestamptz NOT NULL DEFAULT now(),
  used_at     timestamptz NOT NULL DEFAULT now(),
  expires_at  timestamptz NOT NULL
);
CREATE INDEX sessions_account ON sessions (account_id);
CREATE INDEX sessions_parent ON sessions (parent);
CREATE INDEX sessions_expire ON sessions (expires_at);

-- What the browser takes back to the game: valid once, for a minute.
CREATE TABLE login_codes (
  code         text PRIMARY KEY, -- hash
  account_id   uuid NOT NULL REFERENCES accounts ON DELETE CASCADE,
  session_id   uuid NOT NULL REFERENCES sessions ON DELETE CASCADE,
  client       text NOT NULL CHECK (client IN ('godot', 'web')),
  redirect_uri text NOT NULL,
  challenge    text NOT NULL,
  expires_at   timestamptz NOT NULL
);
CREATE INDEX login_codes_account ON login_codes (account_id);
CREATE INDEX login_codes_session ON login_codes (session_id);
CREATE INDEX login_codes_expire ON login_codes (expires_at);

-- The six digits sent by mail. An account only exists once they have been entered.
CREATE TABLE mail_codes (
  secret     text PRIMARY KEY, -- hash of what the browser keeps in a cookie meanwhile
  purpose    text NOT NULL CHECK (purpose IN ('sign-up', 'password', 'email')),
  account_id uuid REFERENCES accounts ON DELETE CASCADE,
  email      text NOT NULL CHECK (length(email) BETWEEN 3 AND 254),
  password   text, -- hash, only for 'sign-up'
  lang       text NOT NULL CHECK (lang IN ('de', 'en')),
  -- Hash of the digits together with the secret. Null = none can be right, and the page must not show why.
  code       text,
  tries      int NOT NULL DEFAULT 0,
  sent       int NOT NULL DEFAULT 1,
  expires_at timestamptz NOT NULL
);
CREATE INDEX mail_codes_account ON mail_codes (account_id);
CREATE INDEX mail_codes_expire ON mail_codes (expires_at);

-- journey = echolot.save.v1, crew = echolot.coop.v1, crews = echolot.coop.v1.alt in the game.
CREATE TABLE saves (
  account_id uuid NOT NULL REFERENCES accounts ON DELETE CASCADE,
  slot       text NOT NULL CHECK (slot IN ('journey', 'crew', 'crews')),
  -- Random, made by the game. Numbers that count up could mean two different states after a backup has been restored.
  version    uuid NOT NULL,
  data       json, -- null = the player has none any more
  played_at  timestamptz NOT NULL,
  written_by text NOT NULL,
  updated_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (account_id, slot)
);

-- Earlier saves: one for every hour of play, and what was set aside or replaced by a new journey.
CREATE TABLE save_history (
  id         uuid PRIMARY KEY,
  account_id uuid NOT NULL REFERENCES accounts ON DELETE CASCADE,
  slot       text NOT NULL CHECK (slot IN ('journey', 'crew')),
  version    uuid NOT NULL,
  data       json NOT NULL,
  played_at  timestamptz NOT NULL,
  written_by text NOT NULL,
  why        text NOT NULL CHECK (why IN ('hour', 'aside', 'new')),
  kept_at    timestamptz NOT NULL DEFAULT now(),
  UNIQUE (account_id, slot, version)
);
CREATE INDEX save_history_kept ON save_history (kept_at);

-- Who is playing: only one game of an account at a time.
CREATE TABLE plays (
  account_id uuid PRIMARY KEY REFERENCES accounts ON DELETE CASCADE,
  turn       uuid, -- null = nobody
  session_id uuid NOT NULL REFERENCES sessions ON DELETE CASCADE,
  seen_at    timestamptz NOT NULL DEFAULT now(),
  -- Another game waits for this one to save and let go: its turn, and since when.
  wanted_by  uuid,
  wanted_at  timestamptz,
  -- Games that waited too and lost to a later one, until they have been told.
  beaten     uuid[] NOT NULL DEFAULT '{}'
);
CREATE INDEX plays_session ON plays (session_id);

-- ---------- Who may see what ----------

ALTER TABLE accounts     ENABLE ROW LEVEL SECURITY; ALTER TABLE accounts     FORCE ROW LEVEL SECURITY;
ALTER TABLE limits       ENABLE ROW LEVEL SECURITY; ALTER TABLE limits       FORCE ROW LEVEL SECURITY;
ALTER TABLE sessions     ENABLE ROW LEVEL SECURITY; ALTER TABLE sessions     FORCE ROW LEVEL SECURITY;
ALTER TABLE login_codes  ENABLE ROW LEVEL SECURITY; ALTER TABLE login_codes  FORCE ROW LEVEL SECURITY;
ALTER TABLE mail_codes   ENABLE ROW LEVEL SECURITY; ALTER TABLE mail_codes   FORCE ROW LEVEL SECURITY;
ALTER TABLE saves        ENABLE ROW LEVEL SECURITY; ALTER TABLE saves        FORCE ROW LEVEL SECURITY;
ALTER TABLE save_history ENABLE ROW LEVEL SECURITY; ALTER TABLE save_history FORCE ROW LEVEL SECURITY;
ALTER TABLE plays        ENABLE ROW LEVEL SECURITY; ALTER TABLE plays        FORCE ROW LEVEL SECURITY;

-- The rows of whoever is signed in.
CREATE POLICY own ON accounts     TO echolot_app USING (id = (SELECT me()))         WITH CHECK (id = (SELECT me()));
CREATE POLICY own ON sessions     TO echolot_app USING (account_id = (SELECT me())) WITH CHECK (account_id = (SELECT me()));
CREATE POLICY own ON login_codes  TO echolot_app USING (account_id = (SELECT me())) WITH CHECK (account_id = (SELECT me()));
CREATE POLICY own ON saves        TO echolot_app USING (account_id = (SELECT me())) WITH CHECK (account_id = (SELECT me()));
CREATE POLICY own ON save_history TO echolot_app USING (account_id = (SELECT me())) WITH CHECK (account_id = (SELECT me()));
CREATE POLICY own ON plays        TO echolot_app USING (account_id = (SELECT me())) WITH CHECK (account_id = (SELECT me()));

-- Before anybody is signed in: only the one row whose key was presented.
CREATE POLICY shown ON accounts    FOR SELECT TO echolot_app USING (email_key = (SELECT shown()));
CREATE POLICY shown ON sessions    FOR SELECT TO echolot_app USING (token = (SELECT shown()));
CREATE POLICY shown ON login_codes FOR SELECT TO echolot_app USING (code = (SELECT shown()));
CREATE POLICY spent ON login_codes FOR DELETE TO echolot_app USING (code = (SELECT shown()));
CREATE POLICY shown ON mail_codes  TO echolot_app USING (secret = (SELECT shown())) WITH CHECK (secret = (SELECT shown()));
CREATE POLICY shown ON limits      TO echolot_app USING (key = (SELECT shown())) WITH CHECK (key = (SELECT shown()));

-- Housekeeping sees only what has expired.
CREATE POLICY expired ON limits       TO echolot_owner USING (expires_at < now());
CREATE POLICY expired ON sessions     TO echolot_owner USING (expires_at < now());
CREATE POLICY expired ON login_codes  TO echolot_owner USING (expires_at < now());
CREATE POLICY expired ON mail_codes   TO echolot_owner USING (expires_at < now());
CREATE POLICY expired ON save_history TO echolot_owner USING (why <> 'hour' AND kept_at < now() - interval '90 days');
CREATE POLICY unused  ON accounts     TO echolot_owner USING (seen_at < now() - interval '700 days');

GRANT SELECT, INSERT, UPDATE, DELETE ON accounts, limits, sessions, login_codes, mail_codes, saves, save_history, plays TO echolot_app;
