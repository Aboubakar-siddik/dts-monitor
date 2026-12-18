# N1 · Langues et nommage

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

Le dictionnaire de données validé utilise des noms français ; le contrat d’API utilise des champs anglais ; le produit sera commercialisé.

## Décision

Code source en anglais. Noms de tables et de colonnes selon le dictionnaire 2.12. Champs JSON en camelCase selon le contrat 0.2.0. Textes d’interface en français dans des fichiers de ressources traduisibles.

## Conséquences

Une correspondance explicite est maintenue dans la couche d’infrastructure entre noms de code et noms de base. L’ajout d’autres langues ne nécessite pas de modifier le code.
