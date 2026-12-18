# PC Sentinel — Étude préalable et cahier des charges

**Phase 1 · Version 0.1 · Révision 4 · Option C retenue en conception 2.3**

Ce document décrit le produit cible. Il ne constate aucune fonctionnalité livrée. Les essais sont des critères de recette à exécuter ultérieurement. Aucun développement n'est engagé.

### Cadrage issu des six réponses du porteur de projet

- **Postes supervisés :** Windows 11 uniquement. La première qualification x64 est proposée ; les autres architectures ne sont pas présumées compatibles.
- **Serveur local :** deux distributions obligatoires dès le pilote : installateur graphique EXE natif sous Windows, sans Docker, WSL ni VM Linux, et déploiement Docker sous Linux. Le premier mode remplace la proposition de VM sous Windows.
- **Interfaces graphiques (option C) :** le client Windows natif affiche son propre poste. Les techniciens disposent d'une console Windows native complète et d'un tableau de bord Web pour gérer le parc, quel que soit le système hôte de l'Edge. Le gestionnaire technique local du serveur Windows reste distinct de la gestion du parc.
- **Dimensionnement confié à l'équipe :** commencer par 10 postes Windows 11, étendre à 100 sur un site pilote, puis qualifier 500 postes par Edge et 5 000 au total. Ce sont des cibles de test, pas des effectifs clients ni des performances garanties.
- **Commercialisation auprès d'autres entreprises :** distribution installable chez le client, sans présumer un modèle SaaS. Prévoir isolation des clients, revue des licences de redistribution, mises à jour signées hors ligne, politique de support et restitution des données en fin de contrat. Aucun accès fournisseur permanent par défaut.
- **Infrastructure de départ :** aucune infrastructure préexistante déclarée. Ne pas exiger d'annuaire, de domaine public ni de VPS pour le pilote local. Prévoir un hôte à fournir, un LAN, la résolution locale ou une IP stable, la confiance TLS, l'heure locale fiable et une sauvegarde indépendante de l'hôte. Le Cloud viendra ultérieurement.
- **Autonomie exigée :** 30 jours consécutifs sans Internet, Edge et LAN opérationnels. L'objectif couvre les données attendues et les opérations locales ; il ne vaut pas pour 30 jours de panne du serveur local.

## 1. Besoin et périmètre

Une équipe locale doit pouvoir gérer son parc même si Internet tombe. Une équipe centrale doit pouvoir comparer les sites de plusieurs entreprises sans confondre leurs données ni présenter comme actuelle une information périmée. Le premier résultat utile est la détection locale d'un incident, son traitement par un technicien habilité et la conservation d'un historique fiable, avant toute dépendance au Cloud.

**Unité d'autonomie : le serveur local (Edge) et les postes qui peuvent le joindre.** Une agence coupée du siège ne garde son tableau de bord que si elle dispose de son propre Edge ou d'un lien encore fonctionnel vers un Edge partagé. Une panne de l'Edge est différente d'une panne Internet : dans le premier cas, les agents mettent en attente, mais le tableau de bord local et les nouvelles alertes serveur sont indisponibles sans dispositif de secours.

**Périmètre cible :** équipements autorisés, Windows en premier, inventaire manuel des autres matériels, supervision, alertes, maintenance encadrée, pilotage multisite. Hors périmètre initial : agents macOS/Linux, disponibilité continue en cas de panne matérielle de l'Edge, découverte active du réseau, surveillance de l'activité personnelle et contrôle distant sans autorisation. La sauvegarde de PC Sentinel ne remplace pas celle des fichiers des postes.

**Priorités :** P0 = indispensable au pilote local ; P1 = cible de généralisation multisite ; P2 = capacités spécialisées, conditionnées par compatibilité et autorisations. Le pilote n'est pas une version prête à généraliser.

### Parcours de référence

1. L'administrateur crée DTS SARL, l'agence de Garoua et le groupe Comptabilité. Il délègue l'enrôlement sur ce groupe.
2. Un technicien rattache un PC, reçoit le numéro GAR-PC-0001 et imprime son étiquette. Un changement de carte réseau ne crée pas un deuxième équipement.
3. Le disque système manque durablement d'espace. Un incident est ouvert localement, même sans Internet. Un technicien le prend en charge et consigne son intervention.
4. Après rétablissement, le Cloud reçoit l'ouverture et la résolution dans le bon ordre logique. Il ne déclenche pas une deuxième intervention pour l'incident déjà résolu.
5. Lors du transfert du PC vers la Direction, son historique d'affectation reste consultable selon les habilitations. Une réinstallation de l'agent ne réattribue pas automatiquement le bien à un autre utilisateur.

## 2. Acteurs et permissions

Chaque permission combine une opération, un périmètre et, si nécessaire, une durée. Refus par défaut. Contrôle côté serveur pour les listes, fiches, historiques, flux temps réel, exports et tâches de fond. Un rôle Cloud n'accorde pas automatiquement un rôle local.

