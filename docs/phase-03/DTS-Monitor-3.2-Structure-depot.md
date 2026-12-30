# DTS Monitor · 3.2 — Structure du dépôt et organisation des dossiers

**Version 0.1 · Validée le 18/12/2026 (D1, D2, D3 = GitHub, V1–V3, N1).** Document de conception de la préparation technique. Aucun dossier de code, aucune dépendance et aucun outil n’ont été créés ou installés. Référence fonctionnelle : revue finale 2.12, dictionnaire révisé 2.12 et contrat OpenAPI 0.2.0.

## 1. Décision principale : un dépôt unique à frontières strictes

Recommandation : un seul dépôt Git privé contenant tous les livrables, avec des frontières de dépendances contrôlées.

| Critère | Dépôt unique (recommandé) | Un dépôt par composant |
|---|---|---|
| Contrats agent–Edge–Cloud | Une modification de contrat et ses consommateurs dans la même revue | Versions à synchroniser entre dépôts |
| Équipe réduite | Une seule intégration continue et une seule convention | Coût de maintenance multiplié |
| Isolation des composants | Assurée par les règles de dépendances et les tests | Assurée naturellement |
| Publication | Versions et étiquettes distinctes par livrable | Natif |

Le dépôt unique ne signifie pas un logiciel unique : l’agent, l’Edge, le Cloud et les interfaces restent des livrables séparés, versionnés et déployés indépendamment. Une séparation en plusieurs dépôts reste possible plus tard si une équipe distincte prend en charge un composant.

**Racine proposée :** le dossier de travail actuel `~/Documents/Monitoring/Untitled project`, afin de conserver le dossier `docs` existant sans déplacement. Le nom du dossier peut être changé plus tard sans incidence sur le dépôt.

## 2. Arborescence cible

```text
(racine du dépôt)
├── README.md                      Présentation, prérequis, démarrage
├── .gitignore  .gitattributes  .editorconfig
├── global.json                    Version épinglée du SDK .NET
├── Directory.Build.props          Règles communes .NET (analyseurs, nullabilité)
├── Directory.Packages.props       Versions NuGet centralisées
├── DtsMonitor.slnx                Solution .NET (format à confirmer avec le SDK)
├── package.json                   Espaces de travail npm et versions Node exigées
├── package-lock.json
│
├── docs/                          Conception existante (phases 1, 2, 3) et décisions
│   └── decisions/                 Registre des décisions d’architecture (ADR)
│
├── contracts/                     Source de vérité des échanges
│   ├── openapi/                   Contrat OpenAPI de référence (0.2.0)
│   └── examples/                  Exemples JSON validés en intégration continue
│
├── src/
│   ├── windows/                   Livrables .NET 10
│   │   ├── DtsMonitor.Contracts/              Modèles générés depuis OpenAPI
│   │   ├── DtsMonitor.Windows.LocalChannel/   Canal nommé local service ↔ WPF
│   │   ├── DtsMonitor.Agent.Domain/           Règles du poste, sans dépendance Windows
│   │   ├── DtsMonitor.Agent.Application/      Cas d’utilisation de l’agent
│   │   ├── DtsMonitor.Agent.Infrastructure/   WMI, compteurs, SQLite, HTTPS, magasin de clés
│   │   ├── DtsMonitor.Agent.Service/          Service Windows de collecte
│   │   ├── DtsMonitor.Agent.Desktop/          Application cliente WPF
│   │   ├── DtsMonitor.Console.Core/           Logique de la console, testable sans interface
│   │   ├── DtsMonitor.Console.Desktop/        Console de parc WPF (sans navigateur)
│   │   └── DtsMonitor.ServerManager.Desktop/  Gestionnaire du serveur Windows
│   │
│   └── node/                      Espaces de travail npm (TypeScript)
│       ├── apps/
│       │   ├── edge/              NestJS : points d’entrée API et traitements différés
│       │   ├── cloud/             NestJS : points d’entrée API et traitements différés
│       │   ├── web-edge/          React : tableau de bord du site
│       │   └── web-cloud/         React : console centrale
│       └── packages/
│           ├── contracts/         Types TypeScript générés depuis OpenAPI
│           ├── kernel/            Briques techniques communes sans règle métier
│           └── ui/                Composants React partagés
│
├── database/
│   ├── edge/migrations/           Migrations SQL versionnées PostgreSQL du site
│   └── cloud/migrations/          Migrations SQL versionnées PostgreSQL du Cloud
│
├── deploy/
│   ├── windows-agent/             Installateur EXE du client
│   ├── windows-server/            Installateur EXE du serveur natif et services
│   ├── linux-docker/              Fichiers Docker, Compose et lot hors ligne
│   └── cloud/                     Déploiement du VPS (phase 7)
│
├── tests/
│   ├── windows/                   Projets de tests .NET (un par projet testé)
│   ├── contract/                  Validation des exemples contre le contrat
│   ├── integration/               Essais avec PostgreSQL éphémère
│   └── end-to-end/                Parcours complets (phases 6 et 10)
│
├── tools/                         Scripts de vérification et de génération
└── (dossier d’intégration continue selon l’hébergeur retenu)
```

