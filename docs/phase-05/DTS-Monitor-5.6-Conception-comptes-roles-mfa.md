# DTS Monitor · 5.6 — Conception : comptes techniciens, rôles et MFA

**Date :** 02/01/2027 · **Statut :** à valider · **Références :** cahier des charges §2 (acteurs et permissions), §12 (sécurité) ; exigences F01 (P0, comptes, rôles, MFA local, sessions, désactivation, récupération hors Internet), F25 (mêmes permissions console WPF et Web), N01 (connexion MFA locale après 30 jours sans Internet) ; exigences de sécurité 2.11 §2 et §4 ; dictionnaire 2.12 (tables `compte`, `habilitation`, `role`, `permission`, `role_permission`, `perimetre`, `audit_instance`) ; revue 2.12, réserve **S1** (fournisseur d'identité) ; spécification 2.12 (schéma `LocalSession`, attribut `x-permission`).

## 1. Objectif

Remplacer le **jeton d'administration local** (fichier lisible par l'administrateur Windows du serveur) par des **comptes nominatifs** :

- chaque technicien se connecte avec **son identifiant, son mot de passe et un code MFA** ;
- ce qu'il peut faire dépend de son **rôle** et de son **périmètre** (organisation, site ou groupe) ;
- toutes les actions sont signées de son nom (affectations, incidents, cycle de vie, codes d'enrôlement) et les connexions sont journalisées ;
- les comptes peuvent être **désactivés**, les droits **limités dans le temps**, et l'accès **récupéré sans Internet** ni « mot de passe maître ».

Aujourd'hui, quiconque ouvre le gestionnaire sur le serveur, en administrateur Windows, a tous les droits sur toutes les organisations et apparaît comme « Administrateur local ». Ce lot lève aussi la réserve S1 de la revue 2.12.

## 2. Autorité d'identité (C1)

**Proposition : une autorité d'identité intégrée au serveur local**, sans fournisseur externe.

| Option | Verdict |
|---|---|
| Fournisseur externe (Keycloak, Authentik…) | Écarté : Java ou conteneurs supplémentaires sur le serveur Windows, parcours de connexion conçus pour un navigateur (la console WPF devrait ouvrir un navigateur), une pièce de plus à sauvegarder et mettre à jour hors ligne. |
| Annuaire de l'entreprise (Active Directory, Entra ID) | Reporté : beaucoup de clients visés n'ont pas d'annuaire ; Entra ID exige Internet (contraire à N01). Connecteur envisageable plus tard, en complément. |
| **Autorité locale intégrée** | **Retenue** : fonctionne hors Internet, même API pour le gestionnaire WPF (sans navigateur) et le futur tableau de bord Web (F25), données dans la base déjà sauvegardée. Les algorithmes sont standard et fournis par la plateforme (Argon2id et HMAC de Node.js, aucune cryptographie maison). |

- Un **compte** appartient au serveur local, pas à une organisation : un technicien de prestataire (ex. DTS SARL) qui intervient pour plusieurs entreprises a **un seul compte** et une habilitation par entreprise ; il choisit son organisation de travail, et ce choix est tracé.
- Le Cloud (phase 7) aura ses propres comptes (`CloudSession`, spécification 2.12) : un compte local ne donne aucun accès au Cloud et inversement.

## 3. Comptes et mots de passe

### 3.1 Compte (C2)

- **Identifiant** de connexion unique (3 à 64 caractères, lettres, chiffres, `.`, `-`, `_`, sans tenir compte de la casse), ex. `a.bello`. Il n'est **jamais réutilisé**, même après la fermeture du compte.
- **Nom affiché** (ex. « Awa Bello »), utilisé dans les historiques ; **courriel** facultatif, pour information (aucun envoi dans ce lot).
- États : **actif**, **désactivé** (réversible), **fermé** (définitif). **Aucune suppression** : l'historique doit toujours pouvoir dire qui a fait quoi.

### 3.2 Mots de passe

- Hachage **Argon2id** par la fonction native de Node.js 26 (déclarée stable, aucune bibliothèque tierce), sel aléatoire de 16 octets, paramètres conformes à la RFC 9106 : **64 Mio de mémoire, 3 passes, parallélisme 1**. Temps cible inférieur à 0,5 s sur le serveur, vérifié par un test ; les paramètres sont enregistrés avec chaque empreinte pour pouvoir les durcir plus tard (nouvelle empreinte calculée à la connexion suivante).
- Règles (recommandations NIST SP 800-63B) : **12 à 128 caractères**, phrases de passe et espaces acceptés, **pas de règle de composition** imposée ni d'expiration périodique ; refus s'il est égal ou proche de l'identifiant ou du nom, ou s'il figure dans une **liste embarquée de mots de passe courants** (source et licence vérifiées au développement).
- Un mot de passe fixé par un administrateur (création, réinitialisation) est **temporaire** : changement obligatoire à la première connexion.
- Changer son mot de passe ferme **toutes ses autres sessions**.

### 3.3 Limitation des tentatives (C3)

- Réponse **identique** que le compte existe ou non, qu'il soit désactivé ou bloqué : « Identifiant, mot de passe ou code incorrect ». Pour un identifiant inconnu, le serveur calcule quand même une empreinte factice (même durée de réponse).
- **Par compte** : 5 échecs consécutifs (mot de passe ou code MFA) → blocage 15 minutes, puis durée doublée à chaque nouvelle série, jusqu'à 24 heures. Un administrateur peut débloquer.
- **Par adresse** : 20 échecs en 10 minutes → refus de cette adresse pendant 10 minutes (réponse « trop de tentatives, réessayez plus tard »).
- Chaque blocage est journalisé et signalé aux administrateurs dans le gestionnaire.

## 4. MFA hors Internet (C4)

- Facteur principal : **code à usage unique TOTP** (RFC 6238 : HMAC-SHA1, 6 chiffres, pas de 30 s, tolérance ± 1 pas), compatible avec les applications courantes (Microsoft Authenticator, Google Authenticator, FreeOTP, 2FAS…). **Le téléphone n'a besoin ni d'Internet ni du réseau** : il calcule le code avec son horloge. Cela satisfait N01 (connexion après 30 jours sans Internet).
- **Anti-rejeu** : un code déjà accepté pour un compte est refusé jusqu'à son expiration.
- Inscription : le gestionnaire affiche un **QR code** (`otpauth://`) et la clé en clair (saisie manuelle) ; l'inscription n'est validée qu'après saisie d'un premier code correct.
- **10 codes de secours** à usage unique, affichés une seule fois (impression ou PDF possible), stockés hachés ; utilisables à la place d'un code TOTP si le téléphone est perdu. Régénérer les codes invalide les anciens.
- Le secret TOTP est **chiffré en base** (AES-256-GCM) avec une clé propre au serveur, conservée dans le dossier des secrets (accès : SYSTEM, Administrateurs, service DTS Monitor). Une sauvegarde de la base seule ne suffit donc pas à produire des codes.
- **MFA obligatoire pour tous les comptes** (pas seulement les administrateurs) : chaque rôle technicien dispose d'au moins une opération sensible (révocation, réforme, incidents) ; une règle unique est plus simple à auditer.
- **Horloge** : le TOTP suppose des horloges à l'heure (écart toléré ± 30 à 60 s). Le gestionnaire signale si l'horloge Windows du serveur n'est pas synchronisée ; en LAN sans Internet, la machine serveur doit se synchroniser sur une source locale (contrôleur de domaine, routeur NTP). Limite documentée.

**Écart signalé par rapport à 2.11 §2** : les **clés matérielles** (FIDO2/WebAuthn, Windows Hello) y sont « privilégiées », le TOTP étant le repli. Je propose de les **reporter à la phase 6** : elles s'intègrent naturellement au tableau de bord Web et, côté WPF, demandent l'API Windows WebAuthn ; le modèle de données les prévoit dès maintenant (table des facteurs).

## 5. Sessions (C5)

- À la connexion, le serveur délivre un **jeton de session opaque** (256 bits aléatoires). La base ne stocke que son empreinte SHA-256. Le gestionnaire le garde **en mémoire uniquement** (jamais sur disque, jamais dans une adresse ni dans un journal).
- **15 minutes d'inactivité** ou **8 heures** au maximum : la session expire côté serveur. Le gestionnaire affiche alors une fenêtre de reconnexion par-dessus l'écran en cours, qui conserve la saisie et la sélection.
- **Confirmation MFA récente** (moins de 5 minutes) exigée pour les **opérations sensibles** : gestion des comptes et des habilitations, réforme d'un poste, révocation d'une installation, suppression ou archivage d'une organisation, d'un site ou d'un groupe, modification des règles d'alerte, création de codes d'enrôlement. Le gestionnaire demande le code, puis relance l'opération.
- Déconnexion explicite ; la désactivation d'un compte, la réinitialisation de son mot de passe ou de son MFA et le retrait de sa dernière habilitation **ferment immédiatement** ses sessions (vérification à chaque requête, comme pour les certificats des agents).
- « Mes sessions » : date, adresse, dernière activité ; fermeture d'une session à distance.

## 6. Rôles, permissions et périmètres

### 6.1 Permissions (C6)

Une permission est une **opération** : `assets.read`, `assets.move`, `assets.lifecycle`, `labels.print`, `locations.manage`, `enrollment.create`, `installations.revoke`, `incidents.read`, `incidents.handle`, `rules.manage`, `refusals.read`, `accounts.manage`, `grants.manage`, `audit.read`… Chaque route de l'API déclare la permission exigée (attribut `x-permission` de la spécification) ; **refus par défaut** : une route sans permission déclarée est refusée et un test le vérifie.

### 6.2 Rôles prédéfinis

| Rôle | Peut | Ne peut pas |
|---|---|---|
| **Administrateur du serveur** | tout, sur toutes les organisations ; créer des organisations ; gérer tous les comptes | — |
| **Administrateur d'organisation** | tout dans son organisation, y compris comptes et habilitations de l'organisation | créer une organisation |
| **Gestionnaire de parc** | sites, groupes, postes, déplacements, étiquettes, cycle de vie, QR, codes d'enrôlement, agents inconnus ; lecture | comptes, règles d'alerte |
| **Technicien N2** | lecture, incidents (prendre en charge, résoudre, attribuer), maintenance, révocation et réenrôlement d'un poste, règles d'alerte | structure du parc, comptes |
| **Technicien N1** | lecture, incidents (prendre en charge, commenter, résoudre) | toute modification du parc, révocation, règles |
| **Lecteur** (responsable) | consultation des postes, mesures et incidents | toute modification |
| **Auditeur** | lecture et journal d'audit (consultation au lot 5.7) | toute modification |

- Les rôles « Approbateur » (commandes à distance, phase 9) et « Exploitant sauvegarde » (lot 5.7) du cahier des charges seront ajoutés avec leurs fonctions.
- Les rôles prédéfinis ne sont **pas modifiables** dans ce lot ; des rôles personnalisés par organisation pourront suivre (le modèle les permet).

### 6.3 Habilitations et périmètres (C7)

- Une **habilitation** = compte + rôle + **périmètre** (une organisation entière, un site ou un groupe) + début et **fin facultative** (ex. prestataire pour un mois). Un compte peut en cumuler plusieurs ; les droits s'additionnent.
- Exemple : Awa, « Technicien N1 » sur l'agence de Garoua, ne voit que les postes de Garoua, leurs mesures et leurs incidents ; la liste des postes, la recherche, le scan QR et les compteurs de l'écran Parc sont filtrés de la même façon. Un poste d'un autre site répond « introuvable », pas « interdit », pour ne pas révéler son existence.
- **Délégation limitée** : on ne peut accorder qu'un rôle dont on possède toutes les permissions, sur un périmètre inclus dans le sien. Nul ne peut modifier ses propres habilitations.
- Une habilitation expirée ou révoquée cesse d'agir à la requête suivante ; elle reste lisible dans l'historique du compte.
- **Administrateur du serveur** : attribut du compte (hors organisations), accordé uniquement par un autre administrateur du serveur, avec confirmation MFA.
- Au moins **un administrateur du serveur actif** doit toujours exister : le serveur refuse de désactiver ou rétrograder le dernier.

### 6.4 Séparation des organisations (C8)

- Le contrôle est fait par le serveur, à un seul endroit (service de périmètre déjà introduit au lot 5.5), pour chaque requête ; le gestionnaire ne fait que masquer ce qui est interdit.
- Des **tests de non-fuite** vérifient, route par route, qu'un compte limité à une organisation ou un site n'obtient rien d'un autre périmètre (lecture, modification, recherche, QR).
- **Politiques SQL (RLS) par organisation** : prévues par 2.11 §4 « en complément ». Leur mise en place impose de faire passer chaque requête par une transaction portant l'organisation : je propose de les réaliser dans le **lot de durcissement de la phase 10**, pour ne pas mêler ce chantier transversal à celui des comptes. Réserve documentée.

## 7. Premier administrateur, transition et récupération

### 7.1 Premier administrateur (C9)

- Après la mise à jour du serveur (ou une installation neuve), aucun compte n'existe. Le gestionnaire, ouvert en administrateur Windows sur le serveur, affiche l'assistant **« Créer le premier administrateur »** : identifiant, nom, mot de passe, inscription TOTP, codes de secours.
- Cette opération est à **usage unique** : le serveur la refuse dès qu'un compte existe. Elle utilise une dernière fois le jeton local.
- Ensuite, le jeton local **ne donne plus accès au parc**. Il sert seulement aux fonctions techniques de l'écran « Serveur » (état du service, journaux, réglages) et à la récupération d'urgence.
- L'historique existant signé « Administrateur local » est conservé tel quel.
- Recommandation affichée : **créer un second administrateur** dès que possible.

### 7.2 Récupération (C10)

Du plus courant au plus exceptionnel, **sans aucun secret universel** :

1. **Téléphone perdu** : l'utilisateur se connecte avec un **code de secours**, puis réinscrit son MFA.
2. **Mot de passe oublié ou MFA perdu sans code de secours** : un administrateur (d'organisation ou du serveur) **réinitialise** le compte : mot de passe temporaire et réinscription MFA obligatoire, sessions fermées. Confirmation MFA de l'administrateur, journalisée.
3. **Compte administrateur** : la réinitialisation d'un administrateur se fait en **double contrôle** : un administrateur la demande, **un autre** l'approuve (valable 24 h) ; le demandeur ne peut pas approuver sa propre demande.
4. **Secours ultime** (plus aucun administrateur capable de se connecter) : sur la machine serveur elle-même, un administrateur Windows ouvre le gestionnaire et crée un **compte administrateur de secours** (mot de passe temporaire, MFA à inscrire). L'opération est journalisée et **signalée à tous les administrateurs** à leur prochaine connexion.

**Limite à connaître** : un administrateur Windows de la machine serveur contrôle de toute façon le serveur (base, clés, fichiers). Le secours ultime ne crée donc pas de faille nouvelle ; la vraie protection est de réserver ce compte Windows à des personnes de confiance. Le double contrôle s'applique à tout ce qui passe par les comptes DTS Monitor.

### 7.3 Désactivation et fermeture (C11)

- **Désactiver** (départ temporaire, suspicion) : sessions fermées immédiatement, habilitations conservées mais inopérantes ; **réactiver** les rétablit.
- **Fermer** (départ définitif) : irréversible, habilitations révoquées, identifiant réservé ; le nom reste dans les historiques.
- Chaque changement demande un motif et une confirmation MFA.

## 8. Portée d'accès de ce lot (C12)

- Le gestionnaire reste utilisé **sur la machine serveur**, par la boucle locale, comme aujourd'hui ; les comptes y apportent la connexion nominative, les rôles et la traçabilité.
- L'accès des techniciens **depuis leur propre PC** (console WPF sur le LAN en HTTPS et tableau de bord Web) arrive en **phase 6** avec les mêmes comptes, sessions et permissions (F25) ; la conception de ce lot le permet sans changement du modèle.
- Alternative possible : ouvrir dès ce lot un point d'accès HTTPS sur le LAN pour le gestionnaire. Je ne la recommande pas : elle ajoute la vérification du certificat du serveur par la console, l'exposition réseau et ses tests, qui ont leur place avec la console de la phase 6.

## 9. Journal

Écrits dans `audit_instance` (consultation et export au lot 5.7) : connexions réussies et refusées (sans le mot de passe ni le code), blocages, déconnexions, expirations, choix d'organisation, créations, désactivations, fermetures, réinitialisations, habilitations accordées et révoquées, inscriptions MFA, régénération des codes de secours, demandes et approbations de récupération, secours ultime. Les auteurs des actions du parc (affectations, transitions d'incidents, événements des postes) deviennent le compte connecté, avec son nom affiché.

**Complément au lot 5.4** : l'attribution d'un incident à un technicien, reportée faute de comptes, est ajoutée (« Prendre en charge » inscrit le compte ; « Attribuer à… » pour les N2 et administrateurs).

## 10. Gestionnaire « DTS Monitor — Serveur »

- **Fenêtre de connexion** à l'ouverture des écrans de gestion : identifiant et mot de passe, puis code MFA (ou code de secours) ; changement du mot de passe temporaire et inscription MFA quand ils sont exigés. L'écran « Serveur » (service, journaux, réglages) reste accessible à l'administrateur Windows sans compte.
- Bandeau : nom du compte, organisation de travail (seules celles où il est habilité), bouton « Se déconnecter ».
- Écrans et boutons **masqués ou grisés** selon les permissions (le serveur reste seul juge).
- **Nouvel écran « Comptes et rôles »** : liste des comptes (état, dernière connexion, blocage), création, désactivation, réactivation, fermeture, déblocage, réinitialisation, habilitations (rôle, périmètre, dates), demandes de récupération à approuver.
- **Nouvel écran « Mon compte »** : changer de mot de passe, réinscrire le MFA, régénérer et imprimer les codes de secours, sessions ouvertes.
- Dialogue de **confirmation MFA** pour les opérations sensibles ; fenêtre de reconnexion à l'expiration.

## 11. Contrat, base de données, serveur

- **Contrat 0.7.0** (API d'administration) : sessions (ouverture, second facteur, confirmation récente, fermeture, « mes sessions ») ; `GET /admin/v1/me` (compte, organisations, permissions effectives) ; comptes ; facteurs MFA et codes de secours ; rôles et permissions (lecture) ; habilitations ; récupération (demande, approbation) ; premier administrateur et secours ultime (jeton local uniquement) ; nouveaux problèmes : authentification refusée, second facteur requis, confirmation récente requise, session expirée, permission refusée. Les routes existantes passent du jeton local à la **session** et déclarent leur permission. **L'API des agents ne change pas : aucune nouvelle version de l'agent.**
- **Migration `0005_comptes_roles.sql`** : `compte` (complété : identifiant, nom affiché, courriel, empreinte du mot de passe et ses paramètres, mot de passe temporaire, compteur d'échecs, blocage, administrateur du serveur, révision), `facteur` (nature TOTP, secret chiffré, dernier pas accepté, confirmé le ; prévu pour WebAuthn), `code_secours`, `session`, `permission` et `role` / `role_permission` (rôles prédéfinis créés dans chaque organisation, y compris les futures), `habilitation` (avec auteur et motif), `demande_recuperation`, `tentative_connexion` (compteurs par adresse). Les colonnes `acteur_ref` existantes accueillent l'identifiant du compte. Dictionnaire 2.12 révisé en conséquence.
- **Serveur** : module « identité » (mots de passe, TOTP, codes de secours, sessions, limitation), module « autorisations » (permissions, rôles, habilitations, périmètres) appliqué par une garde unique à toutes les routes, journal, tâche d'expiration des sessions et des habilitations. Vérification des implémentations par les vecteurs de test officiels (RFC 6238 pour le TOTP, RFC 9106 pour Argon2id).

## 12. Décisions à valider

| Repère | Décision proposée |
|---|---|
| **C1** | Autorité d'identité intégrée au serveur local, sans fournisseur externe ; un compte par personne sur le serveur, habilitations par organisation |
| **C2** | Comptes nominatifs (actif, désactivé, fermé ; jamais supprimés) ; Argon2id natif ; mots de passe de 12 à 128 caractères sans règle de composition, liste de mots de passe courants ; mot de passe temporaire à changer |
| **C3** | Message d'échec unique ; blocage après 5 échecs (15 min, doublé jusqu'à 24 h) ; limite par adresse |
| **C4** | MFA **obligatoire pour tous** : TOTP hors ligne + 10 codes de secours ; secret chiffré ; **clés matérielles / Windows Hello reportées à la phase 6** (écart à 2.11 signalé) |
| **C5** | Sessions opaques en mémoire ; 15 min d'inactivité, 8 h au plus ; confirmation MFA de moins de 5 min pour les opérations sensibles |
| **C6** | Permissions par opération, refus par défaut ; 7 rôles prédéfinis non modifiables (Approbateur et Exploitant sauvegarde avec leurs lots) |
| **C7** | Habilitation = rôle + périmètre (organisation, site, groupe) + durée facultative ; délégation limitée à ses propres droits ; au moins un administrateur du serveur |
| **C8** | Séparation appliquée par le serveur avec tests de non-fuite ; **RLS PostgreSQL reportée au durcissement de la phase 10** |
| **C9** | Premier administrateur créé depuis le gestionnaire sur le serveur, à usage unique ; le jeton local ne sert plus qu'aux fonctions techniques et au secours |
| **C10** | Récupération : codes de secours, réinitialisation par un administrateur, double contrôle pour un administrateur, secours ultime local journalisé et signalé |
| **C11** | Désactivation réversible, fermeture définitive, motif et confirmation MFA |
| **C12** | Gestionnaire toujours utilisé sur le serveur dans ce lot ; accès depuis les PC des techniciens (console LAN et Web) en phase 6 |

## 13. Découpage proposé

| Étape | Contenu | Livrable |
|---|---|---|
| 1 | Contrat 0.7.0, migration 0005, dictionnaire 2.12 révisé, ADR 0017 (levée de la réserve S1) | tests de contrat et de migration |
| 2 | Serveur : identité (mots de passe, TOTP, codes de secours, sessions, blocages), premier administrateur, récupération | tests Vitest sur PostgreSQL réel, vecteurs RFC |
| 3 | Serveur : permissions, rôles, habilitations, périmètres sur toutes les routes, auteurs nominatifs, attribution des incidents | tests de non-fuite route par route |
| 4 | Gestionnaire : connexion, MFA, confirmation, expiration, écrans « Comptes et rôles » et « Mon compte », affichage selon les droits | tests des écrans, essais sur vrai serveur |
| 5 | Installateur serveur 0.6.0, kit de test, note de tâche, essai réel | note de tâche 5.6 |

**Essai réel prévu** (il faudra un smartphone avec une application d'authentification, sans besoin d'Internet) : mettre à jour le serveur, créer le premier administrateur et inscrire le TOTP ; créer un « Technicien N1 » limité à l'agence de Garoua et vérifier qu'il ne voit que ses postes et ne peut pas modifier le parc ; provoquer un blocage par 5 mauvais mots de passe ; laisser expirer une session ; se connecter avec un code de secours ; désactiver un compte pendant qu'il est connecté ; réinitialiser un administrateur en double contrôle.