| Acteur | Opérations permises dans son périmètre | Limites par défaut |
|---|---|---|
| Administrateur de plateforme Cloud | Créer ou suspendre des organisations, rattacher les Edge, suivre la santé du service | Pas d'accès implicite aux données techniques nominatives ni aux postes clients |
| Administrateur d'organisation | Gérer sites, politiques, conservation, délégations, partages Cloud et rapports | Aucun droit sur une autre entreprise ; maintenance privilégiée distincte |
| Administrateur local | Configurer son Edge, groupes, agents, certificats, alertes et comptes locaux délégués | Ne peut élargir son périmètre ni imposer un transfert Cloud non autorisé |
| Gestionnaire de parc | Créer des biens, gérer affectations, tags, étiquettes, mouvements et réforme | Pas de commande ni de gestion des rôles |
| Technicien N1 | Lire les fiches autorisées, traiter les incidents, consulter les diagnostics non sensibles | Enrôlement uniquement sur délégation ; pas de modification système |
| Technicien N2 | Diagnostics approfondis, demandes d'intervention, opérations explicitement accordées | Pas d'auto-approbation des actions sensibles ; pas de droit global permanent |
| Approbateur | Accepter ou refuser une demande précise, pour une durée limitée | L'approbation ne donne pas le droit d'exécution |
| Responsable ou lecteur | Consulter indicateurs et rapports autorisés | Pas de données individuelles sensibles ni d'export détaillé par défaut |
| Auditeur | Consulter traces, décisions et historique d'habilitation ; export spécifique sur autorisation | Lecture seule ; pas de suppression de traces |
| Utilisateur du poste | Voir l'état local, accepter ou refuser une assistance interactive | Pas d'accès au parc ni de modification de la politique |
| Exploitant sauvegarde | Lancer et vérifier les sauvegardes ; restaurer après approbation | Pas d'exploitation libre des données sauvegardées |
| Agent Windows | Publier ses données, consulter sa politique et attester son état | Uniquement sa propre identité et son Edge de rattachement |
| Service Edge | Synchroniser ses périmètres explicitement rattachés | Ne peut publier au nom d'un autre Edge ni administrer le Cloud |

MFA obligatoire pour les administrateurs et les opérations sensibles. Un technicien multi-entreprises doit choisir un contexte explicite ; le changement est visible et tracé. Les exports et lectures sensibles sont des droits séparés. Réviser périodiquement les habilitations et retirer les droits à la fin d'une mission.

## 3. Exigences fonctionnelles et critères de recette

| ID · priorité | Module et obligation | Résultat vérifiable |
|---|---|---|
| F01 · P0 | Identité et accès : utilisateurs, rôles, groupes de droits, MFA local, sessions, désactivation, récupération hors Internet | Un administrateur habilité ouvre une nouvelle session sans Internet ; un compte désactivé localement perd l'accès |
| F02 · P0 | Organisation → site → groupe → équipement. Création, édition, déplacement autorisé, archivage et suppression contrôlée. Tags multiples | Le déplacement ne réécrit pas les affectations passées ; la suppression d'un parent non vide impose le traitement de ses enfants |
| F03 · P0 | Enrôlement assisté : nom DNS ou IP, port, certificat, code temporaire, rattachement, identité et démarrage automatique | Un code expiré, réutilisé ou hors périmètre est refusé ; une réponse perdue ne crée pas deux agents |
| F04 · P0 | Cycle agent : installation, version, dernière activité, mise en cache, reconnexion, rotation, révocation, réenrôlement et retrait | L'ancienne identité révoquée localement ne peut plus envoyer de données ; le bien conserve son historique |
| F05 · P0 | Parc : création manuelle, UUID, numéro lisible, responsable, statut, recherche par nom, numéro, série, MAC ou tag ; rapprochement contrôlé | Deux enrôlements simultanés produisent deux numéros différents ; une série identique déclenche une vérification, pas une fusion |
| F06 · P1 | Étiquettes : QR, impression individuelle ou en planche, recherche par scan, réimpression | Le QR identifie le bien sans secret ni donnée personnelle ; sa lecture ne dispense pas d'authentification |
| F07 · P0 | Inventaire système, processeur, mémoire, carte mère, BIOS, réseau, volumes, disques et logiciels de base ; suivi des changements | Une collecte partielle conserve les dernières valeurs connues avec leur date et leur qualité ; le changement est historisé |
| F08 · P0/P2 | Mesures CPU, RAM, espace et débits en P0 ; GPU, températures et santé matérielle approfondie en P2 | Une température absente n'est ni zéro ni un indicateur de bonne santé ; un collecteur en échec ne bloque pas les autres |
| F09 · P1 | Applications au démarrage, services, pilotes, processus à la demande, variations d'inventaire | La fiche distingue les logiciels de la machine de ceux d'un profil non accessible ; aucun argument de commande n'est collecté par défaut |
| F10 · P0 | Présence, santé et maintenance : vues séparées, fraîcheur, cause, début et fin planifiée de maintenance | Un agent silencieux ne suffit pas pour déclarer le PC éteint ; une maintenance n'efface pas les mesures |
| F11 · P0 | Alertes : règles configurables, durée, répétition, retour à la normale, criticité, déduplication et calendrier | Une surcharge prolongée crée un incident unique ; une oscillation brève n'entraîne pas une cascade d'alertes |
| F12 · P0/P1 | Incidents : ouverture, attribution, prise en charge, commentaire, résolution, clôture, réouverture, escalade. Notification locale puis courriel ou intégration autorisée | L'incident reste visible si le canal externe est indisponible ; le retard de notification est tracé |
| F13 · P0 | Dashboard local, filtres, fiche PC et séries 1 h, 24 h, 7 j, 30 j et période libre dans la rétention | Un point manquant apparaît comme une lacune ; l'unité, le fuseau, la date et le niveau d'agrégation sont affichés |
| F14 · P1 | Cartes organisationnelle, géographique et réseau. Position des sites autorisée ; nœuds manuels ou inventoriés, liens attestés | Chaque lien possède source et date ; deux PC du même sous-réseau ne sont pas reliés par déduction |
| F15 · P1 | Rapports par période et périmètre : parc, capacité, incidents, couverture, changements et disponibilité observée ; exports CSV et PDF | Les totaux respectent les filtres ; les périodes sans preuve sont exclues du temps de disponibilité connu et affichées séparément |
| F16 · P1 | Console Cloud : plusieurs organisations, état des Edge, politiques, utilisateurs, alertes et historiques autorisés | Une coupure d'agence affiche la dernière synchronisation et non une panne simultanée de tous ses PC |
| F17 · P1 | Synchronisation différée, lots, accusés, reprise, conflits, contrôle du périmètre partagé et suivi des erreurs | Après interruption et renvoi du même lot, chaque événement métier n'a qu'un effet ; les rejets sont identifiables |
| F18 · P2 | Maintenance : demande motivée, autorisation, délai, consentement si requis, exécution encadrée, résultat et journal | Une action expirée ou refusée n'est pas exécutée, y compris après reconnexion ; aucun effet n'est présumé réussi |
| F19 · P0 | Paramètres : fréquences, rétention, seuils, groupes, notifications, fuseaux, quotas et politique de collecte | Une configuration invalide est rejetée ; la version effective et les écarts d'application sont visibles |
| F20 · P0 | Audit : connexions, droits, enrôlement, consultation sensible, export, intervention, synchronisation, restauration et suppression | Chaque opération porte auteur, périmètre, cible, heure, décision, résultat et référence de corrélation, sans secret |
| F21 · P0 | Sauvegarde, vérification, restauration isolée, suivi de l'espace, santé interne des services | Une restauration sur environnement vierge restitue les liens entre biens, agents, incidents et historique |
| F22 · P1 | Mises à jour signées, lots pilotes, compatibilité, suspension et reprise ; import local contrôlé hors Internet | Une mise à jour non authentifiée est refusée ; une version défectueuse n'est pas généralisée |
| F23 · P1 | Gestion du cycle des données : minimisation, purge, anonymisation si applicable, export et fin de contrat | Le retrait d'une organisation arrête les flux ; une restauration ancienne ne doit pas republier des données déjà supprimées |
| F24 · P0 | Interface client Windows 11 : assistant d'enrôlement, état du service et de la connexion, identité du poste, mesures locales et dernier envoi confirmé | La fermeture de la fenêtre ou la déconnexion de l'utilisateur n'interrompt pas la collecte. Le client ne donne pas accès aux autres PC |
| F25 · P0 | Gestion complète du parc dans une console Windows WPF sans navigateur et dans le tableau de bord Web du LAN. Configuration initiale, mêmes fonctions métier et permissions par version, API HTTPS commune sur Edge Windows et Linux. Diagnostic local indépendant sur le serveur Windows | Sans Internet, retrouver le même PC depuis les deux interfaces, traiter un incident dans l'une et vérifier sa mise à jour dans l'autre. Le gestionnaire Windows signale une panne même si l'API ne répond pas |
| F26 · P0 | Serveur Windows : installateur EXE graphique signé, utilisable hors ligne, avec prérequis redistribuables, contrôle des ports et du stockage, configuration TLS et installation des services | Sur un hôte Windows pris en charge, installation sans Docker ni VM, redémarrage sans session ouverte, accès au tableau de bord depuis un autre PC. Une mise à niveau préserve les données |
| F27 · P0 | Serveur Linux : images Docker versionnées, configuration Compose et stockage persistant ; prévoir un lot importable hors ligne | Sur un hôte Linux équipé de Docker et Compose, déploiement sans bureau graphique ni accès à un registre en ligne avec le lot hors ligne. La recréation des conteneurs conserve les données et l'identité de l'Edge |

