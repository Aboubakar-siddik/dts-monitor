# DTS Monitor · 2.3 — Architecture détaillée du serveur local

**Version 0.2 · Option C retenue · Conception validée pour poursuivre en phase 2.4**
Références : cahier des charges, révision 4 ; architecture générale A1–A4 ; contrat de l’agent, phase 2.2. Document de conception sans code. Aucune capacité mesurée ni garantie de disponibilité à ce stade.

## 1. Rôle et limites

L’Edge est le serveur de référence du site pour les biens, les identités des agents, les mesures, les incidents et les droits locaux. Le réseau local doit suffire au fonctionnement quotidien, y compris pour ouvrir une nouvelle session, renouveler une identité et gérer un incident. Le Cloud est facultatif. Le pilote est en lecture seule vis-à-vis des postes : aucune commande distante.

**Topologie proposée :** un Edge par site autonome, un hôte physique ou virtuel par Edge. Un Edge peut gérer plusieurs périmètres autorisés, mais un poste n’a qu’un seul Edge actif. Un hôte unique n’assure pas la haute disponibilité. Un serveur partagé entre agences ne permet pas de garantir l’accès aux agences privées de leur liaison intersites.

### Client Windows natif et centralisation locale

Chaque PC supervisé reçoit une application de bureau Windows 11 en C# et WPF, sans navigateur ni interface Web embarquée. Le technicien saisit dans l’assistant le nom DNS ou l’IP du serveur local et son port, puis le code d’enrôlement après validation du certificat. Le service Windows du client assure la connexion et l’envoi des données, même si la fenêtre est fermée ou si aucune session n’est ouverte.

Un même serveur local reçoit les informations techniques autorisées de tous les postes enrôlés : identité du bien, inventaire matériel et logiciel, mesures de performance, stockage, interfaces réseau et capteurs disponibles. Il les conserve par équipement dans PostgreSQL, affiche la date et la qualité des dernières mesures et conserve les historiques. Une donnée non accessible reste signalée comme telle. Le client affiche son propre poste ; la vue consolidée du parc est réservée aux techniciens habilités sur le tableau de bord du serveur. Aucun accès Internet n’est requis.

### Composants et flux

```text
Console Windows WPF ─── HTTPS ───┐
Navigateur du LAN ───── HTTPS ───┴► API techniciens commune ─────────┐
Agent Windows ────── HTTPS/mTLS ─► API agents et enrôlement ───────────┤
                                                                       ▼
Gestionnaire Windows → état local des services              Métier Edge (NestJS)
                                                                       ↕
                                                          PostgreSQL local
                                                        ↙       ↓        ↘
                                                 Alertes    Agrégats    File export
                                                    ↓                       ↓
                                            Notifications LAN       Cloud facultatif
```

L’application Web React est fournie avec le serveur, polices et ressources comprises. Les traitements utilisent les mêmes règles métier que l’API. La séparation du dessin représente les responsabilités, pas une obligation de créer un conteneur par module. La base reste privée ; les agents, les navigateurs et le Cloud n’y accèdent jamais directement.

## 2. Un seul produit, deux distributions

| Fonction | Windows natif | Linux Docker |
|---|---|---|
| Cible du pilote | Windows Server 2022 et 2025 avec Expérience de bureau | Hôte Linux maintenu, Docker Engine et Compose qualifiés |
| Livraison | Installateur graphique EXE signé, lot hors ligne complet, sans Docker, WSL ou VM Linux | Images versionnées, description Compose, lot d’import hors ligne et contrôle d’intégrité |
| Exécution | Services Windows pour API, traitements et PostgreSQL ; hébergement des processus Node.js à qualifier | Conteneurs pour entrée HTTPS, API, traitements et PostgreSQL ; réseau interne pour les échanges privés |
| Administration | Console WPF sur le serveur ou un poste Windows du LAN, navigateur LAN et diagnostic local du serveur | Console WPF sur un poste Windows du LAN ou navigateur ; aucun bureau graphique Linux requis |
| Persistance | Données et configuration distinctes du répertoire des programmes, droits dédiés | Volumes persistants pour données et identité, indépendants du cycle des conteneurs |
| Contrat commun | Versions applicatives, politiques, migrations, règles métier et tests identiques | Même contrat que Windows, pas de fonctionnalité réservée à une distribution |

