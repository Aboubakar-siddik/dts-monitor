# PC Sentinel · 5.3 — Plan de la suite de la phase 5 et conception du lot « Historique des mesures »

**Validée le 28/12/2026 (ADR 0013).** Référence : cahier des charges § 7 (phase 5 · Edge) et exigences F01, F02, F10, F11,
F12, F13, F19, F20, F21, F27. Déjà réalisé : serveur minimal, enrôlement réel, ingestion, gestionnaire et installateur Windows (5.1, 5.2).

## 1. Découpage proposé

| Lot | Contenu | Exigences |
|---|---|---|
| **5.3 Historique des mesures** | Conservation 30 jours, agrégats horaires et journaliers, séries 1 h / 24 h / 7 j / 30 j / période libre avec lacunes visibles ; courbes dans la fiche d'un poste | F08, F13, F19 |
| 5.4 Présence et alertes | Règles configurables (processeur, mémoire, disque, perte de contact), durée et retour à la normale, incidents dédoublonnés, notification locale | F10, F11, F12 |
| 5.5 Organisation du parc | Organisations, sites, groupes, déplacement sans réécrire l'historique, étiquettes, numéros par site | F02, F05 |
| 5.6 Comptes techniciens | Utilisateurs, rôles, MFA local, sessions, désactivation ; remplace le jeton d'administration pour la gestion du parc | F01 |
| 5.7 Audit, sauvegarde, restauration | Journal consultable, sauvegarde vérifiée, restauration sur environnement vierge | F20, F21 |
| 5.8 Distribution Linux | Images Docker, Compose, lot importable hors ligne | F27 |
| 4.12 Recette de l'agent | En parallèle, dès le retour de l'essai de mise à jour 0.4.11 → 0.4.12 | Clôture phase 4 |

Les écrans de gestion du parc relèvent de la phase 6 (console WPF et tableau de bord Web). D'ici là, les nouvelles
fonctions sont visibles dans le gestionnaire du serveur, de façon **provisoire** (le cahier des charges sépare le
gestionnaire technique de la gestion du parc).

## 2. Lot 5.3 — Décisions à valider

| Réf. | Proposition | Justification |
|---|---|---|
| H1 | **PostgreSQL natif**, sans TimescaleDB pour l'instant : table des observations partitionnée par jour, suppression des partitions de plus de 30 jours. | TimescaleDB impose une extension à installer sur le PostgreSQL du client et, pour ses fonctions d'agrégation et de compression, la licence Timescale (avis aux clients, schéma non modifiable par eux). Volumes du pilote (10 à 100 postes) compatibles avec PostgreSQL natif. Réévaluation au palier 500 postes. |
| H2 | **Agrégats horaires et journaliers** (minimum, moyenne, maximum, nombre de valeurs valides et attendues), calculés par le serveur toutes les 5 minutes ; les valeurs brutes restent consultables 30 jours. | Graphiques 7 j et 30 j rapides ; lacunes mesurables |
| H3 | Lecture des séries par l'**API de consultation du contrat** (`readSeries`, déjà spécifiée) : brut jusqu'à 24 h, horaire jusqu'à 7 j, journalier au-delà ; chaque point indique son niveau d'agrégation et les lacunes. | Conforme au contrat 0.4.0 (F13) |
| H4 | Affichage **provisoire** dans la fiche d'un poste du gestionnaire : courbes processeur, mémoire, espace libre et réseau sur 1 h, 24 h, 7 j, 30 j, avec trous visibles. | Démonstration avant la console de la phase 6 |
| H5 | Durée de conservation réglable de 7 à 30 jours dans la configuration du serveur, 30 jours par défaut. | F19 ; place disque maîtrisée |

## 3. Tests prévus

Partitionnement et suppression des partitions anciennes, calcul des agrégats (valeurs, lacunes, qualité), sélection du
niveau d'agrégation, conformité des réponses au contrat, rendu des courbes ; essai réel sur le serveur installé avec les
postes du réseau local.

## 4. Limites assumées

Pas de compression ; volumes au-delà de 100 postes non qualifiés dans ce lot ; écrans définitifs en phase 6.