### 3.1 Contrat fonctionnel de collecte

| Domaine | Données attendues | Particularités |
|---|---|---|
| Système | Nom, édition et version Windows, fabricant, modèle, série, date d'installation et version de l'agent, identifiants du bien et de l'installation | Une machine virtuelle peut présenter des champs génériques ou dupliqués |
| CPU et mémoire | Fabricant, modèle, cœurs, processeurs logiques, fréquence, charge, température ; mémoire physique totale, utilisée, disponible et pourcentage | Distinguer valeur nominale et instantanée ; préciser la définition de mémoire disponible |
| Carte mère et firmware | Fabricant, modèle, série si lisible, version BIOS/UEFI | Ne pas confondre série du châssis et série de carte mère |
| GPU | Fabricant, modèle, mémoire dédiée ou partagée, utilisation, température par adaptateur | Signaler les pilotes et mesures non pris en charge |
| Stockage | Disque physique : modèle, fabricant, série, capacité, température, durée de fonctionnement, santé et alertes SMART ; volume : capacité et espace libre | RAID, USB, NVMe et virtualisation peuvent masquer les informations. Ne pas attribuer l'espace libre d'un volume à un disque sans correspondance connue |
| Réseau | Interfaces, état, IPv4/IPv6, MAC, passerelles, DNS, débits entrant et sortant, latence et pertes vers une cible de référence autorisée | Indiquer interface, cible, méthode, période et disponibilité de la mesure ; absence de réponse non concluante |
| Logiciels et diagnostic | Applications et versions, démarrage, services, pilotes, processus et événements Windows sélectionnés | Limiter les données personnelles. Pas de contenu de fichiers, de frappes, de secrets ni de collecte continue de journaux complets |

Chaque observation comporte au minimum identité source, horodatage de mesure et de réception, unité, version de format, qualité et provenance. Distinguer valeur valide, non prise en charge, accès refusé, erreur, périmée et collecte désactivée. Une collecte incomplète ne signifie pas qu'un composant a été retiré.

**Réglages candidats :** signe de vie toutes les 30 s, performances toutes les 60 s, capacité disque toutes les 5 min, inventaire toutes les 24 h et sur changement significatif. Répartir les envois dans le temps. Configurer par organisation, site, groupe et exception approuvée ; appliquer d'abord les limites de sécurité et de confidentialité de l'organisation.

### 3.2 Présence, santé et règles d'incident

