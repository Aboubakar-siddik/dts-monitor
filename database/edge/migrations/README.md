# migrations

Migrations SQL versionnées de la base PostgreSQL 18 du serveur local (dictionnaire 2.12 révisé).

- Fichiers `NNNN_description.sql`, numérotés sans trou, appliqués dans l'ordre au démarrage du serveur
  (`src/node/apps/edge/src/database/migrator.ts`), chacun dans une transaction, sous le compte propriétaire
  `dts_monitor_owner`, dans le schéma configuré (`edge` par défaut), sous verrou consultatif.
- La table `version_schema` conserve le numéro, le nom et l'empreinte SHA-256 (fins de ligne normalisées) de chaque
  migration appliquée. Une migration modifiée après son application, ou une base plus récente que le serveur, arrête
  le démarrage.
- Une migration publiée n'est jamais modifiée : toute évolution ajoute un nouveau fichier.
- Le compte applicatif `dts_monitor_app` reçoit uniquement les droits de lecture et d'écriture sur les tables
  (aucun droit sur la structure ; lecture seule sur `version_schema`).
