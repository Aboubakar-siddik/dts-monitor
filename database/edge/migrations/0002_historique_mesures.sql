-- PC Sentinel · serveur local · migration 0002 : historique des mesures (ADR 0013, lot 5.3).
-- observation partitionnée par jour (UTC) ; agregat (dictionnaire 2.12) partitionnée par mois ; etat_traitement (S4).
-- Les partitions sont ensuite créées à l'avance et supprimées au-delà de la conservation par le serveur (rôle propriétaire).

-- 1. observation : conversion en table partitionnée, données existantes conservées.
ALTER TABLE observation RENAME TO observation_avant_0002;
ALTER TABLE observation_avant_0002 RENAME CONSTRAINT observation_pkey TO observation_avant_0002_pkey;
ALTER INDEX ix_observation_recu RENAME TO ix_observation_avant_0002_recu;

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
) PARTITION BY RANGE (mesure_le);
CREATE INDEX ix_observation_recu ON observation (org_id, recu_le);

DO $$
DECLARE
    jour date;
BEGIN
    FOR jour IN SELECT DISTINCT (mesure_le AT TIME ZONE 'UTC')::date FROM observation_avant_0002 LOOP
        EXECUTE format(
            'CREATE TABLE %I PARTITION OF observation FOR VALUES FROM (%L) TO (%L)',
            'observation_p' || to_char(jour, 'YYYYMMDD'),
            jour::text || ' 00:00:00+00',
            (jour + 1)::text || ' 00:00:00+00');
    END LOOP;
END $$;

INSERT INTO observation (org_id, serie_id, mesure_le, lot_ref, rang, recu_le, valeur, qualite)
SELECT org_id, serie_id, mesure_le, lot_ref, rang, recu_le, valeur, qualite FROM observation_avant_0002;
DROP TABLE observation_avant_0002;

-- 2. agregat : synthèse par série et intervalle UTC (3 600 s ou 86 400 s).
CREATE TABLE agregat (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    serie_id uuid NOT NULL,
    debut timestamptz NOT NULL,
    duree_s bigint NOT NULL CHECK (duree_s IN (3600, 86400)),
    minimum double precision,
    maximum double precision,
    somme double precision,
    valides bigint NOT NULL CHECK (valides >= 0),
    attendus bigint NOT NULL CHECK (attendus >= 0),
    revision bigint NOT NULL DEFAULT 1 CHECK (revision >= 1),
    PRIMARY KEY (org_id, serie_id, debut, duree_s),
    CHECK ((valides = 0) = (somme IS NULL)),
    CHECK ((valides = 0) = (minimum IS NULL) AND (valides = 0) = (maximum IS NULL)),
    FOREIGN KEY (org_id, serie_id) REFERENCES serie (org_id, id) ON DELETE RESTRICT
) PARTITION BY RANGE (debut);

-- 3. etat_traitement (S4) : repère du calcul des agrégats.
CREATE TABLE etat_traitement (
    org_id uuid NOT NULL REFERENCES organisation (id) ON DELETE RESTRICT,
    cle text NOT NULL CHECK (cle IN ('agregation')),
    valeur timestamptz NOT NULL,
    mis_a_jour_le timestamptz NOT NULL,
    PRIMARY KEY (org_id, cle)
);