- **Enregistrement :** bien manuel non enregistré, agent en attente, actif, révoqué ou retiré. Un agent inconnu n'est pas autorisé à publier ; son refus est journalisé sans créer de bien fictif.
- **Agent :** dernier signe de vie valide reçu par l'Edge. Proposition : signal retardé après 90 s, agent hors ligne après 180 s. Un lot historique ne rétablit pas la présence. Après redémarrage de l'Edge, ménager une période de reprise.
- **PC :** fonctionnement observé, arrêt signalé ou état inconnu. Un arrêt annoncé est daté ; il ne garantit pas l'état actuel. **Réseau :** disponibilité observée depuis un point précis ou inconnue. **Cloud :** fraîcheur de la réplication indépendante des trois états précédents.
- **Santé :** normale, alerte, critique ou indéterminée. **Maintenance :** indicateur superposé avec motif et durée ; notifications suspendues selon règle, audit maintenu. Ne pas écraser une criticité par un simple badge de présence.
- **Catalogue initial :** CPU et RAM durablement saturés, température excessive selon matériel, espace libre faible, SMART dégradé, perte de contact, service requis arrêté hors maintenance, latence ou perte anormale. Définir par règle seuil d'ouverture, fenêtre, minimum d'échantillons valides, seuil de retour, gravité, destinataires et délai d'escalade.
- **Exemple à valider :** CPU supérieur à 90 % pendant 5 min avec données suffisantes ; retour sous 80 % pendant 5 min. Une absence de mesure ne résout pas l'incident. Un incident actif par bien, règle et composant ; séparer acquittement humain et rétablissement technique.

### 3.3 Identité et historique

- UUID immuable du bien distinct de l'UUID de chaque installation d'agent et de son certificat renouvelable. Nom Windows, MAC, série et utilisateur sont des attributs, jamais une preuve unique d'identité.
- Numéro lisible unique dans l'organisation, non réutilisé après réforme. Chaque Edge dispose d'un préfixe réservé ou d'une plage préallouée. Sans réservation valide, conserver l'UUID et un numéro provisoire plutôt que risquer une collision.
- Affectations datées avec auteur, motif et période de validité. Le code historique peut rester GAR-PC-0001 après changement de site ; afficher le site actuel séparément. Autoriser le rattachement d'un nouvel agent à une fiche existante après vérification humaine.
- Déplacement entre Edge : transfert explicite de responsabilité, fin de l'ancienne affectation et nouvelle identité locale si nécessaire. Entre entreprises : sortie et réadmission contrôlées, sans transfert automatique des données de l'ancien propriétaire.

### 3.4 Interface et assistance

Navigation prévue : vue générale ; organisations ; sites ; groupes ; équipements ; fiche PC ; matériel ; santé des disques ; logiciels ; réseau ; cartographie ; alertes ; maintenance ; rapports ; utilisateurs et rôles ; paramètres ; synchronisation Cloud. Vue adaptée au rôle ; recherche, tri, filtres persistants et pagination. La fiche regroupe identité et affectations, mesures, historique, incidents, fraîcheur et interventions permises. Prévoir états vide, chargement, erreur, refus, données partielles et hors connexion. L'interface locale ne dépend d'aucune police, bibliothèque ou carte téléchargée à l'ouverture.

**Maintenance cible, désactivée au pilote :** diagnostics et journaux filtrés ; redémarrage de services approuvés ; redémarrage ou arrêt planifié avec avertissement ; transfert de fichiers autorisés ; installation depuis catalogue signé ; assistance interactive avec consentement. Étudier MeshCentral ou équivalent séparément : licence, mises à jour, isolation des organisations, consentement, traçabilité, fonctionnement local et possibilité de désactivation. Pour le besoin PowerShell, privilégier un catalogue de procédures validées et versionnées. Une console libre n'est pas incluse dans la recommandation initiale. Aucune exposition directe de RDP ou SMB à Internet. Pas d'opération sensible mise en attente indéfiniment pendant une coupure.

## 4. Architecture candidate — niveau étude préalable

### 4.1 Principe de responsabilité

**L'Edge est l'autorité opérationnelle de ses équipements. Le Cloud consolide les données autorisées.** Le Cloud n'est ni un passage obligé pour la collecte ni l'unique fournisseur d'identité local. Un poste dépend d'un seul Edge actif à la fois. Plusieurs sites peuvent partager un Edge si la dépendance au réseau intersites est acceptée.

| Composant | Responsabilité | Choix et justification |
|---|---|---|
| Service agent | Planification, collecte, contrôle qualité, cache, transmission et état | C# et .NET 10 LTS, service Windows au démarrage, compte de service à privilèges limités ; indépendance de la session utilisateur |
| Assistant et interface locale | Première configuration, état, consentement | WPF en processus utilisateur séparé ; communication locale avec autorisations Windows. Aucun écran depuis le service en session 0 |
| Collecteurs | Fournisseurs interchangeables avec délais et budget de ressources par collecte | API Windows, WMI/CIM et compteurs en priorité ; extension matérielle optionnelle après qualification. Ne pas élever tout l'agent pour un capteur |
| Stockage agent | Conserver les lots non acquittés après arrêt ou panne | SQLite à taille limitée, accès système restreint et protection des données locales ; clés privées hors de la base |
| Entrée Edge | Terminaison TLS, séparation des accès utilisateurs et agents, limites de requêtes | Nginx candidat sous Linux ; composant HTTPS natif à qualifier sous Windows. Même politique TLS et mêmes contrôles d'accès ; interface API non publiée directement sur Internet |
| Métier Edge | Identité, parc, télémétrie, règles, incidents, rapports, audit et administration | NestJS, TypeScript et Node.js LTS. Monolithe modulaire, plus simple à maintenir sur site que plusieurs microservices |
| Traitements différés | Évaluation des règles, agrégats, notifications, purge, synchronisation | Processus de travail séparé partageant les modules métier ; file persistante PostgreSQL. Redis seulement si un besoin mesuré le justifie |
| Persistance Edge | Données métier, séries temporelles, audit et événements en attente | PostgreSQL avec partitionnement natif comme socle commun proposé. TimescaleDB facultatif uniquement après qualification des deux distributions, de la licence commerciale, des sauvegardes et des mises à niveau |
| Interface locale et Cloud | Navigation, états, graphiques et rapports | React et TypeScript, composants communs, fonctions selon capacités et rôles. HTTPS pour les lectures et flux serveur vers navigateur pour les mises à jour ; WebSocket seulement si bidirectionnalité démontrée |
| Cloud | Registre Edge, consolidation, vues multi-organisations, alertes, politiques versionnées et utilisateurs centraux | API et traitements séparables, base Cloud distincte. Aucun accès direct aux bases locales. Possibilité de répartir les traitements par organisation ou Edge |
| Exploitation | Sauvegarde, restauration, santé, mise à jour et diagnostic de la plateforme | Windows : services natifs pour l'API, les traitements et la base, gestionnaire graphique indépendant. Linux : Docker Compose. Mêmes contrats, règles métier, migrations et interface Web. Tester redémarrage automatique, sauvegarde hors hôte, restauration et autonomie de 30 jours sur chaque distribution |

