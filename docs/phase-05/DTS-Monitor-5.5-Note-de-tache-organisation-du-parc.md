# DTS Monitor · 5.5 — Note de tâche : organisation du parc

**Date :** 31/12/2026 · **Conception :** `DTS-Monitor-5.5-Conception-organisation-du-parc.md` (validée, O2 complété) · **ADR :** 0016 · **Versions :** contrat 0.6.0, serveur et gestionnaire 0.5.7, agent 0.4.15 (inchangé)

## Réalisé

| Étape | Contenu | Commit |
|---|---|---|
| 1 | Contrat 0.6.0 (organisations, sites et groupes archivables, postes renommables, cycle de vie, affectations, historique du poste, étiquettes techniques et QR, agents inconnus) ; migration `0004_organisation_parc` avec reprise des affectations ; dictionnaire 2.12 révisé ; ADR 0016 | `a92d004` |
| 2 | Serveur rendu **multi-organisations** (agent rattaché à l'organisation de son installation, code d'enrôlement cherché dans toutes les organisations, politique et règles par organisation, évaluation et agrégation sur toutes les organisations) ; services organisations, sites, groupes, postes, affectations, étiquettes QR, agents inconnus ; numéro de parc selon le site du groupe ; nom personnalisé protégé de l'inventaire ; alertes suspendues en maintenance et en stock, fin de maintenance automatique ; réforme (agent révoqué, affectation et incidents clos) ; réenrôlement d'un poste existant | `524be2e` |
| 3 | Gestionnaire 0.5.7 : organisation courante dans la barre latérale ; écran « Parc » ; écran « Postes » sur le parc (postes avec et sans agent, recherche unique, filtres, poste sans agent) ; fiche (renommage, étiquettes, affectation, cycle de vie, QR, historique) ; enrôlement vers un groupe ou pour un poste existant ; écran « Agents inconnus » | `73815ba` |
| 4 | Impression des étiquettes QR (planche A4 de 21 étiquettes 63,5 × 38,1 mm avec case de départ, ou étiquette unitaire ; aperçu puis impression Windows ou PDF ; QR vectoriel, correction d'erreur M) ; installateur serveur 0.5.7 ; kit de test | ce commit |

## Tests automatisés

- Serveur (Vitest, PostgreSQL et TLS réels) : 87 tests, dont 16 pour le parc : références QR et normalisation, reprise des affectations par la migration 0004, organisation créée avec politique et règles, contrôle de version (428 / 412), arborescence de l'exemple du cahier des charges, enrôlement dans l'organisation et le site du code (`GAR-PC-0001`), préfixe figé, renommage non écrasé par l'inventaire, recherche sans accent / nom Windows / MAC / QR, déplacements historisés, archivage et suppression selon l'usage, maintenance sans alerte puis reprise automatique, émission et remplacement d'étiquette, poste sans agent puis réenrôlement, réforme, agents inconnus regroupés sans secret, archivage et suppression d'organisation.
- Gestionnaire : 57 tests, dont 16 pour le lot (organisation courante, écran Parc, liste et filtres, fiche, conflit de version, QR, poste sans agent, enrôlement ciblé, agents inconnus, impression, codage QR), rendu réel des 9 écrans et d'une planche d'étiquettes, et bout en bout du parc par le client du gestionnaire contre le vrai serveur et une vraie base.
- Vérification indépendante : les QR d'une étiquette unitaire et des cases 1 et 21 d'une planche rendue à 200 ppp sont relus correctement par un décodeur tiers (jsQR) ; les cases tombent aux positions de la planche L7160.
- Contrat : 36 tests TypeScript, 38 tests .NET. Suite .NET complète : un test de collecte réelle reste instable quand toute la suite tourne en parallèle (connu, réussit seul).

## Limites

- Impression : l'alignement dépend de l'imprimante ; imprimer à l'échelle 100 % (« taille réelle »). Une imprimante qui ajoute ses propres marges peut décaler la planche de quelques millimètres : faire un essai sur papier ordinaire superposé à une planche.
- Scan : douchette USB seulement (saisie clavier dans la recherche) ; webcam et smartphone au tableau de bord Web (phase 6).
- Agents inconnus : un PC sans agent qui ne contacte jamais le serveur n'est pas détecté (pas de découverte réseau dans ce lot).
- Agrégats journaliers : fuseau du plus ancien site actif de l'organisation.
- API d'administration toujours provisoire (jeton local, pas de clé d'idempotence) jusqu'aux comptes techniciens du lot 5.6 ; l'administrateur local voit toutes les organisations.

## Essai réel à faire

Mise à jour du serveur (0.5.6 → 0.5.7, migration 0004) puis, dans le gestionnaire :

1. Parc : créer « DTS SARL », ses sites « Agence Garoua » (GAR) et « Agence Maroua » (MAR), les groupes Comptabilité, Informatique, Direction, Administration.
2. Enrôler un poste dans « Agence Garoua › Comptabilité » : numéro `GAR-PC-0001`.
3. Renommer le poste, ajouter des étiquettes, le déplacer vers Maroua avec un responsable : le numéro ne change pas, l'historique garde chaque étape.
4. Mettre un poste en maintenance pendant une charge processeur : aucune alerte ; à la fin prévue, retour « En service ».
5. Imprimer une étiquette en PDF (« Microsoft Print to PDF »), puis une planche ; rechercher le poste avec la référence du QR.
6. Enregistrer un poste sans agent, puis le réenrôler avec un code « pour un poste existant ».
7. Saisir un mauvais code d'enrôlement sur un agent : la tentative apparaît dans « Agents inconnus ».