**Réserve :** Windows 11 Pro demeure une cible d’étude pour l’hébergement, pas une offre de production sans confirmation des droits d’usage. L’agent Windows 11 n’est pas concerné par cette réserve. Server Core ne fait pas partie du premier lot graphique. Le composant d’entrée HTTPS natif Windows sera qualifié avant le gel des dépendances ; Nginx reste candidat sous Linux.

### Installation initiale et démarrage

1. Vérifier l’édition, la signature du lot, les droits d’installation, l’espace disponible, les conflits de ports et l’existence de données antérieures. Proposer réparation ou mise à niveau si une installation est détectée. Ne jamais écraser une base existante.
2. Choisir un nom interne ou une IP stable, les emplacements de données et de sauvegardes, le certificat correspondant et la source de confiance locale. Ne pas demander aux utilisateurs d’ignorer les avertissements TLS. Une installation sans annuaire doit être possible.
3. Initialiser l’identité unique de l’Edge et la base dédiée. Une seule opération de migration peut être active. Vérifier la disponibilité réelle de la base et la compatibilité du schéma avant d’autoriser les écritures.
4. Créer le premier administrateur par activation locale à usage unique, sans mot de passe commun. Enregistrer un second facteur utilisable hors Internet et préparer une procédure de récupération contrôlée. Créer l’organisation, le site, le groupe et la politique initiale. Le rattachement au Cloud est facultatif.
5. Vérifier l’ouverture depuis un second poste du LAN, l’enrôlement d’un poste autorisé, le premier lot confirmé et la création d’une sauvegarde hors hôte. Aucun client ne doit contacter Internet pour charger le tableau de bord.
6. Au redémarrage, distinguer « processus démarré », « service prêt » et « fonctionnement dégradé ». Reprendre les tâches interrompues. Une panne Cloud ne doit pas rendre l’API locale indisponible. Une base indisponible interdit en revanche de confirmer les nouvelles écritures.

**Mise à niveau :** vérifier version, signature, espace et sauvegarde restaurable avant migration. Maintenir la compatibilité de transition avec la version précédente de l’agent. Prévoir une fenêtre de maintenance et une procédure de retour tenant compte du schéma de données. Une désinstallation conserve par défaut les données ; leur effacement exige une décision distincte.

## 3. Option C — deux interfaces pour le même parc

**DTS Monitor Console** est une application Windows native C# et WPF, indépendante de l’agent installé sur les PC supervisés. Elle ne lance ni navigateur ni vue Web embarquée pour les parcours métier. Prévoir une installation avec le serveur Windows ou séparément sur un poste de technicien Windows 11. Installer la console ne crée ni second Edge ni agent de collecte. Le technicien sélectionne l’adresse HTTPS de l’Edge, vérifie le site et s’authentifie avec son compte nominatif. Aucune session de bureau sur l’hôte serveur n’est nécessaire.

**Fonctions communes à la console et au Web :** configuration initiale autorisée, organisations, sites, groupes, enrôlement, recherche, fiches, inventaire, graphiques, incidents, rapports, utilisateurs, paramètres et état de synchronisation. Les deux interfaces suivent la même progression P0/P1/P2. Les fonctions d’exploitation propres à l’hôte restent séparées. Un opérateur peut par exemple ouvrir une alerte sur la console, l’attribuer à un technicien et retrouver cette même affectation sur le Web.

**Cohérence :** l’Edge applique les autorisations et valide les écritures pour les deux interfaces. Elles relisent la même version de la fiche après confirmation. En cas de modification concurrente, signaler le conflit, afficher la version courante et demander une nouvelle décision plutôt que d’écraser silencieusement la première. Les traces indiquent l’auteur, le périmètre, l’opération et l’interface utilisée. Si l’Edge devient inaccessible, dater la dernière vue et suspendre les modifications ; aucune opération n’est présentée comme réussie sans confirmation. Une coupure Internet seule ne doit pas empêcher ces parcours locaux.

