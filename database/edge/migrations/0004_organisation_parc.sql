-- DTS Monitor · serveur local · migration 0004 : organisation du parc (ADR 0016, lot 5.5).
-- Affectations historisées, étiquettes techniques, étiquettes QR, cycle de vie, historique du poste,
-- réenrôlement d'un poste existant et journal des agents inconnus.

-- 1. Organisations : révision pour le contrôle de version des modifications (O3).
ALTER TABLE organisation
    ADD COLUMN revision bigint NOT NULL DEFAULT 1 CHECK (revision >= 1);

-- 2. Cycle de vie du poste (O6) et nom personnalisé (O2). « retired » correspond au statut historique « retired ».
ALTER TABLE bien
    ADD COLUMN cycle text NOT NULL DEFAULT 'inService' CHECK (cycle IN ('inService', 'inStock', 'maintenance', 'retired')),
    ADD COLUMN maintenance_fin timestamptz,
    -- Nom d'usage choisi par l'administrateur (O2) : l'inventaire ne remplace plus le nom par le nom Windows.
    ADD COLUMN nom_personnalise boolean NOT NULL DEFAULT false;
UPDATE bien SET cycle = 'retired' WHERE statut = 'retired';
ALTER TABLE bien
    ADD CONSTRAINT ck_bien_cycle_statut CHECK ((cycle = 'retired') = (statut = 'retired')),
    ADD CONSTRAINT ck_bien_maintenance_fin CHECK (maintenance_fin IS NULL OR cycle = 'maintenance');
CREATE INDEX ix_bien_maintenance_fin ON bien (maintenance_fin) WHERE maintenance_fin IS NOT NULL;

