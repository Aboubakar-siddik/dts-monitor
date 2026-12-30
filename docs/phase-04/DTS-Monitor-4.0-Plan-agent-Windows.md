# DTS Monitor · 4.0 — Plan de la phase 4 : agent Windows

**Version 0.1 · Proposition à valider avant tout développement.**
Références : conception de l’agent (2.2), contrat OpenAPI 0.2.0 (opérations Agent), dictionnaire 2.12 (6 tables SQLite du poste), sécurité (2.11), revue finale (2.12, réserves S2).

## 1. Objectif et périmètre

Livrer un agent Windows 11 qui collecte les données **P0**, les conserve durablement et les transmet de façon fiable, avec son service, son interface WPF et son enrôlement.

| Inclus en phase 4 (P0) | Reporté |
|---|---|
| Système, CPU (charge), mémoire, volumes (capacité, espace libre), débits réseau | Températures, utilisation GPU, santé SMART (P2, après qualification d’un composant capteurs) |
| Inventaire : système, processeur, mémoire, carte mère, BIOS, cartes graphiques (description), disques et volumes, interfaces réseau, logiciels installés | Latence et pertes réseau (P1), services, pilotes, programmes au démarrage (P1) |
| File SQLite durable, reprise après coupure, livraison par lots | Commandes distantes (P2, hors pilote) |
| Service Windows, canal local, interface WPF, enrôlement | Installateur EXE commercial (phase 10 ; script d’installation de développement en phase 4) |

**Règle de la feuille de route :** le serveur local n’existe pas encore. Les échanges réseau seront testés contre un **serveur de test contractuel**, intégré aux tests et clairement identifié comme tel. Aucune intégration réelle avec le serveur local ne sera annoncée avant la phase 5.

## 2. Décisions à valider avant de commencer

| Réf. | Sujet | Options | Recommandation |
|---|---|---|---|
| **A1** | Compte du service Windows | LocalSystem (tous les droits) ; compte de service virtuel `NT SERVICE\DtsMonitorAgent` (droits minimaux) | **Compte virtuel**, conformément à la conception 2.2. La tâche 4.3 mesure les données réellement accessibles ; tout droit supplémentaire sera justifié et documenté. |
| **A2** | Identité machine (réserve S2) | Bibliothèque tierce ; API de cryptographie intégrées à .NET 10 et Windows | **API intégrées** : clé non exportable dans le magasin de clés Windows, protégée par la puce TPM si elle est disponible ; demande de certificat (CSR) qui prouve la possession de la clé ; reprise par signature d’un défi. Aucune primitive cryptographique développée en interne. |
| **A3** | Confiance initiale dans le serveur | Ignorer le certificat (interdit) ; empreinte du certificat ou de l’autorité locale transmise hors bande avec le code d’enrôlement | **Empreinte vérifiée** : le technicien saisit ou colle l’empreinte affichée par le serveur ; l’agent refuse toute différence. |
| **A4** | Protection du cache SQLite | SQLCipher (composant tiers) ; droits d’accès au fichier et chiffrement applicatif des contenus avec DPAPI sous l’identité du service | **Droits d’accès + DPAPI** sous le compte du service, sans dépendance supplémentaire. Les clés privées restent hors de la base. |
| **A5** | Source des mesures | Compteurs de performance (noms localisés en français sur ce poste) ; API Windows et .NET | **API Windows et .NET** pour les mesures (CPU, mémoire, réseau, volumes) ; WMI/CIM pour l’inventaire. Évite les problèmes de compteurs localisés ou corrompus. |
| **A6** | Modèles d’échange C# | Client généré par Kiota (toutes propriétés facultatives, dépendances d’exécution) ; modèles écrits à la main | **Modèles écrits à la main** pour les 6 opérations de l’agent, sérialisés par System.Text.Json (génération de code). Leur conformité est vérifiée en faisant valider par les tests de contrat Ajv des exemples JSON produits par le code C#. |

## 3. Découpage en tâches

Chaque tâche est livrée avec ses tests, un commit et une courte note de résultat. Taille relative : S (petite), M (moyenne), L (grande). Aucun délai n’est engagé.

