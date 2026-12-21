# PC Sentinel · 4.11 (partie 1) — Interface de l’agent

**Tâche réalisée le 21/12/2026, à valider.** Partie 1 selon `docs/decisions/0010-feuille-de-route-test-lan.md` : accueil, diagnostic, assistant d’enrôlement, icône de notification. Partie 2 (après le test sur réseau local) : écrans Performances et Paramètres.

## 1. Architecture

| Élément | Rôle |
|---|---|
| `PipeAgentConnection` | Seul accès aux données : canal local (4.10), ouvert à chaque opération, service propriétaire vérifié. L’interface ne lit ni la base ni les clés. |
| `MainViewModel` | Navigation, actualisation toutes les 5 s fenêtre ouverte (toutes les minutes réduite), état « service arrêté ». MVVM avec `CommunityToolkit.Mvvm` 8.4.2 (MIT). |
| `HomeViewModel` | État du poste (supervisé, non enrôlé, révoqué, stockage indisponible, service arrêté), serveur, dernier envoi confirmé daté, lots en attente, cadences, protection de la clé, échéance du certificat, travaux et anomalies. |
| `DiagnosticViewModel` | Session (utilisateur standard ou administrateur), version, autodiagnostic du service. |
| `EnrollmentViewModel` | 1) adresse + empreinte → vérification par le service ; 2) code, demandé seulement après vérification, effacé après chaque tentative ; reprise d’une demande en attente ; relance en administrateur (confirmation Windows) pour un utilisateur standard. Toute modification de l’adresse ou de l’empreinte annule la vérification. |
| `App`, `TrayIcon` | Instance unique par session (une seconde ouverture affiche la fenêtre existante), icône de notification (ouvrir, actualiser, quitter l’interface sans arrêter la collecte), fermer la fenêtre la réduit. Arguments : `--tray`, `--page enrollment`, `--dev-console`. |

## 2. Captures (rendu réel des vues, données d’essai)

![Accueil, poste non enrôlé](captures-4.11/2-accueil-non-enrole.png)
![Accueil, poste supervisé](captures-4.11/3-accueil-supervise.png)
![Assistant d’enrôlement, administrateur](captures-4.11/5-enrolement-administrateur.png)
![Diagnostic](captures-4.11/6-diagnostic.png)

La revue visuelle a conduit à quatre corrections : carte vide affichée quand le service est arrêté, navigation non surlignée, empreinte tronquée, libellé des cadences.

## 3. Tests

Modèles de vue : service arrêté distingué d’une panne réseau ; poste non enrôlé ; poste supervisé avec données datées et anomalies ; installation révoquée ; diagnostic ; enrôlement interdit à un utilisateur standard et relance élevée (acceptée, refusée) ; code demandé seulement après vérification et effacé après usage (réussite et refus) ; modification de l’adresse ; serveur non reconnu ; refus du service affiché. Rendu : six écrans rendus sans aucune erreur de liaison de données.

Essai réel : application lancée contre le service en console, connexion établie sans erreur, 84 Mio de mémoire, instance unique respectée.

Solution complète : **427 tests réussis**, compilation sans avertissement.

## 4. Limites

- Pas d’écran Performances ni Paramètres dans cette partie : aucune fonction non opérationnelle n’est affichée.
- Le lancement automatique de l’interface à l’ouverture de session sera configuré par l’installateur (étape suivante).
