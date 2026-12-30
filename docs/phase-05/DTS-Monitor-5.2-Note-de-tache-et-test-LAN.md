# DTS Monitor · 5.2 — Note de tâche : gestionnaire, installateur du serveur et test sur réseau local

**Dates :** 22–23/12/2026 · **Conception :** `DTS-Monitor-5.2-Conception-gestionnaire-et-installateur-serveur.md` · **ADR :** 0012

## Réalisé

| Étape | Contenu | Commit |
|---|---|---|
| 1 | Serveur : arrêt propre sur fermeture de l'entrée standard, ressources du paquet, `main-provision` (base et rôles) ; paquet Node 26.15.1 vérifié (`tools/edge/prepare-edge-payload.mjs`) | `ec0b75e` |
| 2 | Service hôte `DtsMonitorEdge` (Job Object, arrêt propre puis forcé, redémarrage temporisé, journal 14 jours, secrets DPAPI machine) | `ec0b75e` |
| 3 | Gestionnaire « DTS Monitor — Serveur » : Configuration, État, Enrôler un poste, Postes, Journal | `809b650` |
| 4 | Installateur MSI du serveur (88,4 Mo, ICE réussi, pare-feu TCP 8443 sous-réseau local) | `db56a9d` |
| — | Correction du test de rendu WPF de l'agent (isolé de `App.OnStartup`) | `4d3513b` |

## Tests automatisés

- Service hôte : 13 tests, dont le vrai serveur démarré puis arrêté proprement.
- Gestionnaire : 19 tests, dont un bout en bout réel (base créée sur PostgreSQL Docker, vrai serveur, API d'administration).
- Préparation de la base : 2 tests Vitest sur PostgreSQL Docker.

## Test sur réseau local (22–23/12/2026)

Trois machines Windows sur le sous-réseau 192.168.1.0/24, tout installé et configuré par interfaces graphiques :

| Machine | Rôle |
|---|---|
| DESKTOP-8BTDKIB | Serveur (MSI 0.5.0, PostgreSQL 18 local) et agent |
| DESKTOP-30SD1VJ | Agent (PCS-PC-0001) |
| DESKTOP-1QH6UK8 | Agent (PCS-PC-0002) |

| Essai | Résultat | Source |
|---|---|---|
| Installation du serveur, assistant, service démarré | Conforme | Constaté (service `DtsMonitorEdge` en marche, démarrage automatique) |
| Enrôlement des postes par le réseau local, inventaire et mesures affichés | Conforme | Capture de l'écran « Postes » (2 postes en ligne, mesures processeur, mémoire, réseau) |
| Enrôlement du troisième poste, coupure réseau et reprise, redémarrage sans session, révocation | Conforme | Déclaré par le porteur du projet (« tout est ok ») |

## Points ouverts

- PCS-PC-0002 fonctionnait avec l'agent 0.4.9 (ancien installateur) : la conservation de l'enrôlement lors d'une mise à jour de l'agent n'a pas été vérifiée par un test dédié.
- Le gestionnaire affiche aussi les adresses des cartes virtuelles (VMware, WSL) : à filtrer ou à expliquer dans une version ultérieure.
- Signature de code (SmartScreen) : phase 10. Déploiement Docker Linux du serveur : phase 5 complète.