-- 3. Affectations : au plus une affectation ouverte par poste ; une affectation close n'est jamais modifiée (O4).
--    Le responsable est un nom en texte libre (pas d'annuaire de personnes) ; l'auteur suit les acteurs des incidents.
CREATE TABLE affectation (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    bien_id uuid NOT NULL,
    groupe_id uuid NOT NULL,
    debut timestamptz NOT NULL,
    fin timestamptz,
    responsable text CHECK (length(responsable) BETWEEN 1 AND 120),
    auteur text NOT NULL CHECK (auteur IN ('server', 'localAdministrator', 'user')),
    auteur_ref uuid,
    motif text NOT NULL CHECK (length(motif) BETWEEN 1 AND 240),
    PRIMARY KEY (org_id, id),
    CHECK (fin IS NULL OR fin >= debut),
    CHECK ((auteur = 'user') = (auteur_ref IS NOT NULL)),
    FOREIGN KEY (org_id, bien_id) REFERENCES bien (org_id, id) ON DELETE RESTRICT,
    FOREIGN KEY (org_id, groupe_id) REFERENCES groupe (org_id, id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_affectation_ouverte ON affectation (org_id, bien_id) WHERE fin IS NULL;
CREATE INDEX ix_affectation_groupe ON affectation (org_id, groupe_id, debut);
CREATE INDEX ix_affectation_bien ON affectation (org_id, bien_id, debut);

-- Reprise : chaque poste existant reçoit une affectation ouverte vers le groupe de son premier code d'enrôlement,
-- datée de sa première installation.
INSERT INTO affectation (org_id, id, bien_id, groupe_id, debut, auteur, motif)
SELECT DISTINCT ON (i.org_id, i.bien_id)
       i.org_id, gen_random_uuid(), i.bien_id, inv.groupe_id, i.installe_le, 'server', 'Enrôlement'
FROM installation i
JOIN demande d ON d.org_id = i.org_id AND d.id = i.demande_id
JOIN invitation inv ON inv.org_id = d.org_id AND inv.id = d.invitation_id
ORDER BY i.org_id, i.bien_id, i.installe_le;

-- 4. Étiquettes techniques (O5) : libellés normalisés par le serveur (minuscules, sans espace).
CREATE TABLE tag_bien (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    bien_id uuid NOT NULL,
    libelle text NOT NULL CHECK (length(libelle) BETWEEN 2 AND 40 AND libelle = lower(libelle) AND libelle !~ '\s'),
    PRIMARY KEY (org_id, bien_id, libelle),
    FOREIGN KEY (org_id, bien_id) REFERENCES bien (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_tag_bien_libelle ON tag_bien (org_id, libelle);

-- 5. Étiquettes QR (O7) : référence opaque aléatoire (80 bits, base 32 de Crockford), une seule active par poste.
CREATE TABLE etiquette (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    bien_id uuid NOT NULL,
    reference text NOT NULL CHECK (reference ~ '^DTSM-[0-9A-HJKMNP-TV-Z]{16}$'),
    emise_le timestamptz NOT NULL,
    revoquee_le timestamptz,
    PRIMARY KEY (org_id, id),
    UNIQUE (reference),
    CHECK (revoquee_le IS NULL OR revoquee_le >= emise_le),
    FOREIGN KEY (org_id, bien_id) REFERENCES bien (org_id, id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_etiquette_active ON etiquette (org_id, bien_id) WHERE revoquee_le IS NULL;

-- 6. Historique du poste hors affectations (O2, O6, O7) : renommage, cycle de vie, étiquette QR, enregistrement.
CREATE TABLE evenement_bien (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    id uuid NOT NULL,
    bien_id uuid NOT NULL,
    date_action timestamptz NOT NULL,
    nature text NOT NULL CHECK (nature IN ('registered', 'renamed', 'lifecycle', 'labelIssued', 'labelReplaced', 'reenrolled')),
    detail jsonb NOT NULL CHECK (jsonb_typeof(detail) = 'object'),
    motif text CHECK (length(motif) BETWEEN 1 AND 240),
    auteur text NOT NULL CHECK (auteur IN ('server', 'localAdministrator', 'user')),
    auteur_ref uuid,
    PRIMARY KEY (org_id, id),
    CHECK ((auteur = 'user') = (auteur_ref IS NOT NULL)),
    FOREIGN KEY (org_id, bien_id) REFERENCES bien (org_id, id) ON DELETE RESTRICT
);
CREATE INDEX ix_evenement_bien ON evenement_bien (org_id, bien_id, date_action);

-- 7. Code d'enrôlement visant un poste existant (O9).
ALTER TABLE invitation
    ADD COLUMN bien_cible uuid,
    ADD CONSTRAINT fk_invitation_bien_cible FOREIGN KEY (org_id, bien_cible) REFERENCES bien (org_id, id) ON DELETE RESTRICT;

-- 8. Agents inconnus (O10) : tentatives refusées, regroupées par nature, motif, adresse et nom annoncé.
--    Journal propre à l'instance : l'organisation d'un agent inconnu n'est pas établie. Aucun secret n'y figure.
CREATE TABLE refus (
    id uuid PRIMARY KEY,
    nature text NOT NULL CHECK (nature IN ('enrollment', 'connection')),
    motif text NOT NULL CHECK (motif IN (
        'codeUnknown', 'codeExpired', 'codeUsed', 'tooManyAttempts', 'invalidRequest',
        'unknownAuthority', 'certificateRevoked', 'certificateExpired', 'assetRetired')),
    adresse inet NOT NULL,
    machine text CHECK (length(machine) BETWEEN 1 AND 64),
    premier_le timestamptz NOT NULL,
    dernier_le timestamptz NOT NULL,
    nombre bigint NOT NULL CHECK (nombre >= 1),
    CHECK (dernier_le >= premier_le)
);
CREATE UNIQUE INDEX ux_refus_cle ON refus (nature, motif, adresse, coalesce(machine, ''));
CREATE INDEX ix_refus_dernier ON refus (dernier_le);

-- 9. Recherches sans organisation présupposée (O1) : l'agent est identifié par son certificat, un code d'enrôlement
--    et une demande de reprise par leur empreinte ou leur identifiant, avant que l'organisation ne soit connue.
CREATE INDEX ix_certificat_empreinte ON certificat (empreinte);
CREATE INDEX ix_invitation_empreinte ON invitation (empreinte);
CREATE INDEX ix_demande_id ON demande (id);
