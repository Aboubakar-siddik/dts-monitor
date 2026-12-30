# DTS Monitor · 2.12 — Revue finale de conception

**Décision demandée : valider la conception de référence pour préparer l’environnement, sans autoriser le développement ni la mise en production.** La phase 2.11 est approuvée. Les objectifs de performance, d’autonomie et de reprise ne sont pas encore démontrés.

## 1. Conclusion et ordre de référence

L’architecture retenue répond à la priorité : les postes Windows 11 transmettent leurs mesures au serveur du site, sans dépendre du Cloud. La console native Windows et le tableau de bord Web gèrent le même parc. Un site voulant rester autonome en cas de rupture intersites doit disposer de son propre Edge. Un Edge unique ne garantit pas la continuité si son hôte tombe en panne.

Le dictionnaire révisé et le contrat OpenAPI 0.2.0 de cette phase remplacent, pour les décisions A, B et S3, les instantanés 2.9 et 2.10. Ces derniers restent disponibles pour l’historique. Le guide métier 2.10 et la matrice 2.11 restent applicables hors précisions ci-dessous. Les diagrammes UML décrivent les concepts, pas une migration de base. Les objets techniques additionnels ne nécessitent pas de nouveaux cas métier.

## 2. Corrections intégrées

| Décision | Correction | Vérification attendue sur le futur produit |
|---|---|---|
| A | Révisions positives sur les sites et groupes locaux et les organisations centrales. L’API contrôle les modifications avec une révision forte. | Avec deux interfaces ouvertes, la première modification est conservée. La seconde reçoit une réponse de conflit de version sans écrasement. |
| B1 | Registre Cloud des invitations de site, distinct des invitations d’installation du parc local. | Une interruption ne crée pas un second rattachement. Aucun code secret n’est restitué à nouveau. |
| B2 | Un registre des créations humaines sur chaque serveur, distinct de la réception des mesures et événements. | Une demande répétée reste soumise aux droits courants et ne crée pas deux objets. Une même clé de demande ne peut pas couvrir deux contenus différents. |
| S3 | Un journal d’instance par serveur complète l’audit d’entreprise. | Un refus avant identification ou une décision de plateforme n’est pas associé à un client fictif. Les vues d’entreprise ne donnent pas accès à ces traces. |

**Modèle cible :** 6 tables du poste, 58 de l’Edge et 26 du Cloud. Le total de 90 tables, 625 colonnes et 161 relations inclut les lots futurs, pas uniquement le pilote. Aucun lien de base de données entre les trois déploiements. Les nouvelles références figurent dans l’onglet « API révisée ».

## 3. Périmètre du premier pilote local

| Livrable | Inclus pour la première recette | Condition de sortie |
|---|---|---|
| Client Windows | Application de bureau WPF, service .NET 10, enrôlement, inventaire de base, CPU, RAM, volumes, débits, qualité et cache SQLite. | Collecte sans session utilisateur, après redémarrage et quand la fenêtre est fermée. Pas de valeur inventée. |
| Serveur du site | NestJS, TypeScript, PostgreSQL avec partitionnement natif, traitements différés et supervision de la plateforme. Une distribution Windows native EXE et une distribution Linux Docker Compose. | Démarrage hors Internet et persistance après redémarrage, vérifiés sur les deux distributions. |
| Administration | Console WPF sans navigateur et tableau de bord React de même portée ; diagnostic technique local Windows séparé. | Tous deux gèrent les biens et incidents dans les mêmes limites. Toute modification concurrente est signalée. |
| Continuité | Identité locale, MFA, alertes et audit, sauvegarde hors hôte, restauration isolée. | Exercices séparés de panne Internet, perte du lien agent–Edge et perte de l’hôte. |

Premier palier de 10 postes, puis 100 dans une agence autorisée. Objectifs de qualification ultérieurs : 500 par site et 5 000 consolidés. Le pilote reste en lecture seule vis-à-vis des PC : la gestion des fiches et incidents n’est pas une commande système. Les capteurs spécialisés, le contrôle à distance, les fonctions multisites et le service Cloud ne sont pas des prérequis du premier pilote. La recette complète de synchronisation attend la phase 8.

## 4. Précisions qui évitent des contradictions

