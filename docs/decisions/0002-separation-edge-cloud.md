# D2 · Serveur local et Cloud séparés

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

Le serveur local est l’autorité opérationnelle du site ; le Cloud consolide les données autorisées (phase 2.4).

## Décision

Deux applications NestJS sans module métier commun. Partage limité aux types générés depuis le contrat et aux briques techniques sans règle métier. Deux applications React distinctes partageant une bibliothèque de composants.

## Conséquences

Le Cloud ne peut pas devenir une dépendance du site. Certaines briques techniques peuvent exister en double plutôt que d’introduire un couplage métier.
