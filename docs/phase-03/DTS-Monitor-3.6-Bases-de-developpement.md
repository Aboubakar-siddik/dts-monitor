# DTS Monitor · 3.6 — Bases de données de développement

**Version 0.1 · Réalisée le 18/12/2026, à valider.** Aucune table métier n’est créée : les migrations arriveront en phase 5.

## 1. Deux bases identiques

| Environnement | Rôle | Serveur | Adresse |
|---|---|---|---|
| PostgreSQL installé sur le poste | Reproduit la distribution Windows native | 18.6 (service `postgresql-x64-18`) | `127.0.0.1:5432`, base `dts_monitor_dev` |
| Conteneur Docker `dts-monitor-postgres-dev` | Reproduit la distribution Linux | 18.7, image `postgres:18.7-trixie` | `127.0.0.1:15432`, base `dts_monitor_dev` |

Les deux bases sont créées par le même script idempotent, `tools/dev/sql/create-dev-database.sql` :

- encodage UTF-8 et fournisseur de locale `builtin` (`C.UTF-8`) : tri et comparaisons identiques sous Windows et Linux ;
- `dts_monitor_owner` : propriétaire de la base et du schéma, destiné aux migrations ;
- `dts_monitor_app` : compte applicatif sans propriété ni privilège étendu (`NOBYPASSRLS`), soumis aux futures politiques de séparation par entreprise ;
- accès à la base retiré à `PUBLIC`, création d’objets interdite dans le schéma `public`.

Aucune autre base ni aucun autre rôle du PostgreSQL local n’a été modifié. Le mot de passe administrateur `postgres` a été saisi par le porteur du projet dans une invite masquée ; il n’a été ni affiché ni enregistré.

## 2. Secrets locaux

Le fichier `.env` à la racine contient trois mots de passe aléatoires de 32 caractères et les ports. Il est exclu de Git (vérifié) et son accès est limité au compte Windows du développeur. Le modèle versionné est `.env.example`, sans valeur réelle.

## 3. Vérifications

`tools/dev/Test-DevDatabase.ps1` réalise quatre contrôles :

| Contrôle | Local (5432) | Docker (15432) |
|---|---|---|
| Connexion du compte applicatif | Réussi | Réussi |
| Propriété de la base par `dts_monitor_owner` | Réussi | Réussi |
| Création de table refusée au compte applicatif | Réussi | Réussi |
| Aucun privilège étendu pour le compte applicatif | Réussi | Réussi |

Relance du script de création dans le conteneur : succès, aucune base en double (mise à jour des rôles uniquement).

## 4. Constats et limites

- **Port 55432 refusé :** les ports 55428 à 55527 sont réservés par Windows (Hyper-V) sur ce poste. Le port 15432 est utilisé à la place. Ces plages peuvent changer après un redémarrage ; en cas de conflit, modifier `DTS_MONITOR_DB_DOCKER_PORT` dans `.env`.
- **PostgreSQL local exposé sur le réseau :** le service existant écoute sur toutes les interfaces (`0.0.0.0` et `::`, port 5432). Réglage antérieur au projet, non modifié. Vérifier le pare-feu Windows et `pg_hba.conf`, surtout sur un réseau public.
- **Versions mineures :** le poste est en 18.6, le conteneur en 18.7. Une mise à jour du PostgreSQL local vers 18.7 est recommandée pour les correctifs.
- **Encodage des scripts :** les scripts PowerShell sont enregistrés en UTF-8 avec BOM, indispensable à l’affichage correct des accents dans Windows PowerShell 5.1.
- Le conteneur redémarre automatiquement avec Docker Desktop (`restart: unless-stopped`). Arrêt : `docker compose -f compose.dev.yaml stop`.

## 5. Commandes utiles

```powershell
# Recréer ou mettre à jour la base locale (invite masquée pour le mot de passe postgres)
.\tools\dev\Initialize-LocalDatabase.ps1

# Démarrer la base Docker
docker compose -f compose.dev.yaml up -d

# Vérifier une base
.\tools\dev\Test-DevDatabase.ps1 -Port 5432
.\tools\dev\Test-DevDatabase.ps1 -Port 15432
```
