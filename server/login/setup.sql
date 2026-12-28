-- Creates the two roles of the login service. Run it once, as the administrator of the database, with two new passwords:
--
--   psql -U echolot_admin -d echolot -v ON_ERROR_STOP=1 -v owner=PASSWORD1 -v app=PASSWORD2 -f setup.sql
--
-- The administrator is a superuser, and row level security does not count for superusers. So the service never gets that password.

-- Owns the tables. The service uses it when it starts and to clear away what has expired.
CREATE ROLE echolot_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS PASSWORD :'owner';
-- Does everything the players ask for, and sees only the rows of whoever asks.
CREATE ROLE echolot_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS PASSWORD :'app';

SELECT format('GRANT CREATE ON DATABASE %I TO echolot_owner', current_database()) \gexec
