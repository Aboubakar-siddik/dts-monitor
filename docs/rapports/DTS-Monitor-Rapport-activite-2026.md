# DTS Monitor — Rapport d'activité

Plateforme de supervision, d'inventaire et de maintenance des ordinateurs (RMM). Période couverte : du 16 au 23 décembre 2026.

## 1. Présentation du projet

DTS Monitor est une plateforme professionnelle de supervision informatique destinée à la commercialisation auprès d'entreprises. Elle collecte automatiquement les informations matérielles, logicielles, réseau et de performance des ordinateurs, les centralise sur un serveur local installé chez le client et pourra les synchroniser avec un serveur Cloud. Le serveur local fonctionne sans Internet : l'objectif d'autonomie fixé est de 30 jours consécutifs sans connexion.

L'architecture comporte trois niveaux :

- **Agent Windows** installé sur chaque poste supervisé (Windows 11) : service Windows de collecte et interface graphique native.
- **Serveur local (Edge)** de l'organisation ou du site : réception des données, gestion des postes, autorité de certification locale ; distribué en installateur Windows et, à terme, en conteneur Docker pour Linux.
- **Serveur Cloud** (phase ultérieure) : supervision de plusieurs sites et entreprises, non indispensable au fonctionnement local.

Technologies retenues : C# et .NET 10 (agent, service, interfaces WPF), Node.js 26 et NestJS (serveur), PostgreSQL 18, TypeScript et React (tableaux de bord Web à venir), contrat d'échange OpenAPI, WiX Toolset 5 (installateurs), Docker (environnement de développement).

## 2. Méthode de travail

- Démarche par phases successives (étude, conception, préparation technique, développement), chaque phase et chaque tâche étant validée explicitement avant la suivante.
- Chaque choix structurant est consigné dans un registre de décisions d'architecture (12 décisions, de la 0001 à la 0012).
- Une note de tâche documente chaque réalisation : conception, fichiers, tests, défauts trouvés, limites.
- Tests automatisés après chaque fonctionnalité, y compris des tests de bout en bout avec les vrais composants (PostgreSQL, TLS, service Windows, agent .NET réel).
- Règles de qualité imposées à la compilation : avertissements traités comme des erreurs, analyse statique, documentation du code, formatage automatique, conventions de nommage en français.
- Principe constant : ne jamais présenter comme opérationnelle une fonction qui ne l'est pas, et signaler les limites des capteurs et des API matérielles.

## 3. Réalisations

### 3.1 Phase 1 — Étude préalable

- Cahier des charges fonctionnel et technique (version 0.1, 4 révisions) : besoin, acteurs et permissions, exigences fonctionnelles et non fonctionnelles, modules, risques, feuille de route.
- Cadrage validé avec le porteur du projet : postes Windows 11, serveur local en installateur Windows et en Docker Linux, interfaces graphiques natives côté client et côté serveur, commercialisation auprès d'entreprises, autonomie de 30 jours, cibles de qualification de 10 à 5 000 postes.

### 3.2 Phase 2 — Conception

- Architecture générale, architecture détaillée de l'agent Windows, du serveur local et du Cloud.
- Diagrammes UML : cas d'utilisation, classes, séquences, déploiement.
- Modèle de données : dictionnaire révisé de 92 tables, 642 colonnes et 164 références.
- Spécification des API au format OpenAPI 3.1 et guide d'utilisation de l'API.
- Architecture de sécurité et matrice des contrôles de sécurité ; revue finale de cohérence.

### 3.3 Phase 3 — Préparation technique

- Dépôt Git unique et structure des dossiers (agent, serveur, Cloud, interfaces Web, contrats, déploiement, documentation).
- Environnement de développement aligné (.NET SDK 10, Node.js 26, Git) et chaîne de construction des projets .NET et TypeScript.
- Bases PostgreSQL 18 de développement, locale et sous Docker, avec comptes séparés (propriétaire et applicatif).
- Bilan et vérification finale de la préparation.

### 3.4 Phase 4 — Agent Windows

| Tâche | Réalisation |
|---|---|
| 4.1 | Domaine de l'agent : observations, lots, suivi de livraison |
| 4.2 | Modèles d'échange conformes au contrat (contrat porté en 0.3.0 puis 0.4.0) |
| 4.3 | Collecteurs : processeur, mémoire, espace des volumes, débits réseau |
| 4.4 | Inventaire matériel et logiciel (système, carte mère, processeur, mémoire, carte graphique, disques, réseau, logiciels, services, pilotes) |
| 4.5 | Planificateur de collecte et politique de cadences reçue du serveur |
| 4.6 | File d'envoi durable SQLite, chiffrée (DPAPI), avec quotas |
| 4.7 | Livraison HTTPS avec authentification mutuelle (mTLS), signe de vie |
| 4.8 | Enrôlement par code à usage unique, identité cryptographique protégée par la puce TPM, reprise sécurisée, renouvellement du certificat |
| 4.9 | Service Windows sous compte virtuel dédié, démarrage automatique, autodiagnostic |
| 4.10 | Canal local sécurisé entre l'interface et le service |
| 4.11 | Interface WPF : accueil, diagnostic, assistant d'enrôlement, icône de notification, écrans Performances et Paramètres |
| Installateur | MSI de l'agent (WiX 5) : service, interface, dossier de données protégé ; installation réelle vérifiée |

