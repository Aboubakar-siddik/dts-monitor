-- DTS Monitor · serveur local · migration 0003 : présence, veille et alertes (ADR 0014, lot 5.4).
-- Les règles par défaut sont insérées par le serveur après la création du contexte (organisation, périmètre).

-- 1. Présence : veille ou arrêt annoncés par le poste (P2).
ALTER TABLE presence
    ADD COLUMN annonce text CHECK (annonce IN ('suspend', 'shutdown')),
    ADD COLUMN annonce_le timestamptz,
    ADD CONSTRAINT ck_presence_annonce CHECK ((annonce IS NULL) = (annonce_le IS NULL));

-- 2. Règles d'alerte versionnées (P3, P4).
CREATE TABLE regle (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    code text NOT NULL CHECK (code ~ '^[a-z][a-z0-9.]{2,63}$'),
    version bigint NOT NULL CHECK (version >= 1),
    perimetre_id uuid NOT NULL,
    indicateur text NOT NULL CHECK (indicateur IN ('cpu.usage', 'memory.used', 'volume.free', 'temperature', 'smart', 'contact')),
    parametres jsonb NOT NULL CHECK (jsonb_typeof(parametres) = 'object'),
    active boolean NOT NULL,
    cree_le timestamptz NOT NULL,
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, code, version),
    FOREIGN KEY (org_id, perimetre_id) REFERENCES perimetre (org_id, id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_regle_active ON regle (org_id, code) WHERE active;

-- 3. Incidents (P5).
CREATE TABLE incident (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    bien_id uuid NOT NULL,
    regle_id uuid NOT NULL,
    code_regle text NOT NULL CHECK (code_regle ~ '^[a-z][a-z0-9.]{2,63}$'),
    composant_ref text NOT NULL CHECK (length(composant_ref) BETWEEN 1 AND 100),
    ouvert_le timestamptz NOT NULL,
    clos_le timestamptz,
    etat text NOT NULL CHECK (etat IN ('open', 'acknowledged', 'resolved', 'closed')),
    gravite text NOT NULL CHECK (gravite IN ('warning', 'critical')),
    revision bigint NOT NULL CHECK (revision >= 1),
    PRIMARY KEY (org_id, id),
    CHECK ((etat = 'closed') = (clos_le IS NOT NULL)),
    CHECK (clos_le IS NULL OR clos_le >= ouvert_le),
    FOREIGN KEY (org_id, bien_id) REFERENCES bien (org_id, id) ON DELETE RESTRICT,
    FOREIGN KEY (org_id, regle_id) REFERENCES regle (org_id, id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_incident_ouvert ON incident (org_id, bien_id, code_regle, composant_ref) WHERE clos_le IS NULL;
CREATE INDEX ix_incident_etat ON incident (org_id, etat, ouvert_le);

-- 4. Transitions des incidents.
CREATE TABLE transition (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    incident_id uuid NOT NULL,
    revision bigint NOT NULL CHECK (revision >= 1),
    date_action timestamptz NOT NULL,
    etat text NOT NULL CHECK (etat IN ('open', 'acknowledged', 'resolved', 'closed')),
    acteur text NOT NULL CHECK (acteur IN ('server', 'localAdministrator', 'user')),
    acteur_ref uuid,
    commentaire text CHECK (length(commentaire) BETWEEN 1 AND 500),
    PRIMARY KEY (org_id, id),
    UNIQUE (org_id, incident_id, revision),
    CHECK ((acteur = 'user') = (acteur_ref IS NOT NULL)),
    FOREIGN KEY (org_id, incident_id) REFERENCES incident (org_id, id) ON DELETE RESTRICT
);

-- 5. Repère de l'évaluation des règles (dernier passage, période de réobservation).
ALTER TABLE etat_traitement DROP CONSTRAINT etat_traitement_cle_check;
ALTER TABLE etat_traitement ADD CONSTRAINT etat_traitement_cle_check CHECK (cle IN ('agregation', 'evaluation'));
