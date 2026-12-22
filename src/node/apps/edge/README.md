# edge

Serveur local PC Sentinel (NestJS 12, Node 26, PostgreSQL 18) — **tranche minimale de la phase 5**
(conception `docs/phase-05/PC-Sentinel-5.0-Conception-serveur-local-minimal.md`, ADR 0011).

## Rôle

- **Point d'accès des agents** — HTTPS, toutes les interfaces, port 8443 : enrôlement (code à usage unique, défi et
  preuve de reprise) puis opérations mTLS de l'agent (signe de vie, politique, résultat de politique, lots,
  renouvellement du certificat), conformes au contrat `contracts/openapi/pc-sentinel.openapi.json` (0.4.0).
- **API d'administration locale** — HTTP sur 127.0.0.1:8444 uniquement, jeton Bearer lu dans le fichier
  `admin-token` du dossier de données ; utilisée par le gestionnaire graphique du serveur.
- **Autorité de certification locale** (ECDSA P-256, 10 ans) créée au premier démarrage dans `<données>/pki` ;
  l'empreinte SHA-256 de l'autorité est celle que l'on saisit sur les agents.

## Configuration

Fichier `edge-config.json` du dossier de données (par défaut `%ProgramData%\PcSentinel\Edge` sous Windows,
`/var/lib/pc-sentinel/edge` sous Linux), remplaçable par les variables d'environnement :

| Variable | Défaut |
|---|---|
| `PC_SENTINEL_EDGE_DATA_DIR` | dossier ci-dessus |
| `PC_SENTINEL_DB_HOST`, `PC_SENTINEL_DB_PORT`, `PC_SENTINEL_DB_NAME`, `PC_SENTINEL_DB_SCHEMA` | `127.0.0.1`, `5432`, (obligatoire), `edge` |
| `PC_SENTINEL_DB_OWNER_USER`, `PC_SENTINEL_DB_OWNER_PASSWORD` | `pc_sentinel_owner`, (obligatoire) |
| `PC_SENTINEL_DB_APP_USER`, `PC_SENTINEL_DB_APP_PASSWORD` | `pc_sentinel_app`, (obligatoire) |
| `PC_SENTINEL_EDGE_AGENT_HOST`, `PC_SENTINEL_EDGE_AGENT_PORT` | `0.0.0.0`, `8443` |
| `PC_SENTINEL_EDGE_ADMIN_PORT` | `8444` |

## API d'administration locale (hors contrat public)

| Méthode | Chemin | Effet |
|---|---|---|
| GET | `/admin/v1/status` | État, adresses, empreinte de l'autorité, base, compteurs |
| POST | `/admin/v1/invitations` | Code d'enrôlement (15 min, usage unique) ; corps `{ "groupId"?: uuid }` |
| GET | `/admin/v1/installations` | Postes enrôlés : numéro, nom, état (en ligne, hors ligne, révoqué), version, échéances |
| GET | `/admin/v1/installations/{id}` | Fiche : dernier inventaire, dernière valeur de chaque mesure |
| POST | `/admin/v1/installations/{id}/revocations` | Révocation ; corps `{ "reason": "…" }` |

## Commandes

```powershell
npm run build --workspace @pc-sentinel/edge      # compilation (dist/)
npm run test --workspace @pc-sentinel/edge       # tests (PostgreSQL de développement via .env)
npm run start:api --workspace @pc-sentinel/edge  # démarrage (configuration ci-dessus)
```

Les tests d'intégration créent un schéma `edge_test_<aléa>` et un dossier temporaire, supprimés à la fin ; ils sont
ignorés (avec message) si les mots de passe de développement ne sont pas définis.

Le test de bout en bout avec le vrai agent .NET (`tests/windows/PcSentinel.Agent.Service.Tests/EdgeServerEndToEndTests.cs`)
s'exécute contre un serveur démarré, désigné par `PC_SENTINEL_E2E_ADMIN_URL` et `PC_SENTINEL_E2E_ADMIN_TOKEN`.