| Espace | Fonctions | En cas de panne |
|---|---|---|
| DTS Monitor Console WPF | Administration complète du parc sur Windows sans navigateur ; aucune connexion directe à la base | Indiquer le dernier état connu et distinguer indisponibilité de l’Edge et panne Cloud. |
| Server Manager WPF | État local des services, version, disponibilité de la base, espace libre, diagnostic expurgé, dernière sauvegarde connue, ouverture du Web ; actions d’exploitation selon droits Windows | Lit l’état des services sans dépendre de l’API. Si la base ne répond pas, indique « inconnu » pour les chiffres du parc, jamais zéro. Ne permet pas de contourner les droits métier. |
| Dashboard Web commun | Vue générale, organisations et sites, parc, incidents, historique, utilisateurs, paramètres, sauvegardes et synchronisation. Présenter le site actif et la fraîcheur des données | Signaler l’heure du dernier rafraîchissement. Sans flux d’événements, revenir à des lectures périodiques. Si le serveur entier est arrêté, aucun écran distant ne peut garantir son état actuel. |

Prévoir un écran « Santé du serveur » qui sépare l’état du stockage, des sauvegardes, des collecteurs, du traitement des incidents et de la liaison Cloud. L’absence de configuration Cloud est un état normal, différent d’une synchronisation en échec.

## 4. Modules métier et sécurité

**Monolithe modulaire NestJS avec processus de traitement séparé.** Chaque module contrôle ses écritures. Les adaptateurs Windows et Linux gèrent les particularités du système. PostgreSQL porte l’état persistant des tâches ; Redis et TimescaleDB ne sont pas requis pour le pilote.

| Module | Responsabilité et invariant |
|---|---|
| Identités et droits | Comptes locaux, MFA, sessions, périmètres et révocations. Les droits d’administration Cloud ne donnent aucun accès local implicite. |
| Parc et rattachements | UUID du bien distinct de l’installation, numéros réservés, historique daté, rapprochement humain des doublons potentiels. |
| Enrôlement | Codes temporaires liés à un groupe, preuve de possession, identité individuelle, renouvellement local et refus des identités révoquées. |
| Politiques | Distribution des versions autorisées, suivi de leur application réelle et conservation de la dernière politique valide. |
| Télémétrie | Contrôle des lots, unités et horodatages, qualité, enregistrement durable, présence actuelle distincte des données historiques. |
| Incidents | Règles versionnées, évaluation locale, déduplication, prise en charge, résolution, maintenance et escalade. |
| Rapports et tableaux de bord | Lectures filtrées par droits, pagination, agrégats par période, flux d’actualisation du navigateur limité au périmètre courant. |
| Exploitation et audit | État des tâches, sauvegardes, mises à niveau, journal des décisions et opérations sensibles, sans codes, clés ou secrets. |
| Synchronisation facultative | Sélection des champs exportables, file d’attente, suivi des confirmations et visibilité des écarts, sans bloquer l’ingestion. |

**Séparation des entreprises :** déterminer le périmètre à partir de l’identité authentifiée et du rattachement enregistré, pas d’un identifiant envoyé par le client seul. Vérifier les références entre objets, les lectures, exports, flux Web, tâches de fond et journaux. Prévoir une deuxième barrière par politiques PostgreSQL et comptes applicatifs non propriétaires. Les migrations utilisent des droits distincts. Tester les changements de contexte et la réutilisation des connexions.

**Accès réseau :** HTTPS avec TLS 1.2 au minimum, 1.3 préféré. Séparer les accès humains, la première inscription et les agents authentifiés par certificat. L’Edge valide ou reçoit d’une entrée de confiance l’identité vérifiée ; aucun en-tête fourni librement ne suffit. Limiter les tentatives, les tailles des lots et les débits par identité. Seul l’Edge initie la connexion Cloud. Aucune exposition directe du LAN sur Internet.

