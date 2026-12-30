# DTS Monitor

Plateforme de supervision, d’inventaire et de maintenance des ordinateurs Windows, avec serveur local autonome et Cloud facultatif.

![DTS Monitor](assets/brand/dts-monitor-256.png)

> **État : phase 5 (serveur local) en cours.** Agent Windows 0.4.14 (collecte, inventaire, enrôlement, veille), serveur local 0.5.5 (installateur Windows, gestionnaire graphique, historique, présence et alertes). Le projet s’appelait « PC Sentinel » jusqu’au 30/12/2026 (voir ADR 0015).

## Démarrage

```powershell
dotnet build DtsMonitor.slnx          # Composants Windows
dotnet test --solution DtsMonitor.slnx

npm install                           # Node.js 26 requis (fichier .node-version)
npm run typecheck
npm test
npm run build
```

## Composants

| Dossier | Contenu |
|---|---|
| `src/windows` | Client Windows (WPF + service de collecte), console de parc, Server Manager — .NET 10 |
| `src/node/apps` | Serveur local et Cloud (NestJS), tableaux de bord Web (React) |
| `src/node/packages` | Types générés depuis le contrat, briques techniques, composants d’interface |
| `contracts` | Contrat OpenAPI de référence et exemples validés |
| `database` | Migrations SQL PostgreSQL du serveur local et du Cloud |
| `deploy` | Installateurs EXE Windows, distribution Docker Linux, déploiement Cloud |
| `tests` | Tests .NET, contrats, intégration, parcours complets |
| `docs` | Dossier de conception (phases 1 à 3) et registre des décisions |

## Socle de versions

| Outil | Version |
|---|---|
| SDK .NET | 10.0.4xx (épinglé dans `global.json`) |
| TypeScript | 5.9 (compatibilité des outils d’analyse et de génération) |
| Node.js | 26 LTS |
| PostgreSQL | 18 |
| NestJS | 12 |
| React | 19 |

## Règles du dépôt

- Aucun secret, certificat, clé privée ou fichier `.env` réel n’est versionné.
- La branche `main` reçoit uniquement des modifications revues et vérifiées par l’intégration continue.
- Messages de commit au format Conventional Commits.
- Toute nouvelle dépendance fait l’objet d’une vérification de licence et de compatibilité.

## Licence

Logiciel propriétaire. Tous droits réservés. Conditions de licence commerciale à définir.