- **Autonomie.** Trente jours sans Internet supposent un Edge et un LAN disponibles. Le cache de 24 h concerne une absence de liaison entre le PC et son Edge. Les 37 jours de capacité de file sont une marge de stockage, pas une durée de purge ni une garantie de licence.
- **Hébergement.** Windows 11 est la cible client. Pour héberger le serveur en production, qualifier Windows Server 2022/2025 avec bureau et Linux Docker. Windows 11 Pro reste une possibilité d’étude sans promesse commerciale avant confirmation des droits applicables.
- **Durabilité.** Un accusé de réception valide le stockage durable du lot, pas la disponibilité d’un graphique ni une sauvegarde hors hôte. La perte maximale d’une heure et la reprise sous quatre heures sont des objectifs de sinistre distincts, à mesurer.
- **API.** Les 65 opérations sont des contrats métier. Les quatre opérations d’inscription ou de reprise sans session initiale ne sont pas des opérations anonymes. Les événements machine et les écritures humaines ont des mécanismes de reprise différents. Ne pas ajouter de commandes distantes au pilote.
- **Historique de la documentation.** Les anciens nombres de tables et de champs restent corrects pour la version 2.9. La référence de travail pour les prochaines phases est le classeur 2.12.

## 5. Conditions avant développement ou mise en service

| Échéance | Point restant | Critère pour lever la réserve |
|---|---|---|
| Avant développement de l’identité | S1 : fournisseur d’identité local et central. | Choisir une solution compatible avec WPF sans navigateur et le Web. Documenter ouverture, MFA hors Internet, récupération, fermeture et révocation. La console n’a pas besoin d’un accès direct à PostgreSQL. |
| Avant développement de l’enrôlement | S2 : gestion des identités machine. | Qualifier un composant éprouvé pour le rattachement, la reprise, la rotation, le renouvellement local et la révocation. Compléter le contrat d’interopérabilité ; un champ de preuve générique ne suffit pas. |
| Avant migration | Compatibilité des dépendances, protection du cache et contrats de reprise. | Vérifier la redistribution commerciale, le chiffrement retenu, les limites des inventaires volumineux et les durées de rétention. Proposition : au moins 48 h pour les créations humaines déjà terminées, sans purge des opérations en cours. |
| Avant le pilote | Vie privée et capacités réelles. | Autoriser le parc de test, contrôler les données collectées, définir les responsabilités et vérifier les versions Windows, le stockage, les alertes, l’autonomie et la restauration. |
| Avant le Cloud commercial | Hébergement, licences et engagement de service. | Fixer la juridiction, le budget, la conservation, l’expiration commerciale pendant une panne et les objectifs de reprise Cloud. Aucune location de VPS requise pour la prochaine étape. |

## 6. Contrôles documentaires et limites

- Les 27 exigences fonctionnelles sont référencées dans les 40 cas d’utilisation. Chaque cas renvoie à une ou plusieurs des 16 séquences ; chacune de ces séquences figure dans les neuf vues de déploiement. L’onglet « Parcours » rassemble ces liens. Une référence ne démontre pas la couverture complète du besoin.
- Les 55 concepts métier sont présents dans l’onglet UML. Les clés primaires, colonnes, types des références, clés de partition et références internes du classeur révisé ont été contrôlés et les livrables relus après écriture.
- Les 65 opérations et leurs permissions correspondent à la matrice 2.11. Les 84 schémas JSON, les références internes et les exemples intégrés au contrat ont été contrôlés. Ce contrôle n’est pas une certification OpenAPI complète. Trente et un cas ont des opérations métier associées ; neuf sont locaux ou futurs.
- Les 12 exigences non fonctionnelles restent des objectifs de recette, pas des résultats mesurés. Les scénarios de sécurité de phase 2.11 n’ont pas été exécutés. Ni installation, ni création de base, ni déploiement, ni essai de charge n’ont eu lieu pendant cette revue.

## 7. Décision de passage

**Recommandation : accepter la conception sous réserves pour la seule phase 3.** Commencer par l’inventaire de l’environnement de développement, les versions et les licences avant toute installation. La préparation ne vaut pas accord de développer l’agent ni de commercialiser le produit. La phase 3 attend l’autorisation explicite du porteur de projet.
