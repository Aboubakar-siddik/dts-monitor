# P1–P7 · Présence, veille et alertes du serveur local (contrat 0.5.0)

- **Statut :** acceptée
- **Date :** 2026-12-29
- **Validée par :** porteur du projet
- **Conception :** `docs/phase-05/DTS-Monitor-5.4-Conception-presence-et-alertes.md`

## Contexte

Le lot 5.4 met en œuvre F10 (présence, santé), F11 (alertes) et F12 (incidents) du cahier des charges. Lors de l'essai du lot 5.3, un poste mis en veille apparaissait simplement « Hors ligne » : le serveur ne distinguait pas une veille normale d'une panne ou d'une perte de réseau.

## Décision

| Réf. | Décision |
|---|---|
| P1 | Agent « en retard » après 3 cadences de signe de vie (90 s), « hors ligne » après 6 cadences (180 s), mesurés depuis le dernier signe de vie authentifié ; un lot ancien ne rétablit jamais la présence. |
| P2 | `Heartbeat.powerEvent` (`suspend`, `shutdown`) : l'agent annonce la veille ou l'arrêt ; le serveur affiche « En veille / Arrêté depuis… » et n'ouvre pas d'incident de perte de contact pour un poste annoncé. Au réveil, l'agent envoie immédiatement un signe de vie. L'annonce peut manquer (réseau déjà coupé, veille moderne, coupure de courant). |
| P3 | Évaluation des règles toutes les 60 s sur les mesures brutes : ouverture si toutes les mesures valides de la durée d'observation dépassent le seuil d'ouverture avec au moins 60 % des mesures attendues ; rétablissement symétrique avec le seuil de retour ; une absence de mesure n'ouvre ni ne rétablit ; seules les fenêtres finissant à moins de 10 minutes de l'heure du serveur sont évaluées ; perte de contact non évaluée pendant 15 minutes après le démarrage du serveur. |
| P4 | Catalogue initial : processeur > 90 % / < 80 % (5 min), mémoire > 90 % / < 85 % (5 min), espace libre < 10 % / > 15 % (alerte) et < 5 % / > 8 % (critique) sur 15 min, température > 90 °C / < 80 °C (5 min, critique), SMART dégradé ou critique, perte de contact non annoncée de 15 min. Règles versionnées et modifiables (nouvelle version à chaque modification). |
| P5 | Incident unique non clos par bien, règle et composant ; états `open` → `acknowledged` → `resolved` (constaté par le serveur) → `closed` (manuel, ou automatique 24 h après rétablissement) ; réouverture du même incident si la condition revient avant clôture ; révision et `If-Match` contre les décisions concurrentes ; transitions conservées 24 mois après clôture. |
| P6 | Reportés : services arrêtés et anomalies réseau (collecte à compléter), attribution et maintenance planifiée (comptes, lot 5.6), notifications externes. |
| P7 | Contrat 0.5.0 par ajouts : `Heartbeat.powerEvent`, `Asset.agent` (`suspended`, `shutdown`), `Rule`, `RuleList`, `RuleUpdate`, `RuleInput.severity` et `minimumCoverage`, `Incident.ruleCode`, `ruleVersion`, `component`, `acknowledgedAt`, `resolvedAt`, catégories fermées, `IncidentTransition`, `IncidentDetail` (réponse de `readIncident`). Serveur 0.5.3 à installer avant les agents 0.4.13. |

## Conséquences

Dictionnaire : `presence.annonce`, `presence.annonce_le`, `regle.cree_le`, `transition.acteur` (et `acteur_ref` facultatif), clé `evaluation` de `etat_traitement` ; 93 tables, 650 colonnes. Migration Edge `0003_presence_alertes`. L'API d'administration locale expose provisoirement règles et incidents jusqu'aux sessions de techniciens (lot 5.6), qui brancheront les routes `/edge/v1/rules` et `/edge/v1/incidents` sur les mêmes services.