Le schéma SQLite de l’agent reste dans `DtsMonitor.Agent.Infrastructure`, car le service Windows est son unique propriétaire. Les migrations PostgreSQL sont séparées du code applicatif pour pouvoir être exécutées par l’installateur Windows comme par la distribution Docker.

## 3. Rôle et dépendances de chaque partie

### Côté Windows (.NET)

```text
Agent.Desktop ──► Windows.LocalChannel ◄── Agent.Service
                                              │
                                   Agent.Infrastructure
                                              │
                                   Agent.Application ──► Agent.Domain
                                              │
                                      DtsMonitor.Contracts

Console.Desktop ──► Console.Core ──► DtsMonitor.Contracts
ServerManager.Desktop ──► (API Windows des services, aucune base de données)
```

| Projet | Cible | Responsabilité | Interdit |
|---|---|---|---|
| Agent.Domain | net10.0 | Observations, qualité, lots, états de livraison | Toute dépendance à Windows, SQLite ou réseau |
| Agent.Application | net10.0 | Planification, collecte, file, reprise, enrôlement | Accès direct aux API système |
| Agent.Infrastructure | net10.0-windows | WMI/CIM, compteurs, SQLite, HTTPS mTLS, clés Windows | Logique métier |
| Agent.Service | net10.0-windows | Hébergement du service, démarrage automatique | Interface graphique |
| Agent.Desktop | net10.0-windows (WPF) | Assistant, état, mesures locales | Lecture de la base ou des clés |
| Windows.LocalChannel | net10.0-windows | Messages et autorisations du canal nommé | Accès réseau |
| Console.Core / Desktop | net10.0 / WPF | Gestion du parc via l’API Edge uniquement | Connexion directe à PostgreSQL |
| ServerManager.Desktop | net10.0-windows (WPF) | État des services de l’hôte, diagnostic, ouverture du tableau de bord | Données métier du parc |

Les règles « Interdit » seront vérifiées par des tests d’architecture en intégration continue.

### Côté serveur (TypeScript)

Chaque application NestJS suit le même découpage par contexte métier :

```text
apps/edge/src/
├── main-api.ts            Point d’entrée HTTP
├── main-worker.ts         Point d’entrée des traitements différés
└── modules/
    └── <contexte>/
        ├── domain/        Entités, règles, invariants (aucune dépendance NestJS)
        ├── application/   Cas d’utilisation, ports
        ├── infrastructure/ PostgreSQL, adaptateurs système
        └── interface/     Contrôleurs HTTP, abonnés de tâches
```

| Application | Contextes prévus |
|---|---|
| edge | identity-access, organization, assets, enrollment, inventory, telemetry, incidents, policies, reporting, operations, audit, cloud-sync |
| cloud | tenancy, identity-access, bindings, ingestion, projections, policies, licensing, audit |

L’Edge et le Cloud ne partagent **aucun module métier** : ils ont des autorités différentes (décision 2.4). Ils partagent uniquement `packages/contracts` (types générés) et `packages/kernel` (erreurs au format problem+json, horodatage UTC, identifiants, révisions, pagination). Une règle de dépendances interdit à un contexte d’importer le dossier `infrastructure` d’un autre contexte.

## 4. Socle de versions proposé