**Découpage interne :** domaine pour les règles et invariants ; application pour les cas d'utilisation et transactions ; interfaces pour les API, tableaux de bord et tâches ; adaptateurs pour Windows, persistance, certificats et notifications. Chaque module contrôle ses écritures. Partager les contrats versionnés et non les tables entre Edge et Cloud. Commencer avec une base par service déployé, pas une base par composant métier.

**Objets à formaliser en phase 2 :** organisation, site, groupe, utilisateur, rôle, délégation, Edge, bien, installation, certificat, affectation, étiquette, instantané d'inventaire, composant, mesure, règle, incident, notification, intervention, approbation, événement d'audit, politique, événement de synchronisation et accusé. Les données organisationnelles portent leur périmètre et les références croisées doivent le respecter. PostgreSQL peut appliquer une seconde barrière par politiques de sécurité au niveau des lignes, avec un rôle applicatif non propriétaire soumis aux politiques. Valider aussi les traitements de fond et les connexions réutilisées.

### 4.2 Flux et comportement dégradé

| Flux | Déroulement normal | En cas d'échec |
|---|---|---|
| Enrôlement | Assistant → Edge en HTTPS. Vérifier la chaîne de confiance et le nom ou l'IP avant saisie du code. Code à usage unique, durée proposée 15 min, attaché à un périmètre. La clé privée est créée sur le poste ; l'Edge rattache l'identité publique, l'agent et le bien | Refus si certificat invalide ; aucune exception silencieuse. Transaction atomique et reprise d'une demande identifiée sans réutiliser le code pour un autre poste |
| Agent → Edge | HTTPS avec authentification mutuelle TLS après enrôlement. Lots JSON versionnés, identifiants uniques, validation, stockage durable et accusé | Conservation locale jusqu'à accusé, nouvelle tentative avec délai progressif et aléatoire. Si quota atteint, préserver les événements prioritaires, réduire les mesures anciennes et signaler toute perte |
| Navigateur → Edge | Authentification locale, droits par périmètre, vues HTTPS et actualisation progressive | Si le flux temps réel tombe, rafraîchissement périodique. Si l'Edge tombe, signaler la dernière actualisation, pas de données fictives |
| Edge → Cloud | Connexion sortante authentifiée. Écrire les événements à exporter dans la même transaction que les modifications locales. Transmettre seulement les champs permis | L'Edge continue à fonctionner. Afficher ancienneté, volume, dernière erreur et date du dernier accusé. Limiter le débit de rattrapage pour préserver le trafic local |
| Cloud → Edge | L'Edge récupère les politiques autorisées par sa connexion sortante ; vérifie version, provenance et périmètre avant application ; confirme la version effective | Conserver la dernière politique valide ; ne pas appliquer une révision ancienne. Une révocation décidée uniquement dans le Cloud ne peut être instantanée hors ligne |
| Incidents → destinataires | Notification locale immédiate ; externalisation seulement si activée. Un seul responsable d'envoi par règle et canal | Respecter une durée de validité ; résumer les incidents clos pendant la coupure au lieu d'envoyer de fausses urgences |
| Intervention | Demande nominative, cible, motif, durée, approbation et consentement selon politique. L'Edge revalide avant intervention, puis consigne le résultat | Refus par défaut si un contrôle requis manque ; si le résultat est inconnu, vérification humaine avant toute répétition |

**Synchronisation :** livraison au moins une fois, effets métier idempotents. Chaque événement possède UUID, organisation, Edge, séquence de flux, version de format, objet et révision. Le Cloud déduplique et enregistre l'effet et l'accusé durablement avant confirmation. Un trou de séquence est suivi ; un événement invalide est isolé et signalé, jamais assimilé à un succès. Prévoir contrôle de cohérence périodique et resynchronisation par instantané si le retard dépasse la rétention.

**Conflits :** une seule autorité d'écriture par objet. L'Edge possède les affectations et incidents locaux ; le Cloud détient les politiques centrales et délégations centrales. Une modification centrale d'un incident est une demande jusqu'à confirmation locale. Les exceptions locales sont limitées par la politique approuvée. Une reprise de sauvegarde nécessite un rapprochement des événements déjà reçus. Ne jamais départager des changements uniquement avec l'horloge des PC.

**Données exportées par défaut proposées :** identité technique pseudonymisée du bien, rattachement autorisé, état, agrégats de 5 min et incidents expurgés. Noms d'utilisateur, IP, MAC, séries, processus détaillés, journaux bruts et fichiers restent locaux sauf décision documentée. Afficher au Cloud les historiques à la résolution réellement disponible.

## 5. Exigences non fonctionnelles et dimensionnement

Ces cibles constituent des hypothèses de recette, pas des engagements de service mesurés. Fixer la configuration matérielle et le profil de charge avant d'en faire des engagements.

