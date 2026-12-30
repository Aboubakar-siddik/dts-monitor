# H1–H5 / S4 · Historique des mesures du serveur local

- **Statut :** acceptée
- **Date :** 2026-12-28
- **Validée par :** porteur du projet

## Contexte

Lot 5.3 de la phase 5 (F08, F13, F19). Conception : `docs/phase-05/DTS-Monitor-5.3-Plan-phase-5-et-conception-historique.md`.

## Décision

| Réf. | Décision |
|---|---|
| H1 | PostgreSQL natif, sans TimescaleDB : `observation` partitionnée par jour (UTC), partitions créées à l'avance et supprimées au-delà de la conservation par le rôle propriétaire. Réévaluation au palier 500 postes. |
| H2 | Agrégats horaires et journaliers dans `agregat` (dictionnaire 2.12 : minimum, maximum, somme, valides, attendus, révision), partitionnée par mois, recalculés toutes les 5 minutes pour les heures touchées par de nouvelles réceptions ; conservation 12 mois (dictionnaire). |
| H3 | Lecture par l'opération `readSeries` du contrat (pages de 200 points au plus) : brut jusqu'à 24 h, horaire jusqu'à 8 jours, journalier au-delà ; exposée provisoirement par l'API d'administration locale tant que les sessions de techniciens n'existent pas (lot 5.6). |
| H4 | Courbes provisoires dans la fiche d'un poste du gestionnaire, lacunes visibles. |
| H5 | Conservation des mesures brutes réglable de 7 à 30 jours (30 par défaut). |
| S4 | Table `Edge.etat_traitement` (`org_id`, `cle`, `valeur`, `mis_a_jour_le`) : repère du calcul des agrégats. |

## Conséquences

Dictionnaire : 93 tables, 646 colonnes, 165 références. Une mesure plus ancienne que la conservation, ou datée de plus
d'un jour dans le futur, est ignorée à la réception (lot accepté). Le nombre de valeurs attendues par heure découle de la
politique en vigueur au moment du calcul (approximation documentée).
