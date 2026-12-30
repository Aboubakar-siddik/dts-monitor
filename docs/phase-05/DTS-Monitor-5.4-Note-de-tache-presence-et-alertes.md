# DTS Monitor · 5.4 — Note de tâche : présence, veille et alertes

**Date :** 29/12/2026 · **Conception :** `DTS-Monitor-5.4-Conception-presence-et-alertes.md` · **ADR :** 0014 · **Versions :** contrat 0.5.0, serveur 0.5.3, agent 0.4.13

## Réalisé

| Étape | Contenu | Commit |
|---|---|---|
| 1 | Contrat 0.5.0 (`Heartbeat.powerEvent`, `Rule`, `RuleList`, `RuleUpdate`, `IncidentDetail`, `IncidentTransition`, compléments d'`Incident` et d'`Asset`) ; dictionnaire 2.12 (93 tables, 650 colonnes) ; ADR 0014 ; migration `0003_presence_alertes` | `4484cc7` |
| 2 | Serveur : présence (en ligne, en retard après 3 cadences, hors ligne après 6, veille et arrêt annoncés) ; catalogue de 7 règles versionnées ; évaluation toutes les 60 s ; incidents (ouverture, réouverture avant clôture, rétablissement, clôture automatique 24 h, aggravation SMART) ; API d'administration (règles, incidents, `If-Match`) ; santé des postes | `1c54e3a` |
| 3 | Agent 0.4.13 : annonce de veille (`PBT_APMSUSPEND`) et d'arrêt du système dans un délai de 3 s, signe de vie demandé 5 s après le réveil ; rien n'est annoncé quand seul le service est arrêté | `94bd886` |
| 4 | Gestionnaire 0.5.3 : écrans « Alertes » (pastille du nombre d'incidents actifs, prise en charge, clôture, réouverture, historique) et « Règles d'alerte » ; états « En retard », « En veille depuis… », « Arrêté depuis… » ; santé dans la liste des postes ; carte « Incidents » de la fiche ; points isolés de l'historique dessinés en ronds | ce commit |

Correctifs annexes : accents corrompus de deux fichiers du serveur (dont deux messages d'erreur d'enrôlement).

## Tests automatisés

- Serveur (Vitest, PostgreSQL réel, horloge simulée) : 71 tests, dont 13 nouveaux pour la présence et les alertes (catalogue, versions et refus, réobservation au démarrage, retard / hors ligne / veille / arrêt, ouverture après la durée, absence de cascade, oscillation sans effet, rétablissement, réouverture, données manquantes, couverture insuffisante, mesures anciennes, mémoire et disque en pourcentage, SMART, `If-Match` 428 / 412 / 409 / 422, perte de contact vs veille annoncée, règle désactivée, pagination, clôture automatique). Contrat : 36 tests TypeScript, 38 tests .NET.
- .NET : 506 tests ; nouveaux : planificateur (exécution immédiate), annonce de l'agent, superviseur, relais d'alimentation, écrans Alertes et Règles, client (`If-Match`, pagination), rendu réel des 7 écrans du gestionnaire.
- Fragilité constatée : trois tests de collecte réelle (budgets de 2 à 5 s) échouent lorsque toute la suite tourne en parallèle et réussissent seuls ; à exécuter en série dans une prochaine tâche.

## Limites

- L'annonce de veille dépend de Windows : réseau déjà coupé, veille moderne ou coupure de courant → le poste apparaît « Hors ligne » (puis incident de perte de contact après 15 min).
- Services arrêtés, anomalies réseau, attribution, maintenance et notifications externes : reportés (ADR 0014, P6).
- API d'administration provisoire (jeton local) jusqu'aux comptes techniciens du lot 5.6.

## Essai réel (30/12/2026, réseau local, 2 postes)

- Agent 0.4.13 mis en veille : le poste s'affiche « En veille depuis 10:11 », sans incident de perte de contact.
- Incident « Processeur surchargé » ouvert automatiquement sur un poste chargé à 100 % pendant 5 minutes, puis pris en
  charge dans le gestionnaire (historique : « Ouvert · Serveur », « Pris en charge · Administrateur local »).
- Correctifs issus de l'essai (gestionnaire 0.5.4) : seuls les boutons utiles à l'état de l'incident sont affichés,
  confirmation visible et conservée par l'actualisation, explication de l'état, libellé sans composant « system »,
  chevauchement du titre de la fiche.
- Renommage DTS Monitor (ADR 0015) puis correction du SID des services dans les installateurs (agent 0.4.15,
  serveur 0.5.6) : installation validée par le porteur du projet.
- Non observés lors de cet essai : perte de contact de 15 minutes et clôture automatique après 24 heures (couverts par
  les tests automatisés).

**Lot 5.4 clos.**