| Tâche | Contenu | Tests et critères de fin | Taille | Dépend de |
|---|---|---|---|---|
| **4.1 Domaine** | Observation (mesure, composant, unité, date UTC, qualité, valeur facultative), règles de qualité, lot local (identifiant stable, séquence, contenu), états de livraison, présence | Tests unitaires des invariants : valeur valide finie, aucune valeur si indisponible, pourcentage borné, date UTC, transitions de livraison autorisées | M | — |
| **4.2 Contrats** | Modèles C# des opérations Agent, sérialisation JSON générée | Exemples produits par C# validés par Ajv contre OpenAPI 0.2.0 ; test d’aller-retour JSON | S | 4.1 |
| **4.3 Collecteurs de mesures** | CPU (deux échantillons, pas de faux zéro au démarrage), mémoire, volumes, débits réseau par interface ; budget de temps et isolement des échecs par collecteur | Tests unitaires avec sources simulées ; tests d’intégration sur ce poste (valeurs plausibles, unités) ; matrice des droits sous le compte virtuel | M | 4.1 |
| **4.4 Collecteur d’inventaire** | Système, BIOS, carte mère, CPU, mémoire, GPU (description), disques physiques et volumes, interfaces, logiciels installés (registre 64 et 32 bits) ; couverture partielle ou complète ; détection des changements | Tests avec réponses WMI enregistrées ; test réel sur ce poste ; une donnée inaccessible est signalée, jamais inventée | L | 4.1 |
| **4.5 Planificateur** | Cadences configurables (30 s, 60 s, 5 min, 24 h), répartition aléatoire, aucun chevauchement, délais maximum, respect des bornes de politique | Tests avec horloge simulée : cadence, pas de double exécution, collecteur bloqué isolé | M | 4.3, 4.4 |
| **4.6 File SQLite durable** | Schéma des 6 tables du poste, migrations internes, écriture avant envoi, retrait après accusé uniquement, quotas, alerte avant saturation, protection selon A4 | Arrêt brutal simulé entre écriture et envoi ; reprise avec identifiants identiques ; quota atteint sans suppression silencieuse ; fichier illisible signalé | L | 4.1, 4.2 |
| **4.7 Livraison** | Client HTTPS mTLS, lots de 50 au maximum, résultat par lot, nouvelles tentatives espacées et aléatoires, respect de `Retry-After`, signe de vie séparé | Serveur de test contractuel : accusé perdu, accusé partiel, 429, 503, rejet, conflit ; aucun lot retiré sans confirmation | M | 4.6 |
| **4.8 Identité et enrôlement** | Clé non exportable, CSR, vérification de l’empreinte du serveur, demande d’enrôlement et reprise avec preuve, stockage de la configuration, renouvellement et révocation | Serveur de test contractuel : certificat invalide refusé avant saisie du code, réponse perdue sans double installation, révocation respectée | L | 4.2, A2, A3 |
| **4.9 Service Windows** | Hébergement, compte virtuel, arrêt ordonné, script d’installation de développement | Démarrage sans session ouverte, redémarrage du poste, fermeture de l’interface sans effet sur la collecte (installation du service : droits administrateur requis, action de votre part) | M | 4.5, 4.7 |
| **4.10 Canal local** | Canal nommé limité à la machine, messages versionnés, contrôle de l’identité Windows à chaque demande | Utilisateur standard : lecture de l’état seulement ; enrôlement réservé aux administrateurs ; refus même si l’interface est contournée | M | 4.9 |
| **4.11 Interface WPF** | MVVM, écrans Accueil, Performances, Diagnostic, Paramètres, assistant d’enrôlement, icône de zone de notification ; états « service arrêté », « donnée périmée », « non disponible » | Tests des modèles de vue ; vérification visuelle avec captures | L | 4.10 |
| **4.12 Recette de phase** | Scénarios T01 à T10 de la conception 2.2, mesure de consommation (CPU moyen < 1 %, mémoire < 150 Mio, mesure prolongée), rapport des limites | Rapport de recette ; les scénarios non réalisables (coupure de 30 jours) sont simulés et signalés comme tels | M | toutes |

Ordre proposé : 4.1 → 4.2 → 4.3 → 4.4 → 4.5 → 4.6 → 4.7 → 4.8 → 4.9 → 4.10 → 4.11 → 4.12. Les tâches 4.3 et 4.4 peuvent être menées en parallèle ; 4.8 attend les décisions A2 et A3.

## 4. Nouveaux paquets prévus

Tous sous licence MIT, vérifiés avant ajout.

| Paquet | Usage | Tâche |
|---|---|---|
| Microsoft.Data.Sqlite | File durable | 4.6 |
| Microsoft.Extensions.TimeProvider.Testing | Horloge simulée dans les tests | 4.5 |
| System.Management | Requêtes WMI/CIM d’inventaire | 4.4 |
| CommunityToolkit.Mvvm | Modèles de vue WPF | 4.11 |
| Microsoft.AspNetCore (cadre partagé, déjà dans le SDK) | Serveur de test contractuel dans les tests uniquement | 4.7, 4.8 |

## 5. Limites connues des API matérielles

- **Températures CPU et GPU :** WMI (`MSAcpi_ThermalZoneTemperature`) est souvent absent ou imprécis sur les portables et exige des droits élevés. Les composants capteurs avancés reposent sur un pilote noyau qui doit être qualifié (signature, alertes de sécurité Windows). Reporté en P2 ; en attendant, l’état « non disponible » sera affiché.
- **SMART :** l’accès dépend du contrôleur (NVMe, RAID, USB) et des droits ; reporté en P2.
- **Numéros de série :** souvent absents ou génériques (« To be filled by O.E.M. ») ; ils ne servent jamais d’identifiant.
- **Logiciels installés :** le registre de la machine ne couvre pas les installations propres à chaque profil utilisateur ni toutes les applications du Microsoft Store ; la couverture sera indiquée.
- **Charge CPU :** une mesure exige deux échantillons ; la première valeur après démarrage ou veille est marquée « en préparation ».

## 6. Ce qui ne sera pas affirmé à la fin de la phase 4

Le fonctionnement avec le vrai serveur local, la coupure Internet de 30 jours et les performances sur un parc ne seront pas déclarés validés : ils relèvent des phases 5, 8 et 10.