| ID | Exigence proposée | Validation attendue |
|---|---|---|
| N01 | Fonctionnement sans Internet pendant 30 jours consécutifs : aucune dépendance obligatoire au Cloud, DNS public, identité externe, licence en ligne ou CDN | Couper Internet 30 jours ; tester aussi au jour 30 une nouvelle connexion MFA locale, l'enrôlement, la collecte, la consultation, les alertes et la sauvegarde. Vérifier le renouvellement local des certificats et le maintien des fonctions sous licence pendant la coupure |
| N02 | Capacité : 10 postes puis 100 au pilote ; 500 par Edge et 5 000 consolidés comme premier palier de qualification | Tester 5 entreprises de 2 sites chacune, 1 Edge par site, puis des tailles inégales. Charge stable et reconnexion simultanée ; mesurer délais, mémoire, stockage et files, contrôler l'isolation |
| N03 | Réactivité : au 95e percentile, page locale courante sous 2 s, mesure visible sous 10 s après réception, alerte sous 30 s après confirmation de sa condition | Chronométrer avec 20 lecteurs locaux simultanés ; séparer délai de collecte, délai de traitement et ancienneté Cloud |
| N04 | Agent discret : CPU moyen inférieur à 1 % de la capacité totale et mémoire de travail inférieure à 150 Mio en régime normal | Mesures sur 24 h par profil Windows, hors interface WPF ; rapporter séparément les pics d'inventaire et la consommation disque |
| N05 | Résilience : 30 jours sans Internet sans perte de données attendues ; dimensionnement proposé de la file Edge pour 37 jours de production au profil retenu. Cache agent de 24 h proposé pour une perte distincte du lien local | Vérifier sous charge les redémarrages, la perte d'accusés, le rattrapage tout en collectant, l'absence de trous et de doublons métier. Alerter avant saturation ; ne jamais purger un lot requis non acquitté à cause de son âge |
| N06 | Sécurité : TLS 1.2 minimum, 1.3 préféré, identités individuelles, MFA, rôles, limitation de tentatives, rotation, révocation et chiffrement au repos | Tester autorisations, renouvellement hors Internet, refus des identités invalides et impossibilité de consulter un autre périmètre |
| N07 | Conservation candidate : mesures brutes locales 30 jours, agrégats 12 mois, incidents et audits 24 mois, sous réserve des règles applicables | Tester purge, exceptions légales, historisation, suppression des copies et cohérence des rapports |
| N08 | Reprise Edge : perte maximale visée de 1 h de données validées en cas de sinistre et rétablissement sous 4 h ; objectifs Cloud à contractualiser | Exercice de restauration chronométré sur hôte vierge avec perte de l'hôte principal |
| N09 | Exploitabilité : état des collecteurs, files, refus, espace libre, certificats, dernière sauvegarde, version et délais ; traces structurées sans secrets | Une erreur simulée est identifiable par corrélation et donne lieu à une alerte exploitable |
| N10 | Maintenabilité : contrats versionnés, migrations reproductibles, compatibilité de transition avec la version précédente, installation signée | Mise à jour progressive d'un parc mixte, interruption, reprise et procédure de retour documentée |
| N11 | Accessibilité : interface française responsive, navigation clavier, contraste, libellés indépendants de la couleur, fuseau par site | Revue des parcours sur ordinateur et mobile ; cible WCAG 2.2 AA à auditer |
| N12 | Intégrité temporelle : horodatages UTC, présentation locale, distinction mesure/réception et détection des décalages | Une horloge de poste erronée n'écrase pas une affectation récente ni ne restaure une présence obsolète |

### 5.1 Ordres de grandeur

Hypothèse : un lot de performances par minute et par poste, 2 ko décimaux par lot, sans les signes de vie séparés, inventaires, index, réplication, journaux de transactions ou sauvegardes.

- Pour un Edge : \(500 \times 1\,440 = 720\,000\) lots par jour, soit \(720\,000 \times 2\,000 = 1{,}44\,\text{Go/jour}\) et \(1{,}44 \times 30 = 43{,}2\,\text{Go}\) sur 30 jours de charges utiles brutes.
- Pour le parc : \(5\,000 \times 1\,440 = 7\,200\,000\) lots par jour, soit \(5\,000 / 60 \approx 83{,}3\) lots par seconde en moyenne répartis entre les Edge. Ce n'est pas le débit Cloud si seuls les agrégats sont transférés.
- Avec un agrégat par poste toutes les 5 min, un Edge de 500 postes accumule \(500 \times 288 \times 30 = 4\,320\,000\) agrégats sur 30 jours, hors incidents. Une provision de 37 jours représente \(500 \times 288 \times 37 = 5\,328\,000\) agrégats. Mesurer séparément la taille des agrégats, des événements, des index et des sauvegardes ; les 2 ko par lot brut ne sont pas une mesure de la taille d'un agrégat.
- Pour résorber 30 jours de retard en 7 jours tout en continuant à collecter, le débit moyen utile de synchronisation doit atteindre au moins \(1 + 30/7 \approx 5{,}29\) fois le débit moyen produit, à profil constant. Ce délai de rattrapage est une cible proposée, distincte de l'exigence de 30 jours. Le vérifier avec une liaison représentative et des envois concurrents sur plusieurs sites.
- La conservation glissante des mesures brutes locales et la file Cloud sont distinctes : conserver les données à transmettre de façon autonome jusqu'à accusé durable, même si les mesures sources dépassent leur rétention pendant la reprise. Comparer les événements produits, acceptés et restant en attente ; vérifier que les incidents clos ne sont pas renotifiés comme actifs.

Un lot peut produire plusieurs lignes en base. Ne pas commander de serveur sur ces seuls chiffres. Mesurer la taille réelle des séries, l'amplification d'écriture, la rétention, la charge historique et la capacité de rattrapage supérieure aux nouveaux arrivages. Éviter de stocker chaque signe de vie comme un historique complet si seul le dernier contact est nécessaire.

