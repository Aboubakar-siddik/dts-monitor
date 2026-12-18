# D1 · Dépôt Git unique

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

Le client Windows, le serveur local, le Cloud et les interfaces partagent des contrats qui évoluent ensemble. L’équipe est réduite.

## Décision

Un seul dépôt privé, à la racine du dossier de travail. Les livrables restent séparés, versionnés et étiquetés indépendamment (`agent/v…`, `edge/v…`, `cloud/v…`, `contracts/v…`).

## Conséquences

Une modification de contrat et ses consommateurs sont revus ensemble. Les règles de dépendances et les tests d’architecture doivent empêcher les couplages indésirables. Une séparation en plusieurs dépôts reste possible plus tard.
