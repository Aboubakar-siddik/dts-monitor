# DTS Monitor · 5.5 — Conception : organisation du parc

**Date :** 30/12/2026 · **Statut :** validé le 31/12/2026 (O2 complété : nom du poste modifiable) · **Références :** cahier des charges §5 (organisations), §6 (identification et inventaire), §8 (état « En maintenance ») ; conception 2.4 (Edge multi-entreprises) ; diagramme de classes 2.6 vue 01 « Parc et historique des affectations » ; dictionnaire 2.12 (tables `organisation`, `site`, `groupe`, `bien`, `affectation`, `etiquette`, `tag_bien`).

## 1. Objectif

Permettre à l'administrateur, depuis le gestionnaire « DTS Monitor — Serveur », d'organiser son parc et d'identifier chaque poste physiquement :

- créer, renommer, archiver et réorganiser **organisations → sites → groupes** ;
- **déplacer** un poste d'un groupe à l'autre avec un **historique d'affectation** qui ne se réécrit jamais ;
- désigner l'**utilisateur responsable** du poste ;
- poser des **étiquettes techniques** (tags) et filtrer le parc ;
- gérer le **cycle de vie** du matériel (en service, en stock, en maintenance, réformé) ;
- **imprimer des étiquettes QR** et retrouver un poste par numéro, nom, série ou QR ;
- **enregistrer manuellement** un équipement sans agent et **réenrôler** un poste en conservant son historique ;
- voir les **agents inconnus** : connexions et enrôlements refusés.

Aujourd'hui, le serveur crée au premier démarrage une organisation, un site (préfixe `DTS`) et un groupe « Postes » ; le groupe d'un poste est déduit du code d'enrôlement utilisé. Le lot 5.5 remplace ce rattachement implicite par une affectation explicite et historisée.

## 2. Organisations, sites et groupes

### 2.1 Plusieurs organisations sur un serveur local (O1)

