# DTS Monitor · 3.5 — Projets et chaîne de construction

**Version 0.1 · Réalisée le 18/12/2026, à valider.** Les projets sont des squelettes : aucune fonctionnalité métier n’est développée.

## 1. Changement automatique de version de Node

| Élément | Réglage |
|---|---|
| Stratégie PowerShell | `RemoteSigned` pour le compte utilisateur uniquement (machine inchangée) |
| Profil PowerShell | Fichier créé : active Node 26 dans un dossier contenant `.node-version` ou `.nvmrc` (et ses sous-dossiers), revient à la version par défaut ailleurs |
| Vérification | Nouveau terminal hors projet : 24.19.0 ; racine et sous-dossier du projet : 26.15.1 ; retour hors projet : 24.19.0 ; terminal ouvert dans le projet : 26.15.1 |

Le mécanisme standard de fnm a été écarté : il ne revenait pas à Node 24 en quittant le projet et aurait affiché des erreurs dans les autres projets Node du poste.

## 2. Composants Windows (.NET 10)

| Projet | Type | Cible |
|---|---|---|
| DtsMonitor.Contracts | Bibliothèque (version du contrat) | net10.0 |
| DtsMonitor.Windows.LocalChannel | Bibliothèque | net10.0-windows |
| DtsMonitor.Agent.Domain / Application | Bibliothèques | net10.0 |
| DtsMonitor.Agent.Infrastructure | Bibliothèque | net10.0-windows |
| DtsMonitor.Agent.Service | Service Windows (journalise démarrage et arrêt, aucune collecte) | net10.0-windows |
| DtsMonitor.Agent.Desktop | Application WPF | net10.0-windows |
| DtsMonitor.Console.Core / Desktop | Bibliothèque / application WPF | net10.0 / net10.0-windows |
| DtsMonitor.ServerManager.Desktop | Application WPF | net10.0-windows |
| DtsMonitor.Contracts.Tests | Tests xUnit v3 | net10.0 |
| DtsMonitor.Architecture.Tests | Tests xUnit v3 | net10.0 |

Paquets NuGet (versions centralisées) : Microsoft.Extensions.Hosting et Hosting.WindowsServices 10.0.16, Microsoft.NET.Test.Sdk 18.13.0, xunit.v3 4.0.4, xunit.runner.visualstudio 4.0.2. Les versions 11.x de Microsoft.Extensions, disponibles, n’ont pas été retenues afin de rester aligné sur .NET 10 LTS.

Le lanceur de tests Microsoft.Testing.Platform est activé dans `global.json`, comme l’exige .NET 10 avec xunit.v3. Commande : `dotnet test --solution DtsMonitor.slnx`.

**Règles d’architecture testées (26 tests) :** chaque projet Windows est couvert par une règle ; aucune référence de projet hors du graphe autorisé ; paquets interdits absents (par exemple, pas d’accès SQLite depuis l’interface de l’agent ni PostgreSQL depuis la console) ; projets métier sans dépendance à Windows. Un essai de violation volontaire (domaine de l’agent référençant l’infrastructure) a bien été détecté, puis le fichier a été restauré à l’identique.

## 3. Composants TypeScript (Node 26)

| Espace de travail | Contenu | Test |
|---|---|---|
| `@dts-monitor/edge` | NestJS 12 : module racine, points d’entrée API et traitements | Initialisation et arrêt d’une application NestJS |
| `@dts-monitor/cloud` | Même structure, sans module métier partagé avec le serveur local | Idem |
| `@dts-monitor/web-edge` | React 19 + Vite 8, écran provisoire | Rendu du titre |
| `@dts-monitor/web-cloud` | Idem | Rendu du titre |
| `@dts-monitor/contracts` | Types générés depuis le contrat OpenAPI 0.2.0 | Version du contrat et type des statuts de livraison |
| `@dts-monitor/contract-tests` | Validation du contrat avec Ajv (JSON Schema 2020-12) | 11 tests : compilation des 84 schémas, exemples intégrés, 9 cas acceptés ou refusés |

Les paquets `kernel` et `ui` ne sont pas créés : ils le seront lorsqu’ils auront un contenu réel (phases 5 et 6).

**Versions retenues** (fixées exactement, `save-exact`) : NestJS 12.7.3, React 19.3.1, Vite 8.4.4, Vitest 5.1.2, SWC 1.16.31, openapi-typescript 7.13.0, Ajv 8.20.0, ESLint 10.17.0, typescript-eslint 8.76.0, Prettier 3.10.3. Toutes sous licence MIT ou Apache-2.0.

**TypeScript 5.9.3 au lieu de 7.1 :** typescript-eslint n’accepte pas encore les versions ultérieures à 6.0 et openapi-typescript exige la version 5. La montée de version sera réévaluée lorsque ces outils la prendront en charge.

**Script d’installation de @swc/core :** npm 11 l’a bloqué par défaut. Il n’est pas nécessaire, car les tests NestJS compilés par SWC passent. Il reste non autorisé.

**Vérification à l’exécution :** l’API compilée du serveur local démarre sur 127.0.0.1:3100, répond 404 tant qu’aucune route n’existe, puis s’arrête. Le processus de traitement démarre et se termine avec le code 0.

## 4. Génération des modèles C# depuis le contrat

Kiota 1.40.0 (licence MIT) a été essayé dans un dossier temporaire, supprimé ensuite. La génération depuis le contrat OpenAPI 3.1 réussit : 209 fichiers C#, dont le modèle `DeliveryResult` et l’énumération de ses statuts. Avertissements : format `uri` traité comme texte, adresses de serveur à configurer dans le client.

Réserves : Kiota rend toutes les propriétés facultatives, y compris celles exigées par le contrat. La validation reste assurée par le serveur et par les tests de contrat. La compilation du client généré, qui nécessite les bibliothèques d’exécution de Kiota, sera vérifiée en phase 4 avant son adoption.

## 5. Intégration continue

`.github/workflows/ci.yml` : compilation et tests .NET en configuration Release sur Windows ; installation reproductible, contrôle de la régénération des types, formatage, analyse statique, types, tests et compilation TypeScript sur Linux. **Préparé, non exécuté** : il fonctionnera après l’envoi du dépôt sur GitHub.

## 6. Résultats de la vérification locale

| Contrôle | Résultat |
|---|---|
| Compilation .NET (Release), avertissements bloquants | Réussie, 0 avertissement |
| Tests .NET | 26 réussis sur 26 |
| Types TypeScript régénérés identiques | Réussi |
| Formatage, analyse statique, vérification des types | Réussis |
| Tests TypeScript | 17 réussis sur 17 |
| Compilation TypeScript et Vite | Réussie |
| Fichiers générés ou sensibles indexés dans Git | Aucun |

Espace utilisé par les dépendances npm : 161 Mo. Espace libre restant : 44,6 Gio.
