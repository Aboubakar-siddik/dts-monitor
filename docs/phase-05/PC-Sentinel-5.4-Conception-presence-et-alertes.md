# PC Sentinel · 5.4 — Conception : présence, veille et alertes

**Date :** 29/12/2026 · **Statut :** proposé, à valider avant développement · **Références :** cahier des charges §3.2 (F10, F11, F12), conception 2.3 §6, dictionnaire 2.12 (tables `presence`, `regle`, `incident`, `transition`), contrat 0.4.0 (`RuleInput`, `Incident`, `Transition`).

## 1. Objectif

Donner au serveur local une vue fiable de l'état de chaque poste et ouvrir automatiquement des incidents quand une situation anormale dure, sans cascade d'alertes ni fausse urgence :

- distinguer **agent en ligne**, **en retard**, **hors ligne**, **en veille** et **arrêté** (annoncés par le poste) ;
- évaluer des **règles d'alerte configurables** (seuil d'ouverture, seuil de retour, durée, gravité) ;
- tenir un **historique des incidents** (ouverture, prise en charge, rétablissement, clôture, réouverture) ;
- afficher et traiter les alertes dans le gestionnaire « PC Sentinel — Serveur ».

## 2. Présence et état du poste

Trois informations distinctes (cahier §3.2) :

| Information | Source | Valeurs |
|---|---|---|
| Agent | Dernier signe de vie authentifié reçu (jamais un lot ancien) | En ligne · En retard · Hors ligne · Révoqué · Jamais vu |
| PC | Dernière annonce de l'agent | Fonctionne · Veille annoncée · Arrêt annoncé · Inconnu |
| Santé | Incidents actifs du poste | Normale · Alerte · Critique |

**Délais (P1, proposition du cahier) :** signe de vie toutes les 30 s ; **en retard** après 3 cadences (90 s), **hors ligne** après 6 cadences (180 s). Les délais suivent la cadence de la politique active.