## 5. Contrat de fiabilité avec l’agent

### Enrôlement et reprise

Après validation TLS, vérifier le code temporaire et le périmètre. La consommation du code et l’enregistrement de la demande sont atomiques. Conserver l’état d’émission de l’identité et la référence de la demande. Si la réponse se perd, reprendre la demande après preuve de possession de la même clé, sans réutiliser le code pour une nouvelle machine. Ne jamais créer un second bien uniquement à cause d’un délai de réponse.

### Réception des mesures

1. Vérifier l’identité actuelle, le rattachement, la version et la qualité de chaque lot. Isoler un lot invalide sans faire échouer les autres lots indépendants.
2. Pour chaque lot recevable, inscrire dans une transaction son identité stable, les observations et le travail durable à effectuer. Conserver une empreinte du contenu pour distinguer un renvoi identique d’une réutilisation incohérente du même identifiant.
3. Répondre seulement après validation durable de la transaction. Donner un résultat par lot : accepté, déjà enregistré, à réessayer ou rejeté avec motif. Jamais de confirmation globale d’une plage comportant un trou. Un rejet n’est pas une confirmation de stockage.
4. Si l’accusé se perd, un renvoi identique reçoit la confirmation antérieure sans nouvelle mesure ni déclenchement d’un second incident. Un même identifiant avec un contenu différent déclenche un signalement d’intégrité, sans remplacement silencieux.
5. Prioriser le contact courant et les mesures récentes tout en réservant du débit au retard. Un ancien lot ne rétablit pas la présence, n’écrase pas une observation plus récente et ne transforme pas un incident historique en nouvelle urgence.

**Point de conception PostgreSQL :** la contrainte d’unicité d’une table partitionnée doit inclure la clé de partitionnement. Ne pas dédupliquer les lots par leur seule date de réception. Prévoir un registre de réception distinct des partitions temporelles, avec unicité par installation et lot dans le bon périmètre. La conservation de ce registre doit couvrir toute la fenêtre de rejeu admise ; au-delà, traiter le lot par rapprochement explicite. Tester un renvoi à cheval sur deux partitions.

## 6. Présence et incidents

Avec un signe de vie attendu toutes les 30 secondes, proposer un retard après 90 secondes et un agent hors ligne après 180 secondes. Adapter ces délais à la cadence effective. Le serveur mesure le délai depuis un contact actuel authentifié. L’état physique du PC reste distinct. Après indisponibilité de l’Edge, ouvrir une période de réobservation plutôt que créer immédiatement un incident par poste.

**Exemple fonctionnel :** un CPU dépasse 90 % pendant cinq minutes avec assez de mesures valides. Créer un incident actif unique par organisation, bien, règle et composant. La prise en charge ne vaut pas résolution. Un retour sous 80 % pendant cinq minutes permet le rétablissement. Une mesure manquante ne ferme pas l’incident. Une maintenance approuvée peut suspendre les notifications sans effacer les observations. Les seuils restent configurables.

La mise à jour d’un incident et la demande de notification sont enregistrées ensemble. Une indisponibilité du courrier électronique ne masque pas l’incident local. Après reprise, ne pas envoyer une urgence périmée si le problème est déjà résolu. Les traitements redémarrés doivent pouvoir reprendre une tâche sans dupliquer son effet métier. L’envoi externe ne peut pas être garanti unique si le destinataire ne prend pas en charge la déduplication.

## 7. Stockage, autonomie et dimensionnement

| Domaine logique | Stratégie candidate |
|---|---|
| Parc, comptes, politiques, affectations | Tables relationnelles, contraintes de périmètre et historique daté. |
| Observations brutes | Partitionnement temporel PostgreSQL natif ; 30 jours glissants. Prévoir les arrivées tardives et les horloges incorrectes. |
| Agrégats et incidents | Agrégats de cinq minutes, couverture et lacunes visibles, conservation proposée de 12 mois ; incidents et audit 24 mois. |
| Réceptions et tâches | Registre de déduplication, suivi des tentatives, échéances et tâches bloquées. Séparer les ressources consacrées aux alertes et au rattrapage. |
| Export Cloud | Données autorisées conservées indépendamment de la purge des mesures sources, jusqu’à confirmation durable. Si le Cloud n’a jamais été activé, ne pas créer une file infinie. |

