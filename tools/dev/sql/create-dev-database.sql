-- PC Sentinel : base PostgreSQL de développement du serveur local.
-- Script idempotent, partagé par l'installation Windows locale et le conteneur Docker.
-- Les mots de passe sont lus dans l'environnement (\getenv) : ils n'apparaissent ni dans ce
-- fichier ni sur la ligne de commande.
\set ON_ERROR_STOP on

\getenv owner_password PC_SENTINEL_DB_OWNER_PASSWORD
\getenv app_password PC_SENTINEL_DB_APP_PASSWORD
\if :{?owner_password}
\else
  \echo 'Variable PC_SENTINEL_DB_OWNER_PASSWORD absente.'
  \quit 3
\endif
\if :{?app_password}
\else
  \echo 'Variable PC_SENTINEL_DB_APP_PASSWORD absente.'
  \quit 3
\endif

-- Propriétaire du schéma, utilisé pour les migrations.
SELECT NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pc_sentinel_owner') AS create_owner \gset
\if :create_owner
  CREATE ROLE pc_sentinel_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD :'owner_password';
\else
  ALTER ROLE pc_sentinel_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD :'owner_password';
\endif

-- Compte applicatif, sans propriété d'objets : soumis aux futures politiques par entreprise.
SELECT NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pc_sentinel_app') AS create_app \gset
\if :create_app
  CREATE ROLE pc_sentinel_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'app_password';
\else
  ALTER ROLE pc_sentinel_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'app_password';
\endif

-- Base en UTF-8 avec le fournisseur de locale « builtin » : comportement identique sous Windows et Linux.
SELECT NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'pc_sentinel_dev') AS create_db \gset
\if :create_db
  CREATE DATABASE pc_sentinel_dev
    WITH OWNER pc_sentinel_owner
    TEMPLATE template0
    ENCODING 'UTF8'
    LOCALE_PROVIDER 'builtin'
    BUILTIN_LOCALE 'C.UTF-8'
    LC_COLLATE 'C'
    LC_CTYPE 'C';
\endif

REVOKE ALL ON DATABASE pc_sentinel_dev FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE pc_sentinel_dev TO pc_sentinel_owner, pc_sentinel_app;

\connect pc_sentinel_dev
-- Aucune création d'objets dans le schéma public : les migrations créeront des schémas dédiés.
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
ALTER SCHEMA public OWNER TO pc_sentinel_owner;

\echo 'Base pc_sentinel_dev prête.'