### 3.5 Phase 5 — Serveur local (première tranche)

- **Serveur NestJS** : enrôlement des postes (code de 80 bits valable 15 minutes, usage unique), autorité de certification locale, certificats d'agents de 120 jours, réception des mesures et de l'inventaire avec dédoublonnage, révocation immédiate, journal des actions sensibles, migrations de base versionnées.
- **Service Windows hôte** : supervision du serveur, redémarrage automatique, arrêt propre, journal quotidien, mots de passe de la base chiffrés.
- **Gestionnaire graphique « DTS Monitor — Serveur »** : assistant de configuration (création de la base sans script), état du serveur, création des codes d'enrôlement, liste et fiche des postes, révocation, journal.
- **Installateur MSI du serveur** : Node.js embarqué et vérifié, règle du pare-feu limitée au réseau local, dossier de données protégé.

### 3.6 Test sur réseau local

Le 22 et le 23 décembre 2026, la plateforme a été installée et testée sur trois machines Windows d'un même réseau local, entièrement par interfaces graphiques, sans ligne de commande :

| Machine | Rôle | Résultat |
|---|---|---|
| Poste 1 | Serveur local, PostgreSQL et agent | Serveur installé, configuré et démarré |
| Poste 2 | Agent | Enrôlé, mesures et inventaire reçus |
| Poste 3 | Agent | Enrôlé, mesures et inventaire reçus |

Essais réussis : enrôlement par le réseau, affichage des données (processeur, mémoire, réseau, matériel, logiciels), coupure réseau puis reprise des envois, redémarrage d'un poste sans ouverture de session, révocation d'un poste.

## 4. Chiffres clés

| Indicateur | Valeur |
|---|---|
| Durée | 16 au 23 décembre 2026 |
| Documents produits | Environ 60 (cahier des charges, conception, UML, notes de tâches, décisions) |
| Décisions d'architecture | 12 |
| Contrat d'échange | OpenAPI 3.1, version 0.4.0 |
| Projets .NET | 12 (agent, serveur Windows, interfaces, contrats) et 1 serveur Node.js |
| Volume de code | Environ 11 200 lignes C#, 5 300 lignes TypeScript, 1 000 lignes XAML, 6 800 lignes de tests C# |
| Tests automatisés | 474 tests .NET (472 réussis, 2 ignorés faute de serveur de test désigné), 49 tests du serveur, 35 tests du contrat |
| Installateurs | Agent 0.4.12 (81 Mo) et serveur 0.5.0 (93 Mo) |
| Historique | 29 versions enregistrées dans Git |

## 5. Sécurité mise en œuvre

- Chiffrement de tous les échanges (TLS 1.2 ou 1.3) et authentification mutuelle des postes par certificat.
- Confiance dans le serveur vérifiée par empreinte SHA-256 de l'autorité locale, sans exception de certificat.
- Clé de chaque poste non exportable, protégée par la puce TPM lorsque disponible.
- Codes d'enrôlement à usage unique, conservés uniquement sous forme d'empreinte, limités à 5 essais invalides par minute.
- Révocation appliquée immédiatement, y compris sur une connexion déjà ouverte.
- Données locales et mots de passe chiffrés par DPAPI ; dossiers de données réservés aux administrateurs et aux services.
- Comptes de base de données séparés : le compte applicatif ne peut pas modifier la structure.
- Administration du serveur limitée à la machine elle-même, protégée par jeton.
- Pare-feu ouvert uniquement au réseau local ; aucun port exposé sur Internet.

## 6. Difficultés rencontrées et solutions

| Difficulté | Solution |
|---|---|
| Le service perdait ses droits d'accès aux fichiers après identification de l'utilisateur de l'interface | Identification confinée dans une tâche séparée et contrôle systématique de l'identité du service |
| L'installateur ne reconnaissait pas Windows 11 (Windows Installer annonce Windows 8.1) | Lecture du numéro de version réel dans le registre |
| Un poste dont l'horloge retarde refusait le certificat du serveur | Certificat du serveur antidaté d'un jour |
| Le gestionnaire ne devait pas accéder directement à la base (règle d'architecture) | Préparation de la base confiée au serveur, secrets transmis sans être exposés |
| Module pare-feu de WiX sans messages en français | Traduction ajoutée au projet d'installateur |
| Tests d'interface perturbés par l'application déjà ouverte sur le poste | Tests isolés du démarrage de l'application |

## 7. Limites et travaux restants

- Le serveur ne gère encore qu'une organisation, un site et un groupe, sans comptes techniciens ni tableau de bord Web.
- Pas encore d'historique long des mesures, d'alertes ni de rapports.
- La mise à jour de l'agent avec conservation de l'enrôlement reste à vérifier sur un poste réel.
- Les logiciels ne sont pas encore signés numériquement : Windows affiche un avertissement à l'installation.
- Le déploiement Docker pour Linux, le serveur Cloud, la synchronisation et la maintenance à distance restent à réaliser.

## 8. Perspectives

1. Recette de l'agent Windows (tâche 4.12), qui clôt la phase 4.
2. Serveur local complet : historique des mesures et graphiques, alertes, organisations, sites et groupes multiples, comptes techniciens avec authentification forte.
3. Tableau de bord Web, puis serveur Cloud et synchronisation résiliente.
4. Maintenance à distance encadrée, tests de charge et de sécurité, signature du code, documentation utilisateur.
