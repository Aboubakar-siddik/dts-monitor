# edge

Serveur local DTS Monitor (NestJS 12, Node 26, PostgreSQL 18) — **tranche minimale de la phase 5**
(conception `docs/phase-05/DTS-Monitor-5.0-Conception-serveur-local-minimal.md`, ADR 0011).

## Rôle

- **Point d'accès des agents** — HTTPS, toutes les interfaces, port 8443 : enrôlement (code à usage unique, défi et
  preuve de reprise) puis opérations mTLS de l'agent (signe de vie, politique, résultat de politique, lots,
  renouvellement du certificat), conformes au contrat `contracts/openapi/dts-monitor.openapi.json` (0.4.0).
- **API d'administration locale** — HTTP sur 127.0.0.1:8444 uniquement, jeton Bearer lu dans le fichier
  `admin-token` du dossier de données ; utilisée par le gestionnaire graphique du serveur.
- **Autorité de certification locale** (ECDSA P-256, 10 ans) créée au premier démarrage dans `<données>/pki` ;
  l'empreinte SHA-256 de l'autorité est celle que l'on saisit sur les agents.

## Configuration

Fichier `edge-config.json` du dossier de données (par défaut `%ProgramData%\DtsMonitor\Edge` sous Windows,
`/var/lib/dts-monitor/edge` sous Linux), remplaçable par les variables d'environnement :

| Variable | Défaut |
|---|---|
| `DTS_MONITOR_EDGE_DATA_DIR` | dossier ci-dessus |
| `DTS_MONITOR_DB_HOST`, `DTS_MONITOR_DB_PORT`, `DTS_MONITOR_DB_NAME`, `DTS_MONITOR_DB_SCHEMA` | `127.0.0.1`, `5432`, (obligatoire), `edge` |
| `DTS_MONITOR_DB_OWNER_USER`, `DTS_MONITOR_DB_OWNER_PASSWORD` | `dts_monitor_owner`, (obligatoire) |
| `DTS_MONITOR_DB_APP_USER`, `DTS_MONITOR_DB_APP_PASSWORD` | `dts_monitor_app`, (obligatoire) |
| `DTS_MONITOR_EDGE_AGENT_HOST`, `DTS_MONITOR_EDGE_AGENT_PORT` | `0.0.0.0`, `8443` |
| `DTS_MONITOR_EDGE_ADMIN_PORT` | `8444` |

## API d'administration locale (hors contrat public)

| Méthode | Chemin | Effet |
|---|---|---|
| GET | `/admin/v1/status` | État, adresses, empreinte de l'autorité, base, compteurs |
| POST | `/admin/v1/invitations` | Code d'enrôlement (15 min, usage unique) ; corps `{ "groupId"?: uuid }` |
| GET | `/admin/v1/installations` | Postes enrôlés : numéro, nom, état (en ligne, hors ligne, révoqué), version, échéances |
| GET | `/admin/v1/installations/{id}` | Fiche : dernier inventaire, dernière valeur de chaque mesure |
| POST | `/admin/v1/installations/{id}/revocations` | Révocation ; corps `{ "reason": "…" }` |

Depuis le lot 5.5 (ADR 0016), l'en-tête `X-Organization-Id` choisit l'organisation (organisation principale du
serveur par défaut) ; les modifications de ressources versionnées exigent `If-Match: "révision"` (ETag renvoyé). Le
code d'enrôlement accepte `{ "groupId"?: uuid, "assetId"?: uuid }` (réenrôlement d'un poste existant).

| Méthode | Chemin | Rôle (schémas du contrat 0.6.0) |
|---|---|---|
| GET, POST | `/admin/v1/organizations` | Organisations (`OrganizationPage`, `OrganizationInput` → `Organization`) |
| PUT, DELETE | `/admin/v1/organizations/{id}` | Renommage ; suppression d'une organisation jamais utilisée |
| POST | `/admin/v1/organizations/{id}/archive`, `…/restore` | Archivage (sites archivés au préalable), restauration |
| GET | `/admin/v1/locations?includeArchived=` | Sites et groupes (`LocationPage`) |
| POST, PUT, DELETE | `/admin/v1/sites`, `/admin/v1/sites/{id}` | `SiteInput` ; préfixe figé dès qu'un numéro est émis |
| POST, PUT, DELETE | `/admin/v1/groups`, `/admin/v1/groups/{id}` | `GroupInput` ; déplacement vers un autre site de l'organisation |
| POST | `/admin/v1/sites/{id}/archive`, `…/restore`, idem pour `groups` | Archivage, restauration |
| GET, POST | `/admin/v1/assets` | Recherche (`q`, `groupId`, `siteId`, `tag`, `lifecycle`, `includeRetired`) ; enregistrement manuel (`AssetInput`) |
| GET, PUT | `/admin/v1/assets/{id}` | Fiche (`Asset`) ; renommage, série d'un poste sans agent, étiquettes (`AssetUpdate`) |
| POST | `/admin/v1/assets/{id}/lifecycle` | Cycle de vie (`LifecycleChange`) : maintenance, stock, réforme |
| GET, POST | `/admin/v1/assets/{id}/assignments` | Historique des affectations ; déplacement ou changement de responsable (`AssignmentInput`) |
| GET | `/admin/v1/assets/{id}/events` | Historique du poste (`AssetEventPage`) |
| GET, POST | `/admin/v1/assets/{id}/labels` | Étiquette QR en cours ; émission ou remplacement (`QrReference`) |
| POST | `/admin/v1/labels/lookup` | Résolution d'une référence scannée (`LabelResolution`), sur tout le serveur sans en-tête d'organisation |
| GET | `/admin/v1/tags` | Étiquettes techniques utilisées (`TagList`) |
| GET | `/admin/v1/refusals` | Agents inconnus : enrôlements et connexions refusés (`RefusalPage`) |

## Commandes

```powershell
npm run build --workspace @dts-monitor/edge      # compilation (dist/)
npm run test --workspace @dts-monitor/edge       # tests (PostgreSQL de développement via .env)
npm run start:api --workspace @dts-monitor/edge  # démarrage (configuration ci-dessus)
```

Les tests d'intégration créent un schéma `edge_test_<aléa>` et un dossier temporaire, supprimés à la fin ; ils sont
ignorés (avec message) si les mots de passe de développement ne sont pas définis.

Le test de bout en bout avec le vrai agent .NET (`tests/windows/DtsMonitor.Agent.Service.Tests/EdgeServerEndToEndTests.cs`)
s'exécute contre un serveur démarré, désigné par `DTS_MONITOR_E2E_ADMIN_URL` et `DTS_MONITOR_E2E_ADMIN_TOKEN`.