| Composant | Détecté sur le poste | Proposition | Fin de support | Justification |
|---|---|---|---|---|
| Windows de développement | 11 Pro 24H2 | Mise à niveau vers une version maintenue (25H2 ou ultérieure) | 24H2 : terminée le 14/10/2026 | Correctifs de sécurité du poste de développement |
| SDK .NET | 10.0.403 | Épingler la bande 10.0.4xx dans `global.json` | 14/11/2028 | Version LTS déjà installée, WPF présent |
| Node.js | 24.19.0 | **Node 26 LTS** pour le produit | 30/04/2029 (24 : 30/04/2028) | Le runtime est embarqué dans l’EXE serveur : la marge de support compte |
| NestJS | — | Version majeure 12 | Selon calendrier NestJS | Compatible Node 20.19+ et 22.12+ |
| React | — | 19, avec Vite et TypeScript | — | Version majeure courante |
| PostgreSQL | 18.6 (service actif) | **PostgreSQL 18** pour les deux distributions | 14/11/2030 | Déjà installé ; partitionnement natif suffisant ; pas de TimescaleDB |
| Docker | Desktop 4.96.3, Compose v5.6.1 | Développement : Docker Desktop. Production Linux : Docker Engine et extension Compose | — | Distribution Linux du serveur |
| Git | 2.55.0 (hors PATH) | Conserver, corriger le PATH | — | Aucune réinstallation nécessaire |
| Éditeur | VS Code 1.150 + extension C# | Suffisant pour démarrer | — | Visual Studio complet facultatif |

Correction par rapport aux documents de phase 2 : les références à PostgreSQL 17 sont remplacées par PostgreSQL 18, et les références à NestJS 11 par NestJS 12, sous réserve de validation (décisions V2 et V3). Aucune incidence sur le modèle de données, qui n’utilise que des fonctions PostgreSQL standard.