### 5.2 Continuité, confidentialité et sécurité locale

- Sauvegardes chiffrées hors hôte : base, configuration, autorités de confiance et éléments de reprise des identités selon procédure séparée. Copie protégée contre modification, clés conservées séparément. Sauvegarde complète périodique et archivage continu des journaux de transactions pour viser N08 ; surveiller le retard. Une copie quotidienne seule ne suffit pas.
- Restauration trimestrielle isolée : vérifier versions PostgreSQL et extension, restaurer, contrôler les relations et droits, rapprocher révocations et suppressions récentes, vérifier la file puis autoriser la reprise des échanges. Conserver un rapport de durée et d'écarts. La synchronisation Cloud n'est pas une sauvegarde.
- Accès hors ligne : comptes locaux nominatifs, second facteur utilisable localement et procédure de secours auditée. Les droits temporaires délégués par le Cloud expirent sans renouvellement. Les opérations à haut risque exigeant validation centrale restent indisponibles. Le droit local légitime ne doit pas expirer uniquement parce qu'Internet manque.
- Prévoir DNS et heure fiables sur le LAN, renouvellement des certificats par une autorité disponible localement et alertes d'expiration. Préférer un sous-domaine interne d'un domaine maîtrisé à un nom en .local, susceptible d'entrer en conflit avec mDNS. Une IP exige un certificat valide pour cette IP.
- Définir avant pilote les finalités, informations aux salariés, droits d'accès, durée, hébergement, responsabilités et transferts internationaux applicables. Les adresses, identifiants et processus peuvent être des données personnelles. Limiter les journaux de diagnostic, les exports et la durée d'accès. Évaluer la conformité dans les juridictions réellement concernées.

## 6. Faisabilité, risques et vérifications

Le cœur de supervision locale est réalisable avec les composants proposés. La couverture des capteurs est conditionnelle. La disponibilité multisite dépend du déploiement physique et de l'identité locale. La capacité de plusieurs milliers de postes reste à démontrer par mesure.

| Risque | Impact | Mesure de réduction et preuve attendue |
|---|---|---|
| R01 · Dépendance cachée à Internet ou au siège | Critique | Recette N01 avec perte du WAN et ouverture d'une nouvelle session ; choisir un Edge par autonomie requise |
| R02 · Fuite entre organisations | Critique | Contrôles applicatifs, politiques SQL, restriction des exports et tests d'isolation sur API, cache, notifications et tâches |
| R03 · Usage abusif de la maintenance | Critique | Séparation des fonctions, approbation, durée, consentement, catalogue limité et audit ; lot bloqué sans revue dédiée |
| R04 · Révocation centrale retardée | Élevé | Identités locales distinctes, durée limitée des délégations, révocation locale immédiate et visibilité du retard central |
| R05 · Données dupliquées ou perdues après reprise | Élevé | Écriture transactionnelle, déduplication, suivi des séquences ; essais de coupure avant et après accusé |
| R06 · Files ou base saturées | Élevé | Quotas par flux, réserve pour incidents, agrégation, purge supervisée et essais de forte charge |
| R07 · Pilote capteur incompatible ou privilèges excessifs | Élevé | Matrice de matériels, validation de signature et licence, collecteur facultatif isolé ; ne pas affaiblir les protections Windows |
| R08 · Fausses pannes et fatigue d'alerte | Élevé | Séparer les états, fenêtres, retour à la normale, regroupement par panne d'Edge et mesure du nombre de faux positifs |
| R09 · Perte d'Edge ou sauvegarde inexploitable | Critique | Copie hors hôte, reprise des identités et restauration vérifiée ; chiffrer le coût d'une redondance si N08 insuffisant |
| R10 · Numéros ou agents dupliqués après clonage | Élevé | Enrôler après déploiement des images, UUID distincts, plages réservées et rapprochement manuel |
| R11 · Versions, licences ou fin de maintenance | Élevé | Registre des composants et licences, versions figées après qualification, plan de mise à niveau et solution de repli |
| R12 · Exposition excessive de données du personnel | Élevé | Minimisation, information, journalisation des consultations, rétention différenciée, validation juridique locale |

### Vérification documentaire initiale