**Hypothèses par site, pas un dimensionnement matériel définitif :** un lot de performance de 2 ko par minute et un agrégat exportable par poste toutes les cinq minutes, hors signes de vie, inventaires et incidents.

| Parc | Lots par jour | Charge utile brute sur 30 jours | Agrégats en attente après 30 jours |
|---:|---:|---:|---:|
| 10 postes | 14 400 | 0,864 Go | 86 400 |
| 100 postes | 144 000 | 8,64 Go | 864 000 |
| 500 postes | 720 000 | 43,2 Go | 4 320 000 |

Pour 500 postes, réserver une capacité cible de \(500 \times 288 \times 37 = 5\,328\,000\) agrégats, plus les autres événements. Les 37 jours représentent une marge de capacité et non un délai d’effacement. Pour absorber 30 jours de retard en sept jours tout en continuant à produire, le débit utile moyen doit atteindre au moins \(1 + 30/7 \approx 5{,}29\) fois le flux moyen produit, hors réessais. Mesurer les tailles réelles, index, journaux de transactions, espace de migration, sauvegardes et marge libre avant de recommander un disque ou un lien réseau.

Surveiller le volume libre, l’âge du plus ancien événement, la croissance des files et la dernière sauvegarde réussie. Si la capacité devient critique, différer les traitements non essentiels et avertir l’exploitant. Si l’écriture devient impossible, ne pas confirmer les lots ; l’agent conserve alors les données dans les limites de son cache de 24 h. L’objectif de 30 jours exige un Edge et un LAN opérationnels ainsi qu’un stockage correctement provisionné.

## 8. Sauvegarde et restauration

**Objectifs à mesurer :** perte maximale d’une heure de données validées en cas de sinistre de l’hôte et retour en service en moins de quatre heures. Une coupure Internet seule ne doit entraîner aucune perte dans la capacité prévue. Un sinistre détruisant l’Edge après confirmation aux agents est différent : les lots déjà confirmés ne sont pas nécessairement encore disponibles sur les PC.

- Conserver une sauvegarde physique de référence PostgreSQL et une chaîne continue des journaux de transactions sur un support indépendant du serveur et accessible sans Internet. Prévoir une copie chiffrée protégée contre la modification. Vérifier la continuité de la chaîne, y compris en faible activité. Une sauvegarde quotidienne seule ne suffit pas.
- Inclure configuration, état des migrations, identité de l’Edge, autorités de confiance et éléments autorisés de récupération des clés, avec gestion séparée des secrets. Un volume Docker, une copie de fichiers d’une base active ou la réplication Cloud ne remplacent pas cette sauvegarde.
- Sur sinistre, isoler l’ancien hôte avant d’activer un remplaçant. Restaurer sur un hôte compatible hors réseau de production. Contrôler le schéma, les rattachements, les droits, les révocations et les suppressions intervenues depuis la sauvegarde. En cas de doute sur les identités, suspendre leur utilisation jusqu’à vérification.
- Rapprocher les confirmations déjà reçues, vérifier la cohérence des incidents et de la file, puis rouvrir la collecte locale avant la synchronisation. Mesurer la durée et les éventuelles lacunes. Exercice trimestriel proposé sur les deux distributions. Ne pas supposer qu’une sauvegarde physique Windows est utilisable telle quelle sous Linux : migration interplateforme à qualifier séparément.

## 9. Plan de recette — aucun test exécuté