Sources : [cycle de vie Windows 11](https://learn.microsoft.com/fr-fr/lifecycle/products/windows-11-home-and-pro), [support .NET](https://dotnet.microsoft.com/fr-fr/platform/support/policy), [calendrier Node.js](https://github.com/nodejs/release), [compatibilité NestJS](https://docs.nestjs.com/faq/versions), [politique de versions PostgreSQL](https://www.postgresql.org/support/versioning/).

## 5. Outils candidats à qualifier en phase 3.3

Ces outils ne sont pas encore retenus. Chaque candidat sera vérifié pour sa compatibilité, sa maintenance et sa **licence de redistribution commerciale** avant adoption.

| Besoin | Candidat principal | Alternative | Point à vérifier |
|---|---|---|---|
| Accès PostgreSQL côté Node | Kysely (requêtes SQL typées) | Drizzle | Prise en charge des clés composites, du partitionnement et des politiques par entreprise ; les ORM classiques gèrent mal ces deux derniers points |
| Migrations PostgreSQL | Fichiers SQL purs exécutés par un outil Node embarqué (node-pg-migrate) | dbmate | Exécution identique depuis l’installateur Windows et depuis Docker |
| Génération des modèles depuis OpenAPI | openapi-typescript (TypeScript) ; Kiota ou NSwag (C#) | Écriture manuelle des modèles | Prise en charge complète d’OpenAPI 3.1 |
| MVVM pour WPF | CommunityToolkit.Mvvm | Implémentation interne | Maintenance |
| Tests .NET / Node | xUnit / Vitest | NUnit / Jest | Intégration avec VS Code et l’intégration continue |
| Installateurs EXE | WiX (MSI + amorce EXE) | Inno Setup | Conditions de licence commerciale des deux outils |
| Capteurs matériels (P2) | LibreHardwareMonitor | API Windows seules | Licence MPL 2.0, pilote noyau, matériel du parc |

## 6. Conventions

**Nommage**

| Élément | Convention | Exemple |
|---|---|---|
| Projets et espaces de noms C# | `DtsMonitor.<Composant>.<Couche>` | `DtsMonitor.Agent.Application` |
| Types C# | PascalCase, interfaces préfixées `I`, méthodes asynchrones suffixées `Async` | `IBatchQueue`, `SendAsync` |
| Fichiers TypeScript | kebab-case avec suffixe de rôle | `incident-transition.service.ts` |
| Paquets npm internes | portée `@dts-monitor/` | `@dts-monitor/kernel` |
| Base de données | snake_case, noms du dictionnaire 2.12 conservés | `affectation`, `org_id` |
| Champs JSON des API | camelCase (contrat 0.2.0) | `assetNumber` |
| Migrations | horodatage UTC + description | `20270104T0900_creer_organisation.sql` |

Le code est écrit en anglais ; les noms de tables restent ceux du dictionnaire validé, avec une correspondance explicite dans la couche d’infrastructure. Les textes affichés sont en français, dans des fichiers de ressources, afin de pouvoir ajouter d’autres langues pour la commercialisation.

**Branches, commits et versions**

- Branche principale `main` protégée : aucune modification directe, revue et intégration continue obligatoires.
- Branches courtes : `feature/<sujet>`, `fix/<sujet>`, `docs/<sujet>`.
- Messages de commit au format Conventional Commits (`feat(agent): …`, `fix(edge): …`).
- Versions sémantiques indépendantes par livrable, étiquetées `agent/v0.1.0`, `edge/v0.1.0`, `cloud/v0.1.0`, `contracts/v0.2.0`.

**Secrets et fichiers exclus**

Aucun secret dans le dépôt : ni mot de passe, ni certificat, ni clé privée, ni fichier `.env` réel. Seuls des modèles `.env.example` sans valeur sensible sont versionnés. Les certificats de développement sont générés localement hors du dépôt. Le fichier `.gitignore` exclura aussi les sorties de compilation, les dépendances téléchargées et les bases SQLite de test.

## 7. Intégration continue prévue

| Étape | Contenu | Particularité |
|---|---|---|
| 1. Contrôle | Formatage, analyse statique .NET et TypeScript, règles de dépendances | Bloquant |
| 2. Compilation | Solution .NET et espaces de travail npm | Agent et WPF nécessitent un exécuteur Windows |
| 3. Tests unitaires | xUnit et Vitest | Bloquant |
| 4. Contrats | Validation du contrat et des exemples JSON | Reprend les contrôles déjà effectués en phases 2.10 et 2.12 |
| 5. Base de données | Migrations sur un PostgreSQL 18 éphémère, aller-retour, contraintes | Bloquant dès la phase 5 |
| 6. Dépendances | Vulnérabilités connues, inventaire des licences, nomenclature logicielle | Obligatoire avant toute livraison commerciale |

L’hébergeur du dépôt (GitHub, GitLab ou Azure DevOps) reste à choisir (décision D3).

## 8. Espace disque nécessaire

Ordres de grandeur estimés, à mesurer lors de la phase 3.4 :

| Élément | Estimation |
|---|---:|
| Dépendances npm des six espaces de travail | 0,5 à 1,5 Go |
| Paquets NuGet et sorties de compilation .NET | 1 à 2 Go |
| Images Docker (PostgreSQL, Node) et disque virtuel | 1 à 3 Go |
| Marge de fonctionnement de Windows et des mises à jour | 10 Go ou plus |

Avec **5,6 Gio libres**, il est possible de créer le squelette du dépôt et les fichiers de configuration (phase 3.3), qui occupent quelques mégaoctets. En revanche, la restauration des dépendances, la compilation et Docker (phases 3.4 et suivantes) nécessitent d’avoir libéré de l’espace au préalable : au moins 20 Gio libres recommandés.

## 9. Suite de la phase 3

| Étape | Contenu | Prérequis |
|---|---|---|
| 3.2 | Structure du dépôt et conventions (ce document) | Validation |
| 3.3 | Initialisation Git, squelette des dossiers, fichiers de conventions, choix des outils candidats | 3.2 validée ; Git ajouté au PATH |
| 3.4 | Libération d’espace, alignement des versions (Node, Windows) | Votre accord pour le nettoyage |
| 3.5 | Restauration des dépendances, compilation des projets vides, intégration continue | Environ 20 Gio libres |
| 3.6 | Base de développement dédiée sur le PostgreSQL 18 existant, Compose de développement | 3.5 terminée ; aucune base existante modifiée |
| 3.7 | Vérification complète de l’environnement | Validation avant la phase 4 |

## 10. Décisions à valider

| Réf. | Décision | Recommandation |
|---|---|---|
| D1 | Organisation du code | Dépôt unique à frontières strictes, racine = dossier de travail actuel |
| D2 | Répartition des applications | Edge et Cloud séparés, sans module métier commun ; deux applications React distinctes partageant `packages/ui` |
| D3 | Hébergeur Git et intégration continue | À choisir : GitHub, GitLab ou Azure DevOps, dépôt privé |
| V1 | Version de Node.js du produit | Node 26 LTS (installation reportée après libération d’espace) ; à défaut, Node 24 jusqu’au 30/04/2028 |
| V2 | PostgreSQL | Version 18 pour les deux distributions |
| V3 | NestJS | Version majeure 12 |
| N1 | Langue | Code en anglais, base selon le dictionnaire 2.12, interface en français avec ressources traduisibles |
