# D1–D2 · File durable de l’agent : séquence attribuée et dernier inventaire

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

La tâche 4.6 (`docs/phase-04/DTS-Monitor-4.6-File-durable.md`) met en œuvre la base SQLite du poste décrite par le dictionnaire 2.12. Deux informations nécessaires n’y avaient pas de place :

1. Les lots confirmés sont retirés de la file. Sans compteur persistant, la séquence suivante serait recalculée à partir des lots restants et pourrait réutiliser un numéro déjà reçu par le serveur.
2. Le planificateur (4.5) n’envoie l’inventaire que s’il a changé ou si l’intervalle est écoulé. Sans mémoire durable, chaque redémarrage renverrait un inventaire inchangé.

## Décision

| Réf. | Décision |
|---|---|
| D1 | Colonne `Agent.livraison.seq_attribuee` (entier, obligatoire) : dernière séquence attribuée ; elle ne recule jamais. |
| D2 | Table `Agent.inventaire_envoye` (`installation_id` clé et référence à `Agent.installation`, `empreinte`, `mis_en_file_le`). |

Paramètres retenus pour la file :

| Sujet | Choix |
|---|---|
| Emplacement | `%ProgramData%\DtsMonitor\Agent\agent.db` ; dossier réservé à SYSTEM, aux Administrateurs et au compte du service, héritage coupé. |
| Robustesse | Journal WAL, `synchronous=FULL`, clés étrangères actives, tables `STRICT`, version du schéma dans `user_version`, base plus récente refusée. |
| Protection (A4) | Contenu des lots chiffré par DPAPI (compte du service, entropie propre à l’application) par appel direct de l’API Windows ; empreinte SHA-256 vérifiée à la lecture ; lot altéré isolé et signalé. |
| Quotas | 5 000 lots et 64 Mio de contenu ; alerte à 80 % ; au-delà, refus explicite des nouveaux lots, aucune suppression automatique. |
| Retrait | Uniquement après confirmation du serveur (lot accepté ou déjà reçu) ; lots refusés ou en conflit isolés. |

Domaines fermés figés : `lot.etat` ∈ {`pending`, `quarantined`, `unreadable`} ; `livraison.etat` ∈ {`clear`, `pending`, `blocked`} ; `etat_serie.qualite` ∈ codes de qualité du contrat ; `installation.statut` ∈ {`active`, `revoked`, `retired`} et `demande.statut` ∈ {`pending`, `completed`, `abandoned`}, à confirmer en tâche 4.8.

## Conséquences

Le poste compte 7 tables (dictionnaire : 91 tables, 630 colonnes, 162 références). Dépendance ajoutée à la couche Infrastructure seulement : `Microsoft.Data.Sqlite` 10.0.16 (MIT), avec SQLitePCLRaw 2.1.14 (Apache-2.0) et le moteur SQLite (domaine public).
