# C1–C2 · Contrat 0.3.0 : nom d’hôte et attributs d’inventaire

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

La tâche 4.4 (`docs/phase-04/DTS-Monitor-4.4-Inventaire.md`) a montré que le contrat 0.2.0 ne permettait pas de transmettre deux informations demandées par le cahier des charges : le nom du PC et les caractéristiques propres à chaque catégorie de composant (cœurs, threads, fréquence, type de disque, passerelle, DNS…). L’agent les collectait sans pouvoir les envoyer.

## Décision

| Réf. | Décision |
|---|---|
| C1 | Propriété facultative `hostName` (texte de 1 à 63 caractères) dans le schéma `Inventory`. Le nom d’hôte est une information datée ; il n’identifie jamais un bien (les UUID restent seuls identifiants). |
| C2 | Propriété facultative `attributes` dans `InventoryItem` : objet d’au plus 20 entrées, clés de la forme `categorie.nom` (motif `^[a-z][a-zA-Z]*\.[a-z][a-zA-Z0-9]*$`), valeurs textuelles de 1 à 120 caractères. |

Le contrat passe en version **0.3.0** (ajouts compatibles : un émetteur 0.2.0 reste valide).

## Conséquences

- Modèles C# (`DtsMonitor.Contracts`), conversion de l’agent, exemples de référence et types TypeScript régénérés ; cas Ajv ajoutés pour les clés mal formées, le dépassement de 20 attributs et les valeurs vides.
- Dictionnaire `docs/phase-02/DTS-Monitor-2.12-Dictionnaire-revise.xlsx` : colonne `Edge.inventaire.nom_hote` (texte, facultative). Les attributs sont stockés dans la colonne existante `Edge.composant.attributs`.
- Les valeurs numériques des attributs sont transmises en texte ; leur interprétation (unités, tri) relève du serveur local et sera définie en phase 5.
