# PC Sentinel · 4.5 — Planificateur de collecte

**Tâche réalisée le 18/12/2026, à valider.** Prérequis appliqué : contrat 0.3.0 (C1, C2), voir `docs/decisions/0007-contrat-0-3-0-inventaire.md`.

## 1. Architecture

| Couche | Contenu |
|---|---|
| Domaine (`Agent.Domain/Policies`) | `CollectionPolicy` : politique locale par défaut (révision 0 : signe de vie 30 s, mesures 60 s, inventaire 24 h) ; évaluation d’une politique reçue selon les bornes du contrat ; refus `INTERVAL_OUT_OF_BOUNDS`, `STALE_REVISION`, `INVALID_REVISION` ; la dernière politique valide reste en vigueur. `PolicyDecision` : appliquée ou refusée, changement effectif. |
| Domaine (`Agent.Domain/Batches`, `Inventory`) | `BatchDraft` : contenu d’un lot avant écriture ; découpage des observations en lots de 500 au plus. `InventoryRefreshRule` : envoi de l’inventaire au premier relevé, en cas de changement d’empreinte, à l’échéance de la politique ou si l’horloge a reculé ; jamais pour un relevé vide. |
| Application (`Agent.Application/Outbox`, `Inventory`) | Ports `IBatchOutbox` (écriture atomique, identifiant et séquence attribués par la file) et `IInventoryStateStore` (dernier relevé mis en file). Implémentations durables en tâche 4.6. |
| Application (`Agent.Application/Scheduling`) | `CollectionPolicyHolder` (politique partagée, notification des changements), `JobScheduler`, `ScheduleStagger`, `CollectionIntervals`, travaux `MeasurementJob` et `InventoryJob`. |
| Infrastructure (`Transport`) | `AgentContractMapper.ToDto(PolicyDecision)` → `ApplicationResult` du contrat. |

## 2. Règles du planificateur

| Règle | Mise en œuvre |
|---|---|
| Cadence sans dérive | Échéance suivante = échéance précédente + intervalle, indépendamment de la durée d’exécution ou d’un réveil tardif. |
| Horloge | Horloge monotone : un changement d’heure ou de fuseau ne décale pas les collectes. |
| Étalement du parc | Premier démarrage décalé de façon pseudo-aléatoire mais stable par installation et par travail (SHA-256 de la graine), dans [0, min(intervalle, 5 min)). |
| Aucun chevauchement | Échéance ignorée (et comptée) si l’exécution précédente du même travail n’est pas terminée. |
| Délai maximal | Annulation demandée au-delà du délai du travail ; un travail qui ne s’arrête pas est signalé « en dépassement » et n’empêche pas les autres. |
| Pas de rafale après veille | Une seule exécution au réveil, puis retour sur la grille ; les échéances perdues sont comptées. |
| Politique | Changement pris en compte immédiatement (réveil du planificateur) ; une politique refusée ne modifie rien. |
| Arrêt | Annulation transmise aux travaux ; attente de 10 s au plus. |

| Travail | Cadence | Contenu |
|---|---|---|
| Mesures rapides | Intervalle des mesures (60 s par défaut) | Processeur, mémoire, débits réseau |
| Volumes | max(intervalle des mesures, 5 min) | Espace des volumes fixes |
| Inventaire | Relevé toutes les heures | Mise en file seulement si changement ou échéance de la politique (24 h par défaut) |
| Signe de vie | Intervalle du signe de vie | Branché en tâche 4.7 (livraison) |

L’état de chaque travail (prochaine échéance, exécutions, échéances ignorées ou perdues, dernière issue, anomalies partielles, durée) est disponible pour l’interface locale (tâche 4.10).

## 3. Ce qui n’est pas encore actif

Le planificateur n’est pas encore démarré par le service Windows : il le sera en tâche 4.9, une fois la file durable (4.6) et la livraison (4.7) disponibles. Aucune collecte périodique ne s’exécute donc aujourd’hui sur le poste.

## 4. Dépendance ajoutée

`Microsoft.Extensions.TimeProvider.Testing` **10.11.1** (Microsoft, licence MIT, cible net10.0), dans les projets de tests uniquement : horloge simulée avec minuteries. La série 11.x vise .NET 11 et n’est pas retenue.

## 5. Tests

Domaine : bornes inclusives et refus hors bornes, révision antérieure, même révision identique ou différente, révision non positive, longueur des codes ; découpage 1 201 → 500/500/201 ; motifs d’envoi de l’inventaire. Application (horloge simulée) : décalage stable et réparti, aucune exécution avant échéance, grille sans dérive malgré un réveil tardif, aucun chevauchement, travail bloqué isolé et signalé, délai maximal, échec enregistré puis reprise, veille d’une heure sans rafale, changement et refus de politique, boucle réelle réveillée par un changement de politique et arrêtée proprement ; travaux de mesure (séquences consécutives, collecteur en échec signalé, aucun lot vide) et d’inventaire (premier relevé, sans changement, changement, échéance, échec d’écriture sans mise à jour de l’état, relevé vide). Infrastructure : conversion vers `ApplicationResult` ; deux exécutions réelles avec les sources Windows produisant des lots conformes au contrat.

Solution complète : **275 tests réussis**, compilation sans avertissement ; tests du planificateur stables sur 10 passages consécutifs.

## 6. Limites

Si l’horloge monotone de Windows ne progresse pas pendant la veille, la collecte reprend simplement au réveil sur l’échéance suivante. Un travail qui ignore l’annulation reste bloqué jusqu’à sa fin (signalé, sans chevauchement). La graine d’étalement sera l’identifiant d’installation, persisté en tâche 4.6.
