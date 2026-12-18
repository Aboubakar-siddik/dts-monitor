# D3 · Hébergement sur GitHub

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

Le dépôt doit être privé, sauvegardé hors du poste et vérifié par une intégration continue capable de compiler WPF sous Windows.

## Décision

Dépôt privé GitHub, intégration continue GitHub Actions avec exécuteurs Windows et Linux.

## Conséquences

Le compte et le dépôt GitHub sont créés par le porteur du projet. Les règles de protection de branche disponibles dépendent de l’offre GitHub choisie. Aucun secret n’est versionné ; les secrets d’intégration continue seront stockés dans GitHub.