Un serveur local peut héberger **plusieurs organisations** (cas d'un prestataire comme DTS SARL qui supervise ses clients, prévu par la conception 2.4). Règles :

- toutes les données (postes, mesures, incidents, étiquettes) portent l'organisation et chaque requête est filtrée par organisation ;
- un poste **ne change jamais d'organisation** : son identité, son certificat et son historique appartiennent à l'organisation qui l'a enrôlé. Un transfert entre entreprises se fait par réforme puis nouvel enrôlement ;
- le gestionnaire affiche toujours l'organisation courante (sélecteur en haut des écrans « Parc » et « Postes ») ; la vue « Toutes les organisations » est en lecture seule ;
- les comptes techniciens par organisation et la séparation par politiques SQL arrivent au lot 5.6 : jusque-là, l'administrateur local voit toutes les organisations du serveur.

### 2.2 Préfixes et numéros de parc (O2)

- Chaque site a un **préfixe** de 2 à 8 caractères (`GAR`, `MAR`, `YDE`), unique dans l'organisation.
- Le numéro de parc est attribué à l'enrôlement avec le préfixe du site du groupe choisi : `GAR-PC-0001`. La séquence est propre à chaque préfixe.
- **Le numéro ne change jamais**, même si le poste est déplacé dans un autre site, et n'est **jamais réutilisé** après une réforme : l'étiquette collée sur le PC reste valable toute sa vie. Le site actuel se lit dans l'affectation, pas dans le numéro.
- Le préfixe d'un site n'est modifiable que tant qu'aucun numéro n'a été attribué avec lui.
- **Nom du poste modifiable (complément validé)** : le numéro de parc est fixe, mais le **nom d'usage** du poste
  (ex. « PC-COMPTA-01 », « Portable de la directrice ») se modifie à tout moment depuis la fiche ou l'écran « Postes »
  (1 à 120 caractères). Il est distinct du **nom Windows** relevé par l'agent (`DESKTOP-1QH6UK8`), affiché en lecture
  seule. À l'enrôlement, le nom d'usage prend la valeur du nom Windows. Chaque changement de nom est inscrit dans
  l'historique du poste (« Renommé de … en … », date, auteur) ; la recherche trouve le poste par son nom actuel, son
  nom Windows et son numéro.

### 2.3 Création, modification, archivage (O3)

| Action | Organisation | Site | Groupe |
|---|---|---|---|
| Créer | nom | organisation, nom, préfixe, fuseau horaire, coordonnées GPS facultatives | site, nom (unique dans le site) |
| Renommer | oui | oui | oui |
| Déplacer | — | — (un site reste dans son organisation) | vers un autre site de la même organisation |
| Archiver | si tous ses sites sont archivés | si tous ses groupes sont archivés | si plus aucun poste n'y est affecté |
| Supprimer | seulement si jamais utilisée | seulement si jamais utilisé | seulement si aucun poste n'y a jamais été affecté |

- **Archiver** masque l'élément, invalide les codes d'enrôlement en attente qui le visent et interdit d'y affecter des postes ; l'historique qui le cite reste lisible. Un élément archivé peut être restauré.
- Toute modification utilise un contrôle de version (`If-Match`) : deux consoles ne peuvent pas s'écraser.
- Déplacer un groupe vers un autre site n'écrit pas d'affectation pour ses postes (ils restent dans le même groupe) ; l'opération est tracée dans le journal.

## 3. Affectation, responsable et historique (O4)

Une **affectation** relie un poste à un groupe pendant une période : `début`, `fin` (vide tant qu'elle est en cours), responsable, auteur, motif.

- Au plus **une affectation ouverte par poste**. Déplacer un poste **clôt** l'affectation en cours et en **ouvre** une nouvelle, dans la même transaction ; aucune ligne passée n'est modifiée.
- **Motif obligatoire** (ex. « Mutation au service comptabilité »), auteur enregistré (« Administrateur local » jusqu'au lot 5.6).
- **Responsable** : nom de l'utilisateur du poste en texte libre (ex. « Awa Bello — Comptabilité »), 120 caractères au plus. Changer de responsable sans changer de groupe ouvre aussi une nouvelle affectation : l'historique montre qui avait le poste et quand. Ce n'est pas un compte de connexion.
- Les mesures, inventaires et incidents restent attachés au **poste**, pas au groupe : déplacer un poste ne perd ni ne recopie aucun historique.
- Déplacement **groupé** : plusieurs postes sélectionnés vers un même groupe, avec un motif commun (une affectation par poste).
- Migration des données existantes : chaque poste reçoit une affectation ouverte vers le groupe de son code d'enrôlement, datée de son installation, motif « Enrôlement ».

## 4. Étiquettes techniques (O5)

- Libellés libres : `portable`, `comptabilité`, `windows-11`, `garantie-2027`.
- Normalisation : minuscules, espaces remplacés par des tirets, 2 à 40 caractères, 20 étiquettes au plus par poste ; la recherche ignore les accents.
- Ajout et retrait depuis la fiche du poste ou en lot sur une sélection ; liste des étiquettes existantes proposée à la saisie.
- Filtre « étiquette » dans la liste des postes (combinable avec organisation, site, groupe, état et cycle de vie).
- Les étiquettes ne sont pas historisées (contrairement aux affectations) : seule la valeur actuelle compte ; leurs changements sont tracés dans le journal.

## 5. Cycle de vie du matériel (O6)

| État | Sens | Effets |
|---|---|---|
| **En service** | utilisé normalement | supervision et alertes complètes |
| **En stock** | enregistré, pas encore déployé ou rangé | aucune alerte de perte de contact |
| **En maintenance** | en réparation ou intervention prévue | aucune nouvelle alerte ; incidents en cours conservés ; affiché « En maintenance » partout (cahier §8) |
| **Réformé** | sorti définitivement du parc | installation révoquée (l'agent ne peut plus envoyer), numéro conservé et jamais réattribué, historique en lecture seule |

- Chaque changement d'état demande un motif et est tracé ; « Réformé » est définitif et demande une confirmation.
- La maintenance peut avoir une **date de fin prévue** : à cette date, le poste repasse « En service » automatiquement et ses alertes reprennent.
- Le **niveau de santé** (normal / alerte / critique) et la **présence** (en ligne, en veille…) restent affichés : un poste en maintenance qui ne répond plus se voit, sans ouvrir d'incident.

## 6. Identification : QR codes, recherche, enregistrement manuel

### 6.1 Contenu du QR code (O7)

- Le QR contient une **référence opaque aléatoire** de la forme `DTSM-7K3QX9W2PL4M` (au moins 64 bits aléatoires), **sans adresse de serveur, ni nom, ni numéro de série** : une étiquette photographiée ne révèle rien et ne donne aucun accès.
- Sous le QR, l'étiquette imprime en clair le **numéro de parc**, le nom du poste et le nom de l'organisation.
- La référence ne se résout que sur le serveur de l'organisation (« le QR ne vaut pas autorisation », dictionnaire 2.12).
- **Imprimer à nouveau** (par exemple après un changement de nom) réutilise la référence en cours : l'ancienne étiquette reste valable.
- **Remplacer** une étiquette perdue ou volée émet une nouvelle référence et **révoque** l'ancienne ; un QR révoqué scanné affiche « étiquette remplacée le … ».

### 6.2 Impression (O8)

- Depuis la fiche d'un poste (« Imprimer l'étiquette ») ou une sélection de postes (« Imprimer les étiquettes »).
- Planche A4 d'étiquettes autocollantes au format courant **63,5 × 38,1 mm (21 par page, type Avery L7160)**, avec choix de la première case libre pour réutiliser une planche entamée ; ou une étiquette par page pour une imprimante d'étiquettes.
- Impression par la boîte de dialogue Windows standard : l'administrateur peut choisir son imprimante ou « Microsoft Print to PDF » pour obtenir un PDF. Aperçu avant impression.
- Génération du QR : bibliothèque **QRCoder** (licence MIT, compatible .NET 10), à vérifier lors du développement ; aucune autre dépendance.

### 6.3 Recherche et scan

- Champ de recherche unique dans l'écran « Postes » : numéro de parc, nom du poste, nom Windows, numéro de série, adresse MAC, responsable, étiquette ou référence QR.
- **Scan** : une douchette USB (lecteur de codes-barres qui se comporte comme un clavier) saisit la référence dans le champ de recherche et ouvre directement la fiche du poste. Le scan par webcam ou smartphone est reporté au tableau de bord Web (phase 6).

### 6.4 Enregistrement manuel et réenrôlement (O9)

- **Enregistrement manuel** : créer un équipement sans agent (nom, numéro de série facultatif, groupe, responsable, étiquettes, état « En stock » ou « En service »). Il reçoit un numéro de parc et peut recevoir une étiquette QR. Il n'a ni mesures ni présence : son état affiché est « Sans agent ».
- **Code d'enrôlement visant un poste existant** : lors de la création d'un code, l'administrateur peut choisir « pour le poste GAR-PC-0007 ». L'agent qui utilise ce code s'attache à ce poste : numéro, étiquette, affectation et historique sont conservés. Usages : réinstallation de Windows, remplacement de disque, poste enregistré manuellement puis équipé de l'agent.
- Condition : l'installation précédente du poste doit être révoquée ou absente (jamais deux agents actifs sur un même poste).

## 7. Agents inconnus (O10)

Le serveur enregistre les tentatives qu'il refuse, sans jamais admettre un agent automatiquement :

| Tentative | Exemples |
|---|---|
| Enrôlement refusé | code inconnu, expiré ou déjà utilisé ; trop d'essais |
| Connexion refusée | certificat d'une autre autorité, certificat révoqué ou expiré, installation réformée |

- Informations conservées : date, adresse IP source, nom de machine annoncé (s'il est fourni), motif, nombre de répétitions ; **aucun secret** (ni code saisi, ni certificat complet).
- Regroupement par adresse et motif pour éviter qu'un poste qui réessaie toutes les 30 secondes remplisse la base ; conservation 30 jours.
- Écran « Agents inconnus » dans le gestionnaire, avec action « Créer un code d'enrôlement » pour régulariser un poste légitime.
- **Limite** : un PC sans agent qui ne contacte jamais le serveur n'est pas détecté. La découverte réseau des équipements (balayage, SNMP) relève de la cartographie réseau, plus tard ; elle ne sera jamais présentée comme un inventaire réel.

## 8. Gestionnaire « DTS Monitor — Serveur »

- **Nouvel écran « Parc »** : arbre Organisations → Sites → Groupes avec le nombre de postes ; boutons Créer, Renommer, Déplacer, Archiver / Restaurer, Supprimer (si autorisé) ; panneau de détail (préfixe, fuseau, coordonnées, postes).
- **Écran « Postes »** : sélecteur d'organisation, filtres site / groupe / étiquette / cycle de vie / état, recherche unique, sélection multiple pour déplacer, étiqueter ou imprimer.
- **Fiche du poste** : carte « Affectation » (groupe, site, responsable, depuis, bouton « Déplacer… », historique), carte « Cycle de vie », étiquettes techniques, « Imprimer l'étiquette QR ».
- **Écran « Enrôler un poste »** : choix de l'organisation, du site et du groupe pour le code ; option « pour un poste existant ».
- **Nouvel écran « Agents inconnus »**.
- Actualisation sur place comme pour les autres écrans (sélection et saisie conservées).

## 9. Contrat, base de données, serveur

- **Contrat 0.6.0** (API d'administration) : organisations, sites et groupes (liste, création, modification, archivage, restauration, suppression, `If-Match`) ; postes (création manuelle, modification du nom, du responsable, des étiquettes et du cycle de vie) ; déplacements (`POST …/assets/{id}/moves`, déplacement groupé) ; historique des affectations ; étiquettes QR (émission, révocation, résolution d'une référence) ; agents inconnus ; codes d'enrôlement avec groupe et poste cible. L'API de l'agent ne change pas : **aucune nouvelle version de l'agent** n'est nécessaire.
- **Migration `0004_organisation_parc.sql`** : tables `affectation`, `etiquette`, `tag_bien`, `evenement_bien` (historique du poste : renommage, cycle de vie, étiquettes QR), `refus` (agents inconnus) ; colonnes `cycle` et `maintenance_fin` sur `bien`, `revision` sur `organisation`, `bien_cible` sur `invitation` ; reprise des affectations existantes ; contraintes (une seule affectation ouverte par poste, pas de chevauchement, référence QR unique). Le responsable est stocké en texte (`responsable`) au lieu de la référence prévue en 2.12 (`responsable_ref`), faute d'annuaire de personnes : le le dictionnaire 2.12 révisé le documente.
- **Serveur** : services « parc » (organisations, sites, groupes), « affectations », « étiquettes » ; évaluation des alertes tenant compte du cycle de vie ; enregistrement des refus dans l'enrôlement et la poignée de main TLS ; journal des opérations d'administration.

## 10. Décisions à valider

| Repère | Décision proposée |
|---|---|
| **O1** | Plusieurs organisations par serveur local ; un poste ne change jamais d'organisation |
| **O2** | Préfixe par site ; numéro de parc attribué à l'enrôlement, **jamais modifié** lors d'un déplacement, jamais réutilisé ; **nom du poste modifiable** à tout moment, distinct du nom Windows, changements historisés |
| **O3** | Archivage au lieu de suppression dès qu'un élément a servi ; suppression seulement s'il n'a jamais été utilisé ; contrôle de version |
| **O4** | Affectations historisées (motif obligatoire, responsable en texte libre, déplacement groupé) |
| **O5** | Étiquettes techniques libres et normalisées, non historisées |
| **O6** | Cycle de vie : En service, En stock, En maintenance (alertes suspendues, fin prévue), Réformé (définitif) |
| **O7** | QR = référence opaque aléatoire, sans donnée sensible ; réimpression avec la même référence, remplacement = nouvelle référence et révocation de l'ancienne |
| **O8** | Planche A4 63,5 × 38,1 mm (21 étiquettes) ou étiquette unitaire, impression Windows / PDF, bibliothèque QRCoder |
| **O9** | Enregistrement manuel d'équipements sans agent ; code d'enrôlement visant un poste existant (historique conservé) |
| **O10** | Journal des agents inconnus (refus d'enrôlement et de connexion), sans admission automatique ; pas de découverte réseau dans ce lot |

## 11. Découpage proposé

| Étape | Contenu | Livrable |
|---|---|---|
| 1 | Contrat 0.6.0, migration 0004, dictionnaire 2.12 révisé, ADR 0016 | tests de contrat et de migration |
| 2 | Serveur : parc, affectations, étiquettes, cycle de vie, QR, agents inconnus | tests Vitest sur PostgreSQL réel |
| 3 | Gestionnaire : écrans Parc et Agents inconnus, filtres et recherche, fiche enrichie, enrôlement ciblé | tests des écrans, rendu réel |
| 4 | Impression des étiquettes QR, installateur serveur 0.5.7, kit de test, essai réel | note de tâche 5.5 |

Essai réel prévu : créer l'arborescence de l'exemple du cahier (DTS SARL → Agence Garoua → Comptabilité, Informatique, Direction ; Agence Maroua…), déplacer un poste, changer son responsable, mettre un poste en maintenance pendant une charge processeur (aucune alerte), imprimer une étiquette en PDF, rechercher un poste avec la référence du QR, réenrôler un poste existant.