| ID | Scénario | Résultat attendu |
|---|---|---|
| E01 | Installation Windows hors ligne puis redémarrage sans session | Services prêts, accès depuis un autre PC ; le gestionnaire signale une panne API indépendamment du Web. |
| E02 | Déploiement Linux hors ligne et recréation des conteneurs | Identité, base et configuration conservées ; aucune dépendance à un registre en ligne. |
| E03 | Enrôlement interrompu puis reprise, révocation et réenrôlement | Une seule installation active attendue ; ancienne identité refusée. |
| E04 | Lot partiel, panne avant validation, puis perte de l’accusé après validation | Aucun faux succès, aucun doublon, y compris lors d’un changement de partition. |
| E05 | Coupure Internet continue de 30 jours, dont renouvellement local et nouvelle connexion MFA au dernier jour | Alertes, inventaire, droits et sauvegarde restent disponibles. Vérifier la file et la reprise Cloud après livraison de la synchronisation en phase 8. |
| E06 | Arrêt de la base, indisponibilité du stockage puis reprise | Absence de confirmation indue, visibilité du mode dégradé et rattrapage sans fausses urgences. |
| E07 | Changement d’organisation avec recherche, export, notifications et tâches différées | Aucune donnée hors périmètre, contrôle sur chaque opération. |
| E08 | Mesures absentes, anciennes ou oscillantes, reprise du serveur | Aucune résolution artificielle ni multiplication des incidents ; fraîcheur visible. |
| E09 | Charge progressive de 10, 100 puis 500 agents, 20 lecteurs simultanés | Cibles au 95e percentile : page courante sous 2 s, mesure visible sous 10 s après réception, incident sous 30 s après confirmation de la condition. Mesurer aussi en reprise. |
| E10 | Restauration hors hôte, contrôle des identités, des événements et des sauvegardes | Mesurer la perte et le temps de reprise contre les objectifs ; ne pas déclarer la conformité avant démonstration. |
| E11 | Mise à niveau interrompue et reprise avec un agent de version précédente | Pas de schéma partiellement servi ; retour documenté et conservation des données. |
| E12 | Enrôler deux PC Windows 11 depuis leur application native sans ouvrir de navigateur sur les clients. Fermer les deux fenêtres et déconnecter une session, Internet coupé mais LAN actif | L’Edge présente deux fiches distinctes avec des mesures qui continuent de s’actualiser. Chaque client ne voit que ses propres informations et retrouve le dernier envoi confirmé à la réouverture. |
| E13 | Sur les deux distributions, Internet coupé, utiliser la console WPF seule puis le Web depuis un autre poste | Consulter une fiche et traiter un incident sans navigateur depuis WPF. Retrouver la décision sur le Web ; vérifier le trajet inverse sans doublon. |
| E14 | Tester le même compte restreint et une modification simultanée d’un incident dans les deux interfaces | Même périmètre et mêmes refus. La seconde modification obsolète est signalée et n’écrase pas la première. |
| E15 | Rendre l’API indisponible pendant une opération | Aucune fausse confirmation. Après reconnexion, vérifier l’état réel avant de proposer une nouvelle tentative. Le diagnostic local du serveur Windows reste accessible. |

## 10. Références et validation

- Microsoft : [Server Core et Expérience de bureau](https://learn.microsoft.com/fr-fr/windows-server/get-started/install-options-server-core-desktop-experience).
- Docker : [ordre de démarrage et disponibilité](https://docs.docker.com/compose/how-tos/startup-order/) ; [volumes Compose](https://docs.docker.com/reference/compose-file/volumes/).
- PostgreSQL 17 : [partitionnement et limites d’unicité](https://www.postgresql.org/docs/17/ddl-partitioning.html) ; [archivage continu et restauration à un instant donné](https://www.postgresql.org/docs/17/continuous-archiving.html).

**Orientations retenues :** B1 — un cœur NestJS commun et deux distributions ; B2 — PostgreSQL partitionné et registre de réception distinct, sans Redis ni TimescaleDB obligatoires ; B3 — traitements séparés et priorité aux opérations locales ; B4 — conservation hors hôte et restauration contrôlée. Les objectifs de capacité et de reprise ne sont pas des engagements commerciaux avant mesure. Étape autorisée : 2.4, architecture Cloud. Les contrats d’API et le modèle physique détaillé restent réservés aux sous-phases prévues.
