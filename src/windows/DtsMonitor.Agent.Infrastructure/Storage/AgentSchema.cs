namespace DtsMonitor.Agent.Infrastructure.Storage;

/// <summary>
/// Migrations du schéma SQLite du poste (dictionnaire 2.12 révisé par D1, D2 puis ADR 0009). Une migration publiée n'est
/// jamais modifiée : toute évolution ajoute une nouvelle entrée.
/// </summary>
internal static class AgentSchema
{
    /// <summary>Migrations, la première correspondant à la version 1.</summary>
    public static readonly IReadOnlyList<string> Migrations =
    [
        """
        CREATE TABLE installation (
            id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 36),
            org_ref TEXT NOT NULL CHECK (length(org_ref) = 36),
            edge_ref TEXT NOT NULL CHECK (length(edge_ref) = 36),
            bien_ref TEXT NOT NULL CHECK (length(bien_ref) = 36),
            adresse TEXT NOT NULL CHECK (length(adresse) BETWEEN 1 AND 2048),
            cle_ref TEXT NOT NULL CHECK (length(cle_ref) BETWEEN 1 AND 256),
            statut TEXT NOT NULL CHECK (statut IN ('active', 'revoked', 'retired')),
            cree_le INTEGER NOT NULL
        ) STRICT;
        CREATE UNIQUE INDEX ux_installation_active ON installation (statut) WHERE statut = 'active';

        CREATE TABLE demande (
            id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 36),
            destination TEXT NOT NULL CHECK (length(destination) BETWEEN 1 AND 2048),
            cle_ref TEXT NOT NULL CHECK (length(cle_ref) BETWEEN 1 AND 256),
            statut TEXT NOT NULL CHECK (statut IN ('pending', 'completed', 'abandoned')),
            cree_le INTEGER NOT NULL,
            installation_id TEXT REFERENCES installation (id) ON DELETE RESTRICT
        ) STRICT;
        CREATE INDEX ix_demande_statut ON demande (statut, cree_le);

        CREATE TABLE politique (
            installation_id TEXT NOT NULL REFERENCES installation (id) ON DELETE RESTRICT,
            version INTEGER NOT NULL CHECK (version >= 1),
            parametres TEXT NOT NULL CHECK (json_valid(parametres)),
            appliquee_le INTEGER NOT NULL,
            active INTEGER NOT NULL CHECK (active IN (0, 1)),
            PRIMARY KEY (installation_id, version)
        ) STRICT;
        CREATE UNIQUE INDEX ux_politique_active ON politique (installation_id) WHERE active = 1;

        CREATE TABLE lot (
            id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 36),
            installation_id TEXT NOT NULL REFERENCES installation (id) ON DELETE RESTRICT,
            sequence INTEGER NOT NULL CHECK (sequence >= 1),
            mesure_le INTEGER NOT NULL,
            contenu BLOB NOT NULL,
            empreinte BLOB NOT NULL CHECK (length(empreinte) = 32),
            etat TEXT NOT NULL CHECK (etat IN ('pending', 'quarantined', 'unreadable')),
            reprise_le INTEGER,
            essais INTEGER NOT NULL DEFAULT 0 CHECK (essais >= 0)
        ) STRICT;
        CREATE UNIQUE INDEX ux_lot_sequence ON lot (installation_id, sequence);
        CREATE INDEX ix_lot_etat ON lot (etat, reprise_le);

        CREATE TABLE livraison (
            installation_id TEXT NOT NULL PRIMARY KEY REFERENCES installation (id) ON DELETE RESTRICT,
            confirme_le INTEGER,
            seq_continue INTEGER NOT NULL CHECK (seq_continue >= 0),
            seq_attribuee INTEGER NOT NULL CHECK (seq_attribuee >= seq_continue),
            manque_depuis INTEGER,
            etat TEXT NOT NULL CHECK (etat IN ('clear', 'pending', 'blocked'))
        ) STRICT;

        CREATE TABLE etat_serie (
            installation_id TEXT NOT NULL REFERENCES installation (id) ON DELETE RESTRICT,
            serie TEXT NOT NULL CHECK (length(serie) BETWEEN 1 AND 200),
            mesure_le INTEGER NOT NULL,
            valeur REAL,
            unite TEXT NOT NULL,
            qualite TEXT NOT NULL CHECK (qualite IN ('valid', 'unsupported', 'denied', 'error', 'disabled', 'stale', 'warming')),
            PRIMARY KEY (installation_id, serie),
            CHECK ((qualite = 'valid') = (valeur IS NOT NULL))
        ) STRICT;

        CREATE TABLE inventaire_envoye (
            installation_id TEXT NOT NULL PRIMARY KEY REFERENCES installation (id) ON DELETE RESTRICT,
            empreinte TEXT NOT NULL CHECK (length(empreinte) BETWEEN 1 AND 128),
            mis_en_file_le INTEGER NOT NULL
        ) STRICT;
        """,
        """
        ALTER TABLE installation ADD COLUMN empreinte_serveur TEXT CHECK (empreinte_serveur IS NULL OR (length(empreinte_serveur) = 64 AND empreinte_serveur NOT GLOB '*[^0-9A-F]*'));
        ALTER TABLE installation ADD COLUMN certificat TEXT CHECK (certificat IS NULL OR length(certificat) BETWEEN 1 AND 32768);
        ALTER TABLE installation ADD COLUMN certificat_expire_le INTEGER;
        ALTER TABLE demande ADD COLUMN empreinte_serveur TEXT CHECK (empreinte_serveur IS NULL OR (length(empreinte_serveur) = 64 AND empreinte_serveur NOT GLOB '*[^0-9A-F]*'));
        """,
    ];
}
