-- PC Sentinel · serveur local · migration 0001 : tranche minimale (ADR 0011).
-- Dictionnaire 2.12 révisé : tables, clés composites (org_id, id), références et index du modèle physique.
-- Exécutée par pc_sentinel_owner dans le schéma courant (search_path fixé par l'outil de migration).

CREATE TABLE organisation (
    id uuid PRIMARY KEY,
    nom text NOT NULL CHECK (length(nom) BETWEEN 1 AND 160),
    statut text NOT NULL CHECK (statut IN ('active', 'archived')),
    cree_le timestamptz NOT NULL,
    archive_le timestamptz
);
CREATE INDEX ix_organisation_statut ON organisation (statut);

CREATE TABLE serveur (
    id uuid PRIMARY KEY,
    version text NOT NULL CHECK (length(version) BETWEEN 1 AND 30),
    mode text NOT NULL CHECK (mode IN ('windows', 'linux')),
    installe_le timestamptz NOT NULL,
    statut text NOT NULL CHECK (statut IN ('active', 'retired'))
);

CREATE TABLE site (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    serveur_id uuid NOT NULL REFERENCES serveur (id) ON DELETE RESTRICT,
    prefixe text NOT NULL CHECK (prefixe ~ '^[A-Z0-9]{2,8}$'),
    nom text NOT NULL CHECK (length(nom) BETWEEN 1 AND 160),
    fuseau text NOT NULL CHECK (length(fuseau) BETWEEN 1 AND 64),
    latitude double precision CHECK (latitude BETWEEN -90 AND 90),
    longitude double precision CHECK (longitude BETWEEN -180 AND 180),
    archive_le timestamptz,
    revision bigint NOT NULL DEFAULT 1 CHECK (revision >= 1),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, prefixe)
);
CREATE INDEX ix_site_serveur ON site (org_id, serveur_id);

CREATE TABLE groupe (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    site_id uuid NOT NULL,
    nom text NOT NULL CHECK (length(nom) BETWEEN 1 AND 160),
    archive_le timestamptz,
    revision bigint NOT NULL DEFAULT 1 CHECK (revision >= 1),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, site_id, nom),
    FOREIGN KEY (org_id, site_id) REFERENCES site (org_id, id) ON DELETE RESTRICT
);

CREATE TABLE bien (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    numero text NOT NULL CHECK (length(numero) BETWEEN 1 AND 60),
    nom text NOT NULL CHECK (length(nom) BETWEEN 1 AND 160),
    serie text CHECK (length(serie) BETWEEN 1 AND 120),
    statut text NOT NULL CHECK (statut IN ('active', 'retired')),
    revision bigint NOT NULL DEFAULT 1 CHECK (revision >= 1),
    retire_le timestamptz,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, numero)
);
CREATE INDEX ix_bien_nom ON bien (org_id, nom);
CREATE INDEX ix_bien_serie ON bien (org_id, serie);

CREATE TABLE invitation (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    groupe_id uuid NOT NULL,
    empreinte bytea NOT NULL CHECK (length(empreinte) = 32),
    expire_le timestamptz NOT NULL,
    consommee_le timestamptz,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, empreinte),
    FOREIGN KEY (org_id, groupe_id) REFERENCES groupe (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_invitation_expiration ON invitation (org_id, expire_le);

CREATE TABLE demande (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    invitation_id uuid NOT NULL,
    empreinte_cle bytea NOT NULL CHECK (length(empreinte_cle) = 32),
    cree_le timestamptz NOT NULL,
    statut text NOT NULL CHECK (statut IN ('completed', 'revoked')),
    cle_publique bytea NOT NULL CHECK (length(cle_publique) BETWEEN 32 AND 1024),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, invitation_id),
    FOREIGN KEY (org_id, invitation_id) REFERENCES invitation (org_id, id) ON DELETE RESTRICT
);

