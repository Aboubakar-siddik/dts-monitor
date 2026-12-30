# DTS Monitor · 4.1 — Domaine de l’agent

**Tâche réalisée le 18/12/2026, à valider.** Projet : `src/windows/DtsMonitor.Agent.Domain` (net10.0, aucune dépendance à Windows, au stockage ou au réseau).

## 1. Contenu

| Élément | Rôle | Règles garanties |
|---|---|---|
| `Metric`, `MeasurementUnit`, `MetricCatalog` | Indicateurs et unités du contrat | Unité imposée par indicateur ; pourcentage entre 0 et 100 ; octets et débits positifs ; valeur finie |
| `ObservationQuality` | Qualité d’une mesure | Sept états, dont « non pris en charge », « accès refusé » et « en préparation » |
| `Observation` | Mesure datée | Valeur présente uniquement si la mesure est valide ; date obligatoire en UTC ; repère de composant de 1 à 100 caractères |
| `BatchId` | Identifiant de lot | UUID non vide, version 7 (ordonné dans le temps), conservé à chaque renvoi |
| `MeasurementBatch` | Lot immuable | 1 à 500 observations, séquence strictement positive, copie défensive du contenu |
| `DeliveryOutcome` | Résultat d’un envoi | Accepté, doublon, nouvel envoi, refus, conflit, absence de résultat ; code obligatoire pour les résultats négatifs ; délai serveur entre 1 s et 24 h |
| `BatchDelivery` | Suivi de livraison | Retirable uniquement après confirmation ; absence de résultat ou nouvel envoi = lot conservé ; refus et conflit = lot isolé, jamais livré ; états finaux non modifiables |
| `RetryPolicy` | Délai avant nouvel envoi | 5 s initiales, doublement à chaque échec, plafond de 15 min, part aléatoire (50 à 100 %), délai du serveur respecté |
| `DeliverySummary` | Synthèse pour l’interface | Alerte à 80 % de l’espace réservé, état « plein » prioritaire, ancienneté du plus ancien lot |

## 2. Tests

Projet `tests/windows/DtsMonitor.Agent.Domain.Tests` : **74 tests, tous réussis**. Ensemble de la solution : 100 tests réussis, compilation sans avertissement.

Exemples de comportements vérifiés :

- un CPU réellement à 0 % reste une valeur valide, alors qu’une température non prise en charge n’a aucune valeur ;
- une date à l’heure de Paris (UTC+1) est refusée ;
- après une réponse perdue, le serveur répond « doublon » et le lot devient retirable, sans double enregistrement ;
- un lot refusé n’est plus jamais renvoyé ni considéré comme livré ;
- les délais s’allongent à chaque échec successif sans dépasser 15 minutes ;
- 800 octets utilisés sur 1 000 déclenchent l’alerte, même avec peu de lots en attente.

## 3. Limites

Le lot d’inventaire sera ajouté avec le collecteur d’inventaire (tâche 4.4). Les états d’identité et d’enrôlement seront modélisés avec la tâche 4.8. Les correspondances avec les noms JSON du contrat relèvent de la tâche 4.2.
