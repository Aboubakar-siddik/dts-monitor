# DTS Monitor · 4.9 — Service Windows

**Tâche réalisée (21/12/2026), vérifiée sur le poste le 22/12/2026.** Code, tests et scripts terminés ; la vérification sous le compte virtuel du service nécessite l’exécution du script d’installation par un administrateur (section 4).

## 1. Architecture

| Élément | Rôle |
|---|---|
| `AgentSupervisor` (Application/Hosting) | Planifie les travaux de l’installation courante et **reconstruit la session** à l’enrôlement, au réenrôlement et à la révocation (un renouvellement de certificat ne la redémarre pas). Lève la limite de la tâche 4.8. |
| `AgentSessionFactory` (Service) | Sans installation active : travail d’identité seul (reprise d’une demande). Installation active : identité, mesures (CPU, mémoire, réseau), volumes, inventaire, livraison, signe de vie, chacun lié à l’installation (file, état d’inventaire, politique enregistrée) et protégé par `ActiveInstallationGate`. |
| `AgentWorker` | Base locale (dossier protégé, migrations), **autodiagnostic** sous le compte réel (compte, base, DPAPI, clé TPM, mesures, inventaire), chargement de l’identité, supervision. Base illisible : collecte arrêtée et signalée, données intactes. |
| `JobStatusReporter` | Journal d’événements Windows sans saturation : chaque échec ou anomalie nouvelle une fois, retour à la normale, résumé horaire. |
| `Program` | Service Windows `DtsMonitorAgent`, source d’événements « DtsMonitor Agent » (journal Application), arrêt ordonné en 25 s au plus. Lancé depuis une console, il fonctionne au premier plan. |
| `JobScheduler` | Désormais libérable : se désabonne de la politique à la fin d’une session. |

## 2. Scripts de développement

| Script | Droits | Rôle |
|---|---|---|
| `tools/dev/Install-AgentService.ps1` | Administrateur | Publication, copie dans `%ProgramFiles%\DtsMonitor\Agent`, service sous `NT SERVICE\DtsMonitorAgent` (démarrage automatique différé, redémarrage après incident), dossier `%ProgramData%\DtsMonitor\Agent` réservé à SYSTEM, aux Administrateurs et au service, source d’événements, démarrage. |
| `tools/dev/Uninstall-AgentService.ps1` | Administrateur | Arrêt et suppression du service et des fichiers ; données conservées sauf `-RemoveData`. |
| `tools/dev/Get-AgentServiceStatus.ps1` | Utilisateur | État, compte, mémoire du processus et derniers événements. |

## 3. Tests

Application : session reconstruite à l’enrôlement et à la révocation, pas au renouvellement ; ressources de session libérées. Service (sur ce poste) : session avant enrôlement (identité seule) ; session d’une installation active (six travaux, politique enregistrée rechargée, cadences dérivées) ; autodiagnostic complet réussi ; version conforme au contrat. Exécution en console sous le compte du développeur : autodiagnostic réussi (clé dans la puce TPM, DPAPI, 6 mesures, 69 éléments d’inventaire), arrêt ordonné par Ctrl+C en 2 s.

Solution complète : **395 tests réussis**, compilation sans avertissement. Publication : 60 fichiers, 6 Mio, dépendant du runtime .NET 10.

## 4. Vérification sous le compte du service

Vérifié le 22/12/2026 par l’installateur MSI (`docs/phase-04/DTS-Monitor-Installateur-agent.md`) : service sous `NT SERVICE\DtsMonitorAgent`, démarrage automatique différé, autodiagnostic entièrement réussi sous ce compte (DPAPI, puce TPM, mesures, inventaire). Reste à observer : démarrage après un redémarrage du poste sans session ouverte.

## 5. Limites

- L’enrôlement n’est pas encore déclenchable : il passera par le canal local (4.10) et l’interface (4.11). Avant enrôlement, le service ne collecte ni n’envoie rien.
- Publication dépendante du runtime .NET 10 installé sur le poste ; un paquet d’installation autonome viendra avec le déploiement (phase 10).
