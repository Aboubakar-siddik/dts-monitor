# PC Sentinel · 4.11 partie 2 — Écrans Performances et Paramètres

**Tâche réalisée le 23/12/2026.** Conception validée : `PC-Sentinel-4.11-Conception-partie-2.md` (P1 à P4). Agent 0.4.12.

## Réalisé

| Élément | Fichiers |
|---|---|
| Mesures récentes en mémoire (dernière observation, une valeur par minute sur 60 min, série disparue retirée) | `src/windows/PcSentinel.Agent.Application/Collection/RecentMeasurements.cs`, `Scheduling/MeasurementJob.cs` |
| Opération `measurements.get` du canal local (protocole 1, ajout rétrocompatible, tout utilisateur) | `src/windows/PcSentinel.Windows.LocalChannel/`, `src/windows/PcSentinel.Agent.Service/AgentLocalChannelHandler.cs` |
| Écran Performances : processeur, mémoire, réseau, espace libre, carte graphique, température ; courbes 60 min du processeur et de la mémoire ; raison réelle d'une mesure absente | `src/windows/PcSentinel.Agent.Desktop/ViewModels/PerformanceViewModel.cs`, `Views/PerformanceView.xaml` |
| Écran Paramètres en lecture seule et accès au réenrôlement | `ViewModels/SettingsViewModel.cs`, `Views/SettingsView.xaml` |
| Installateur de l'agent 0.4.12 | `deploy/windows-agent/` |

Captures : `artifacts/ui/7-performances.png`, `artifacts/ui/8-parametres.png` (données d'essai).

## Tests

Mémoire des mesures (3), opération du canal pour un utilisateur standard et avant initialisation (2), modèles de vue
(4), rendu des écrans (8 images). Solution complète : **474 tests, 472 réussis, 2 ignorés** (bout en bout agent sans
serveur désigné).

Écart corrigé : les deux tests avec le vrai serveur Node attendaient son démarrage 30 s ; sous la charge de la suite
complète, ce délai était dépassé (réussite isolée). Délai porté à 2 min. Le test de rendu de l'agent ne compte plus les
images du gestionnaire du serveur.

## À vérifier sur le poste réel

Installation de l'agent 0.4.12 par-dessus la 0.4.11 : enrôlement conservé, écran Performances alimenté par le service.