**Veille et arrêt annoncés (P2) :** au moment où Windows met le poste en veille ou l'arrête, le service de l'agent envoie un dernier signe de vie portant l'événement (`suspend` ou `shutdown`). Le serveur affiche alors « En veille depuis 10:42 » ou « Arrêté depuis 18:05 » au lieu de « Hors ligne ». Au réveil, l'agent envoie immédiatement un signe de vie (sans attendre l'échéance suivante) : le poste repasse « En ligne ».

**Limites à signaler :**
- Windows ne laisse que quelques secondes au service avant la veille : si le réseau est déjà coupé, l'annonce n'arrive pas et le poste apparaît « Hors ligne ». Une annonce est datée ; elle ne garantit pas l'état actuel.
- Sur les PC à « veille moderne » (Modern Standby), Windows n'envoie pas toujours l'avis de veille et peut garder le réseau actif par intermittence : le comportement sera constaté sur vos machines pendant l'essai réel.
- Une coupure de courant ou un arrêt forcé ne peut pas être annoncé.

## 3. Règles d'alerte

### 3.1 Principe d'évaluation (P3)

Évaluation toutes les 60 secondes, sur les mesures brutes, par poste et par composant :

- **Ouverture :** sur la durée d'observation, toutes les mesures valides dépassent le seuil d'ouverture **et** au moins 60 % des mesures attendues sont présentes.
- **Rétablissement :** sur la durée de retour, toutes les mesures valides sont revenues de l'autre côté du seuil de retour, avec le même minimum de mesures.
- Une **absence de mesure** n'ouvre ni ne rétablit un incident.
- Seules les fenêtres récentes (fin de fenêtre à moins de 10 minutes de l'heure du serveur) sont évaluées : un lot ancien rattrapé après une coupure ne crée pas une nouvelle urgence.
- Le seuil de retour, différent du seuil d'ouverture, empêche les oscillations (un CPU qui alterne 89 % / 91 % ne crée pas dix incidents).

### 3.2 Catalogue initial (P4, valeurs par défaut modifiables)

| Règle | Catégorie | Ouverture | Retour | Gravité |
|---|---|---|---|---|
| Processeur surchargé | `cpu` | > 90 % pendant 5 min | < 80 % pendant 5 min | Alerte |
| Mémoire saturée | `memory` | > 90 % utilisée pendant 5 min | < 85 % pendant 5 min | Alerte |
| Disque presque plein | `disk` | < 10 % libre pendant 15 min | > 15 % libre pendant 15 min | Alerte |
| Disque saturé | `disk` | < 5 % libre pendant 15 min | > 8 % libre pendant 15 min | Critique |
| Température excessive | `temperature` | > 90 °C pendant 5 min | < 80 °C pendant 5 min | Critique |
| Santé SMART dégradée | `smart` | dernier inventaire : disque « dégradé » ou « critique » | disque « normal » | Alerte / Critique |
| Perte de contact | `contact` | hors ligne **non annoncé** depuis 15 min | nouveau signe de vie | Alerte |

Calculs : la mémoire en pourcentage utilise `memory.used / (memory.used + memory.available)` au même instant ; l'espace libre en pourcentage utilise la capacité du volume relevée par l'inventaire. La température n'est évaluée que si le poste fournit un capteur (souvent indisponible sans pilote : la règle reste alors silencieuse, pas en erreur).

Les règles sont **versionnées** : modifier un seuil crée une nouvelle version et désactive l'ancienne ; un incident garde la version qui l'a ouvert. Au premier démarrage après une coupure du serveur, la perte de contact n'est pas évaluée pendant 15 minutes (période de réobservation, conception 2.3 §6).

## 4. Incidents

### 4.1 Cycle de vie (P5)

```
ouvert ──(prise en charge)──► pris en charge
   │                               │
   └──────(rétablissement technique automatique)──► rétabli ──(clôture humaine, ou automatique après 24 h)──► clos
                                   ▲                   │
                                   └──(la condition revient avant clôture : réouverture du même incident)
```

- **Un seul incident actif** par poste, règle et composant (`incident` unique tant que non clos).
- La **prise en charge** (acquittement humain) ne vaut pas rétablissement ; le **rétablissement** est constaté par le serveur ; la **clôture** termine l'incident (manuelle ou 24 h après rétablissement).
- Chaque changement est une **transition** datée (acteur : « serveur » ou « administrateur local », commentaire facultatif), avec révision incrémentée pour refuser une décision concurrente (contrôle `If-Match`).
- La santé du poste est la plus haute gravité de ses incidents ouverts ou pris en charge ; un incident rétabli (en attente de clôture) ne compte plus.
- Conservation : 24 mois après clôture (dictionnaire 2.12) ; incidents ouverts conservés.

### 4.2 Hors périmètre du lot 5.4 (P6)

| Élément | Raison | Lot prévu |
|---|---|---|
| Service Windows arrêté | L'agent ne relève pas encore l'état des services surveillés | Agent, évolution de la collecte |
| Anomalie réseau (latence, pertes) | Mesures non collectées aujourd'hui | Agent, évolution de la collecte |
| Attribution à un technicien, maintenance planifiée | Nécessitent les comptes techniciens (auteur, destinataire) | 5.6 |
| Notifications externes (courriel) et notification Windows | Canal, destinataires et escalade à définir avec les comptes | 5.6 / 5.7 |

## 5. Interfaces

### 5.1 Gestionnaire « PC Sentinel — Serveur »

- **Postes :** état de l'agent (« En ligne », « En retard », « Hors ligne », « En veille depuis… », « Arrêté depuis… ») et pastille de santé ; carte « Incidents » dans la fiche.
- **Nouvel écran « Alertes » :** incidents actifs (poste, règle, composant, gravité, depuis, état), filtre actifs / tous, détail avec historique des transitions, boutons « Prendre en charge », « Clôturer », « Rouvrir » avec commentaire ; compteur d'incidents actifs dans le menu.
- **Nouvel écran « Règles d'alerte » :** tableau des règles (activée, seuils, durées, gravité), modification avec contrôle des valeurs, enregistrement en nouvelle version.
- **Historique :** un point isolé (une seule heure de mesures) est dessiné comme un petit rond lisible.

### 5.2 API d'administration locale (provisoire, comme les séries du lot 5.3)

| Opération | Chemin |
|---|---|
| Lister les incidents | `GET /admin/v1/incidents?state=&cursor=&limit=` → `IncidentPage` |
| Lire un incident et ses transitions | `GET /admin/v1/incidents/{id}` |
| Traiter un incident | `POST /admin/v1/incidents/{id}/transitions` (`If-Match`) → `Incident` |
| Lister les règles | `GET /admin/v1/rules` |
| Modifier une règle | `PUT /admin/v1/rules/{code}` → nouvelle version |

Les routes `/edge/v1/...` du contrat (sessions de techniciens) seront branchées avec les comptes en 5.6 sur les mêmes services.

### 5.3 Contrat 0.5.0 (ajouts compatibles, P7)

- `Heartbeat.powerEvent` facultatif : `suspend` | `shutdown`.
- `Rule` (lecture) et `RuleInput` complété : `code`, `severity`, `minimumCoverage` (60 %), `enabled`.
- `Incident` : `ruleCode`, `component` ; `IncidentDetail` avec `transitions`.
- `Asset.agent` : ajout de `suspended` et `shutdown` à côté de `online`, `delayed`, `offline`.

Un agent 0.4.12 continue de fonctionner avec le serveur 0.5.3 (il n'envoie simplement pas d'annonce). Le serveur doit être mis à jour **avant** les agents 0.4.13.

## 6. Données (migration 0003)

| Table | Changement |
|---|---|
| `presence` | + `annonce` (`suspend` · `shutdown` · nulle), + `annonce_le` ; l'annonce est effacée au signe de vie suivant |
| `regle` | création (dictionnaire) ; `parametres` jsonb validé : sens, seuils, durées, couverture, gravité ; règles par défaut insérées |
| `incident` | création ; `etat` ∈ {open, acknowledged, resolved, closed}, `gravite` ∈ {warning, critical} ; unicité des incidents non clos |
| `transition` | création ; première transition créée avec l'incident ; révision unique par incident |
| `etat_traitement` | + clé `evaluation` (dernier passage, période de réobservation) |

Dictionnaire 2.12 révisé en conséquence (ADR 0014).

## 7. Composants et versions

| Composant | Contenu | Version |
|---|---|---|
| Contrat | Ajouts §5.3 | 0.5.0 |
| Serveur | Présence, évaluation, incidents, API admin, migration 0003 | 0.5.3 |
| Agent | Événements d'alimentation (veille, arrêt, réveil immédiat) | 0.4.13 |
| Gestionnaire | Écrans Alertes et Règles, états de présence, carte Incidents | 0.5.3 |

## 8. Tests prévus

- **Serveur (Vitest, PostgreSQL réel, horloge simulée) :** retard / hors ligne selon la cadence ; annonce de veille puis réveil ; ouverture après la durée, pas avant ; couverture insuffisante sans ouverture ; oscillation autour du seuil sans cascade ; rétablissement ; absence de mesure sans effet ; lot ancien sans nouvelle urgence ; réouverture avant clôture ; clôture automatique après 24 h ; concurrence (`If-Match` refusé) ; perte de contact non annoncée vs veille annoncée ; réobservation après redémarrage ; versions de règle ; conformité des réponses au contrat.
- **Agent (.NET) :** envoi de l'annonce sur veille et arrêt, signe de vie immédiat au réveil, rien en cas d'arrêt du service par l'utilisateur.
- **Gestionnaire :** modèles de vue (filtres, actions, erreurs, validation des seuils), rendu réel des nouveaux écrans.
- **Essai réel :** mise en veille et réveil d'un poste, charge processeur volontaire (> 90 % pendant 5 min) puis retour, arrêt d'un poste, traitement d'un incident dans le gestionnaire.

## 9. Étapes

1. Contrat 0.5.0, dictionnaire, ADR 0014, migration 0003.
2. Serveur : présence et annonces, moteur de règles, incidents, API d'administration, tests.
3. Agent 0.4.13 : événements d'alimentation, tests, MSI agent.
4. Gestionnaire : états de présence, écrans Alertes et Règles, carte Incidents, tests et rendu.
5. MSI serveur 0.5.3, note de tâche, essai réel sur les trois machines.

## 10. Décisions à valider

| Repère | Proposition |
|---|---|
| P1 | Retard après 3 cadences (90 s), hors ligne après 6 cadences (180 s) |
| P2 | Veille et arrêt annoncés par l'agent ; affichés « En veille / Arrêté depuis… » ; aucune alerte de perte de contact pour un poste annoncé |
| P3 | Évaluation toutes les 60 s ; toutes les mesures valides au-delà du seuil sur la durée, 60 % de mesures minimum ; fenêtres récentes uniquement |
| P4 | Catalogue et seuils par défaut du §3.2, modifiables dans l'écran « Règles d'alerte » |
| P5 | Cycle ouvert → pris en charge → rétabli → clos ; clôture automatique 24 h après rétablissement ; réouverture du même incident avant clôture |
| P6 | Services arrêtés, anomalies réseau, attribution, maintenance et notifications externes reportés (§4.2) |
| P7 | Contrat 0.5.0 par ajouts compatibles ; serveur 0.5.3 installé avant les agents 0.4.13 |
