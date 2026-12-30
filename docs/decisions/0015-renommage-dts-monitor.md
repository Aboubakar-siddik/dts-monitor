# ADR 0015 — Renommage du produit en « DTS Monitor »

- **Statut :** acceptée (30/12/2026)
- **Décideur :** porteur du projet
- **Remplace :** le nom provisoire « PC Sentinel » (cahier des charges, § 2)

## Contexte

Le nom « PC Sentinel » était provisoire. Le porteur du projet a retenu le nom commercial **DTS Monitor** et fourni un
logo (`assets/brand/dts-monitor-logo.png`). Deux portées étaient possibles : nom visible seulement, ou renommage complet
des identifiants techniques. Le **renommage complet** a été choisi, en connaissance de ses conséquences sur les postes
déjà installés.

## Décision

| Ancien | Nouveau | Exemples |
|---|---|---|
| `PcSentinel` | `DtsMonitor` | espaces de noms .NET, projets, `DtsMonitor.slnx`, services `DtsMonitorAgent` / `DtsMonitorEdge`, dossiers d’installation |
| `PC Sentinel` | `DTS Monitor` | titres des fenêtres, installateurs, menu Démarrer, documentation |
| `pc-sentinel` | `dts-monitor` | paquets npm `@dts-monitor/*`, contrat `dts-monitor.openapi.json`, icônes |
| `pc_sentinel` / `PC_SENTINEL` | `dts_monitor` / `DTS_MONITOR` | base et rôles PostgreSQL, variables d’environnement |
| `PCS` | `DTS` | préfixe du site par défaut (`DTS-PC-0001`), preuve de reprise `DTS-ENROLLMENT-RESUME-V1` |

- Logo : icône multi-tailles (16 à 256 px) et image 64 px dans l’agent et le gestionnaire du serveur, logo source et
  aperçus dans `assets/brand/`.
- Les **UpgradeCode** des deux installateurs sont conservés : l’installateur DTS Monitor remplace automatiquement
  l’installation PC Sentinel (mise à niveau majeure), ce qui retire les anciens services et fichiers programmes.
- Versions : agent **0.4.14**, serveur **0.5.5**.
- Les notes de tâche 5.2 et 5.3 gardent les numéros de parc réels de l’époque (`PCS-PC-0001`, `PCS-PC-0002`) : ce sont
  des comptes rendus d’essais. Les PDF et images de la phase 2 sont des rendus figés : leur nom de fichier change,
  leur contenu affiche encore l’ancien nom.

## Conséquences

- **Réinstallation et réenrôlement** de tous les postes : nouveaux services, nouveaux dossiers de données, nouvelle
  autorité de certification du serveur, nouvelle base `dts_monitor`. Les données PC Sentinel ne sont pas migrées ;
  les anciens dossiers de données (`C:\ProgramData\PcSentinel`) restent sur disque et peuvent être supprimés à la main.
- Le protocole d’enrôlement change (préfixe de preuve) : un agent PC Sentinel ne peut pas s’enrôler sur un serveur
  DTS Monitor, et inversement.
- Développement : le conteneur Docker est recréé sous `dts-monitor-postgres-dev` (l’ancien conteneur est arrêté, son
  volume conservé). La base PostgreSQL locale de développement garde provisoirement ses anciens noms, déclarés dans
  le fichier `.env` non versionné (`DTS_MONITOR_DB_NAME`, `DTS_MONITOR_DB_OWNER_USER`, `DTS_MONITOR_DB_APP_USER`) ;
  elle sera recréée sous `dts_monitor_dev` avec `tools/dev/Initialize-LocalDatabase.ps1` lors d’une prochaine session.
- Dépôt GitHub : `aboubakar-siddik/dts-monitor` (remplace le nom `pc-sentinel` prévu par l’ADR 0003).
