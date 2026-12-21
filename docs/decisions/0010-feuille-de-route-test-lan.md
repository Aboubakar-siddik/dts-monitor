# R1–R2 · Configuration par interfaces graphiques et test sur réseau local

- **Statut :** acceptée
- **Date :** 2026-12-21
- **Validée par :** porteur du projet

## Contexte

Le porteur du projet souhaite que toute la configuration passe par des interfaces graphiques, sans PowerShell, et pouvoir tester PC Sentinel sur un réseau local (un serveur, un ou plusieurs postes supervisés).

## Décision

| Réf. | Décision |
|---|---|
| R1 | Ordre jusqu’au premier test sur réseau local : 4.10 canal local → 4.11 (partie 1) interface de l’agent : état, diagnostic, assistant d’enrôlement → installateur de l’agent → serveur local minimal (enrôlement, réception, signe de vie, politique, renouvellement, PostgreSQL, autorité locale, écoute sur le réseau local) → gestionnaire du serveur et installateur du serveur → test. |
| R2 | Installateurs MSI construits avec **WiX Toolset 5** (licence MS-RL, sans frais de maintenance de la version 6) ; agent publié de façon autonome (aucun runtime .NET à installer sur les postes). Licence à revérifier avant commercialisation. |

## Conséquences

- La seule action système hors interface reste la confirmation administrateur de Windows lors d’une installation.
- Les scripts PowerShell de `tools/dev` restent des outils de développement.
- Simplification temporaire : le gestionnaire du serveur minimal pilote le serveur depuis la machine serveur uniquement, sans comptes techniciens ; l’authentification complète (MFA, rôles) arrive en phases 5 et 6.
- Prérequis du test : réseau Windows « Privé », adresse IP fixe ou réservée pour le serveur (elle figure dans son certificat), postes sous Windows 11 64 bits.
