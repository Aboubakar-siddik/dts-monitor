-- DTS Monitor : base PostgreSQL de développement du serveur local.
-- Script idempotent, partagé par l'installation Windows locale et le conteneur Docker.
-- Les mots de passe sont lus dans l'environnement (\getenv) : ils n'apparaissent ni dans ce
-- fichier ni sur la ligne de commande.
\set ON_ERROR_STOP on

\getenv owner_password DTS_MONITOR_DB_OWNER_PASSWORD
\getenv app_password DTS_MONITOR_DB_APP_PASSWORD
\if :{?owner_password}
\else
  \echo 'Variable DTS_MONITOR_DB_OWNER_PASSWORD absente.'
  \quit 3
\endif
\if :{?app_password}
\else
  \echo 'Variable DTS_MONITOR_DB_APP_PASSWORD absente.'
  \quit 3
\endif

-- Propriétaire du schéma, utilisé pour les migrations.
SELECT NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'dts_monitor_owner') AS create_owner \gset
\if :create_owner
  CREATE ROLE dts_monitor_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD :'owner_password';
\else
  ALTER ROLE dts_monitor_owner LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD :'owner_password';
\endif

-- Compte applicatif, sans propriété d'objets : soumis aux futures politiques par entreprise.
SELECT NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'dts_monitor_app') AS create_app \gset
\if :create_app
  CREATE ROLE dts_monitor_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'app_password';
\else
  ALTER ROLE dts_monitor_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'app_password';
\endif

-- Base en UTF-8 avec le fournisseur de locale « builtin » : comportement identique sous Windows et Linux.
SELECT NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'dts_monitor_dev') AS create_db \gset
\if :create_db
  CREATE DATABASE dts_monitor_dev
    WITH OWNER dts_monitor_owner
    TEMPLATE template0
    ENCODING 'UTF8'
    LOCALE_PROVIDER 'builtin'
    BUILTIN_LOCALE 'C.UTF-8'
    LC_COLLATE 'C'
    LC_CTYPE 'C';
\endif

REVOKE ALL ON DATABASE dts_monitor_dev FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE dts_monitor_dev TO dts_monitor_owner, dts_monitor_app;

\connect dts_monitor_dev
-- Aucune création d'objets dans le schéma public : les migrations créeront des schémas dédiés.
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
ALTER SCHEMA public OWNER TO dts_monitor_owner;

\echo 'Base dts_monitor_dev prête.'
