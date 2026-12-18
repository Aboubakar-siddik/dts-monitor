# V1–V3 · Socle de versions

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

Le serveur Windows embarque son runtime Node.js. Les versions doivent rester maintenues pendant la durée de vie commerciale de la première version.

## Décision

Node.js 26 LTS (fin prévue le 30/04/2029), NestJS 12, React 19, PostgreSQL 18 pour les deux distributions (fin prévue le 14/11/2030), SDK .NET 10.0.4xx (fin prévue le 14/11/2028).

## Conséquences

Les mentions de PostgreSQL 17 et de NestJS 11 dans les documents de phase 2 sont remplacées. Node.js 26 n’est pas encore installé sur le poste de développement (Node 24 présent) : installation prévue en phase 3.4. Une montée de version .NET devra être planifiée avant novembre 2028.