CREATE TABLE defi (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    demande_id uuid NOT NULL,
    empreinte_defi bytea NOT NULL CHECK (length(empreinte_defi) = 32),
    expire_le timestamptz NOT NULL,
    consomme_le timestamptz,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, empreinte_defi),
    FOREIGN KEY (org_id, demande_id) REFERENCES demande (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_defi_demande ON defi (org_id, demande_id, expire_le);

CREATE TABLE installation (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    bien_id uuid NOT NULL,
    demande_id uuid NOT NULL,
    serveur_id uuid NOT NULL REFERENCES serveur (id) ON DELETE RESTRICT,
    version text NOT NULL CHECK (length(version) BETWEEN 1 AND 30),
    statut text NOT NULL CHECK (statut IN ('active', 'revoked', 'retired')),
    installe_le timestamptz NOT NULL,
    retire_le timestamptz,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, demande_id),
    FOREIGN KEY (org_id, bien_id) REFERENCES bien (org_id, id) ON DELETE RESTRICT,
    FOREIGN KEY (org_id, demande_id) REFERENCES demande (org_id, id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_installation_bien_active ON installation (org_id, bien_id) WHERE statut = 'active';
CREATE INDEX ix_installation_serveur ON installation (org_id, serveur_id);

CREATE TABLE certificat (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    installation_id uuid NOT NULL,
    empreinte bytea NOT NULL CHECK (length(empreinte) = 32),
    debut timestamptz NOT NULL,
    expiration timestamptz NOT NULL,
    revoque_le timestamptz,
    pem text NOT NULL CHECK (length(pem) BETWEEN 1 AND 16384),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, empreinte),
    CHECK (expiration > debut),
    FOREIGN KEY (org_id, installation_id) REFERENCES installation (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_certificat_installation ON certificat (org_id, installation_id, expiration);

CREATE TABLE perimetre (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    nature text NOT NULL CHECK (nature IN ('organisation', 'site', 'groupe', 'installation')),
    cible_ref uuid NOT NULL,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, nature, cible_ref)
);

CREATE TABLE politique (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    perimetre_id uuid NOT NULL,
    version bigint NOT NULL CHECK (version >= 1),
    parametres jsonb NOT NULL CHECK (jsonb_typeof(parametres) = 'object'),
    active boolean NOT NULL,
    cree_le timestamptz NOT NULL,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, perimetre_id, version),
    FOREIGN KEY (org_id, perimetre_id) REFERENCES perimetre (org_id, id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_politique_active ON politique (org_id, perimetre_id) WHERE active;

CREATE TABLE application_politique (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    installation_id uuid NOT NULL,
    politique_id uuid NOT NULL,
    decision text NOT NULL CHECK (decision IN ('proposed', 'applied', 'rejected')),
    confirme_le timestamptz,
    PRIMARY KEY (org_id, installation_id, politique_id),
    FOREIGN KEY (org_id, installation_id) REFERENCES installation (org_id, id) ON DELETE RESTRICT,
    FOREIGN KEY (org_id, politique_id) REFERENCES politique (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_application_politique ON application_politique (org_id, politique_id, decision);

CREATE TABLE presence (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    installation_id uuid NOT NULL,
    derniere_vie timestamptz,
    etat text NOT NULL CHECK (etat IN ('online', 'offline', 'unknown')),
    seuil_secondes bigint NOT NULL CHECK (seuil_secondes BETWEEN 30 AND 86400),
    PRIMARY KEY (org_id, installation_id),
    FOREIGN KEY (org_id, installation_id) REFERENCES installation (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_presence_vie ON presence (org_id, derniere_vie);

CREATE TABLE reception (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    installation_id uuid NOT NULL,
    lot_ref uuid NOT NULL,
    sequence bigint NOT NULL CHECK (sequence >= 1),
    empreinte bytea NOT NULL CHECK (length(empreinte) = 32),
    recu_le timestamptz NOT NULL,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, installation_id, lot_ref),
    UNIQUE (org_id, installation_id, sequence),
    FOREIGN KEY (org_id, installation_id) REFERENCES installation (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_reception_recu ON reception (org_id, recu_le);

CREATE TABLE serie (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    installation_id uuid NOT NULL,
    indicateur text NOT NULL CHECK (length(indicateur) BETWEEN 1 AND 60),
    composant_ref text NOT NULL CHECK (length(composant_ref) BETWEEN 1 AND 100),
    unite text NOT NULL CHECK (length(unite) BETWEEN 1 AND 30),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, installation_id, indicateur, composant_ref),
    FOREIGN KEY (org_id, installation_id) REFERENCES installation (org_id, id) ON DELETE RESTRICT
);

-- Partitionnement journalier et conservation de 30 jours : reportés avec TimescaleDB (phase 5 complète).
CREATE TABLE observation (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    serie_id uuid NOT NULL,
    mesure_le timestamptz NOT NULL,
    lot_ref uuid NOT NULL,
    rang bigint NOT NULL CHECK (rang >= 0),
    recu_le timestamptz NOT NULL,
    valeur double precision,
    qualite text NOT NULL CHECK (qualite IN ('valid', 'unsupported', 'denied', 'error', 'disabled', 'stale', 'warming')),
    PRIMARY KEY (org_id, serie_id, mesure_le, lot_ref, rang),
    CHECK ((qualite = 'valid') = (valeur IS NOT NULL)),
    CHECK (valeur IS NULL OR valeur NOT IN ('NaN'::double precision, 'Infinity'::double precision, '-Infinity'::double precision)),
    FOREIGN KEY (org_id, serie_id) REFERENCES serie (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_observation_recu ON observation (org_id, recu_le);

CREATE TABLE inventaire (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    installation_id uuid NOT NULL,
    lot_ref uuid NOT NULL,
    releve_le timestamptz NOT NULL,
    couverture text NOT NULL CHECK (couverture IN ('complete', 'partial')),
    nom_hote text CHECK (length(nom_hote) BETWEEN 1 AND 63),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, installation_id, lot_ref),
    FOREIGN KEY (org_id, installation_id) REFERENCES installation (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_inventaire_releve ON inventaire (org_id, installation_id, releve_le);

CREATE TABLE composant (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    inventaire_id uuid NOT NULL,
    repere text NOT NULL CHECK (length(repere) BETWEEN 1 AND 200),
    type text NOT NULL CHECK (type IN ('system', 'cpu', 'memory', 'board', 'gpu', 'disk', 'volume')),
    modele text CHECK (length(modele) BETWEEN 1 AND 180),
    serie text CHECK (length(serie) BETWEEN 1 AND 120),
    qualite text NOT NULL CHECK (qualite IN ('normal', 'degraded', 'critical', 'unknown')),
    attributs jsonb NOT NULL CHECK (jsonb_typeof(attributs) = 'object'),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, inventaire_id, repere),
    FOREIGN KEY (org_id, inventaire_id) REFERENCES inventaire (org_id, id) ON DELETE RESTRICT
);

CREATE TABLE logiciel (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    inventaire_id uuid NOT NULL,
    nom text NOT NULL CHECK (length(nom) BETWEEN 1 AND 180),
    version text CHECK (length(version) BETWEEN 1 AND 120),
    portee text NOT NULL CHECK (portee IN ('machine', 'user')),
    categorie text NOT NULL CHECK (categorie IN ('software', 'service', 'driver')),
    PRIMARY KEY (org_id, id),
    FOREIGN KEY (org_id, inventaire_id) REFERENCES inventaire (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_logiciel_nom ON logiciel (org_id, inventaire_id, nom);

CREATE TABLE interface_reseau (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    inventaire_id uuid NOT NULL,
    repere text NOT NULL CHECK (length(repere) BETWEEN 1 AND 200),
    mac text CHECK (length(mac) BETWEEN 1 AND 32),
    adresses jsonb NOT NULL CHECK (jsonb_typeof(adresses) = 'array'),
    etat text NOT NULL CHECK (etat IN ('normal', 'degraded', 'critical', 'unknown')),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, inventaire_id, repere),
    FOREIGN KEY (org_id, inventaire_id) REFERENCES inventaire (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_interface_mac ON interface_reseau (org_id, mac);

CREATE TABLE audit_instance (
    id uuid PRIMARY KEY,
    date_action timestamptz NOT NULL,
    auteur_ref uuid,
    categorie text NOT NULL CHECK (length(categorie) BETWEEN 1 AND 60),
    action text NOT NULL CHECK (length(action) BETWEEN 1 AND 120),
    resultat text NOT NULL CHECK (length(resultat) BETWEEN 1 AND 240),
    correlation uuid NOT NULL
);
CREATE INDEX ix_audit_date ON audit_instance (date_action);
CREATE INDEX ix_audit_correlation ON audit_instance (correlation);