- [Politique de support .NET](https://dotnet.microsoft.com/fr-fr/platform/support/policy) et [versions Windows](https://learn.microsoft.com/en-us/dotnet/core/install/windows) : .NET 10 LTS est candidat, fin de support annoncée le 14 novembre 2028. Vérifier chaque édition Windows, architecture et cycle de maintenance du parc ; prévoir la migration avant échéance.
- [Services Windows .NET](https://learn.microsoft.com/en-us/dotnet/core/extensions/windows-service) et [isolation des services interactifs](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services) : service et interface utilisateur doivent être distincts.
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) : licence MPL 2.0, composants tiers à vérifier, certains capteurs nécessitent des privilèges élevés. L'existence d'une API n'établit pas la disponibilité sur un modèle donné.
- [Compatibilité NestJS](https://docs.nestjs.com/faq/versions) et [cycle Node.js](https://nodejs.org/en/about/previous-releases) : NestJS 11 requiert au moins Node.js 20 ; retenir une version LTS encore maintenue au moment du gel, pas le minimum par défaut.
- [Compatibilité TimescaleDB](https://www.tigerdata.com/docs/get-started/timescaledb-supported-platforms), [licences](https://www.tigerdata.com/legal/licenses) et [sauvegardes](https://github.com/timescale/docs/blob/latest/self-hosted/backup-and-restore/index.md) : qualifier le couple PostgreSQL 17 et extension exacte, l'édition, les fonctions utilisées et la restauration avant adoption. Ne pas supposer que toutes les fonctions ont la même licence.

Ces vérifications documentaires ne remplacent ni installation, ni test sur parc réel, ni revue juridique. Le gel des dépendances et la validation du matériel restent à réaliser après approbation de la conception.

## 7. Feuille de route et jalons de validation

Chaque phase est close par une démonstration ou une revue documentaire, un relevé des écarts et une validation explicite. À partir du développement, chaque fonctionnalité inclut tests unitaires, intégration adaptée, cas d'erreur et documentation. La phase 10 ne remplace pas ces tests continus.

| Phase | Travaux dans l'ordre | Condition de sortie |
|---|---|---|
| 1 · Étude préalable | Confirmer les objectifs, acteurs, contraintes réelles et décisions ci-dessous | Cahier des charges amendé et approuvé |
| 2 · Conception | Délimiter modules et responsabilités ; produire UML et déploiement ; séquences d'enrôlement, incident et reprise ; modèle de données ; contrats API et événements ; analyse des risques et plan de tests | Revue complète et approbation explicite de la conception avant toute préparation ou développement |
| 3 · Préparation | Organiser dépôts, conventions, environnements Windows natif et Linux Docker, licences de redistribution, signature, base, sauvegarde de test et intégration continue | Environnements reproductibles et compatibilités consignées pour les deux distributions |
| 4 · Agent | Installer le service, séparer WPF, collecter l'inventaire de base, gérer identité, cache et reprise | Tests sans session utilisateur et avec serveur de test contractuel, clairement identifié comme tel ; aucune prétention d'intégration réelle avant phase 5 |
| 5 · Edge | Identité locale, organisation, enrôlement réel, ingestion, mesures, incidents, sauvegarde et audit ; installateur EXE, gestionnaire Windows et distribution Linux Docker | Démonstration agent réel → Edge avec panne, reprise et restauration sur les deux distributions |
| 6 · Interfaces de gestion du parc | Console Windows WPF et tableau de bord Web : configuration, recherche, fiches, graphiques, incidents et administration ; compléter étiquettes et rapports | Pilote local P0 sur parc autorisé ; tester les deux interfaces sur les deux distributions sans Internet, avec les mêmes droits |
| 7 · Cloud | Rattachement des Edge, isolation multi-organisation, console, utilisateurs et politiques | Droits et séparation validés sur données de test identifiées ; synchronisation non déclarée opérationnelle |
| 8 · Synchronisation | Files, reprise, accusés, versions, arbitrage, visibilité des retards et charge | Recette multisite avec coupures, doublons, restauration et historique cohérent |
| 9 · Maintenance | Qualifier les intégrations, permissions, consentement, approbations, journal et périmètre autorisé | Revue dédiée et validation de chaque famille d'opérations avant activation |
| 10 · Tests, sécurité et déploiement | Recette de bout en bout, capacité, résilience, confidentialité, récupération, installation signée et déploiement progressif | Procès-verbal de recette, limites connues, procédure de retour et autorisation de mise en service |
| 11 · Documentation | Finaliser guides utilisateur, administrateur, technicien, exploitation et reprise ; transfert de compétences | Un exploitant indépendant sait installer, diagnostiquer, restaurer et maintenir la plateforme |

Les fonctions P1 et P2 sont intégrées à la phase de leur composant, avec ouverture progressive après qualification. Le calendrier et le budget nécessitent la disponibilité de l'équipe, le matériel du pilote et les contraintes d'hébergement. Aucun délai n'est engagé ici.

## 8. Décisions à valider

| Décision | Recommandation initiale | Élément à confirmer |
|---|---|---|
| D01 · Pilote | Une entreprise, une agence, 10 puis 100 PC, P0 uniquement ; qualification multisite selon N02 | Dimensionnement délégué ; valider les paliers par mesure avant commercialisation |
| D02 · Autonomie | Un Edge par site devant survivre à la perte du lien intersites ; 30 jours sans Internet exigés | Fournir LAN, hôte, sauvegarde indépendante et alimentation adaptée |
| D03 · Socle | Agent Windows 11 avec interface graphique. Edge par EXE natif sous Windows ou par Docker sous Linux. Hôtes Windows retenus pour étude : Windows 11 Pro, Windows Server 2022 et 2025 | Ne pas proposer Windows 11 Pro comme hôte de production sans confirmation des droits d'usage. Qualifier les éditions Server avec Expérience utilisateur pour le gestionnaire graphique |
| D04 · Identité | Comptes locaux nominatifs et MFA hors Internet, délégations Cloud limitées | Prévoir la confiance locale sans annuaire existant et désigner les responsables des accès de secours |
| D05 · Backend | Monolithe modulaire NestJS, React, PostgreSQL, extension temporelle conditionnelle, pas de Redis initial | Contraintes de licences, système imposé, exploitation et budget |
| D06 · Données | Mesures brutes locales, Cloud limité aux agrégats et incidents expurgés ; rétention N07 | Pays d'hébergement, données autorisées, granularité distante, droit applicable et conservation |
| D07 · Continuité | 30 jours sans Internet exigés. Proposition : file dimensionnée pour 37 jours, cache agent de 24 h en cas de panne locale. En cas de sinistre Edge distinct : perte maximale 1 h et reprise sous 4 h | Dimensionner et tester le stockage externe et la bande passante de reprise |
| D08 · Parc | UUID permanent, numéro non réutilisé, préfixe réservé, QR sans secret | Convention de numérotation et traitement des transferts entre agences |
| D09 · Alertes | Notifications locales au pilote, canaux externes ensuite | Seuils métiers, services essentiels, destinataires, horaires et escalades |
| D10 · Maintenance | Lecture seule au pilote ; catalogue approuvé et assistance consentie ultérieurement | Opérations indispensables, approbateurs et politique de consentement |

**Passage à la conception :** accord pour étudier les trois cibles Windows et poursuivre avec l'architecture générale en phase 2.1. Les hypothèses de capacité et la réserve sur les licences ne sont pas des garanties commerciales. Aucun développement, installation ou déploiement n'est autorisé à ce stade.
