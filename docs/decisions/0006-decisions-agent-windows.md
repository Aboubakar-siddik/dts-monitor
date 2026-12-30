# A1–A6 · Décisions techniques de l’agent Windows

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet

## Contexte

Le plan de la phase 4 (`docs/phase-04/DTS-Monitor-4.0-Plan-agent-Windows.md`) demandait six arbitrages avant développement, dont la réserve S2 de la revue 2.12 (identité machine).

## Décision

| Réf. | Décision |
|---|---|
| A1 | Service exécuté sous le compte virtuel `NT SERVICE\DtsMonitorAgent`, et non LocalSystem. Tout droit supplémentaire sera justifié et documenté. |
| A2 | Identité machine avec les API de cryptographie de .NET 10 et de Windows : clé non exportable dans le magasin de clés, protégée par la puce TPM lorsqu’elle existe ; demande de certificat prouvant la possession ; reprise par signature d’un défi. |
| A3 | Confiance initiale dans le serveur par l’empreinte du certificat ou de l’autorité locale, transmise hors bande avec le code d’enrôlement. Aucune exception de certificat. |
| A4 | Cache SQLite protégé par les droits d’accès au fichier et par un chiffrement DPAPI des contenus sous l’identité du service. Clés privées hors de la base. |
| A5 | Mesures obtenues par les API Windows et .NET ; inventaire par WMI/CIM. Pas de compteurs de performance localisés. |
| A6 | Modèles d’échange C# écrits à la main pour les opérations de l’agent, sérialisés par System.Text.Json ; conformité vérifiée par les tests de contrat. |

## Conséquences

Aucune bibliothèque cryptographique ni de chiffrement SQLite tierce. Les données inaccessibles au compte virtuel seront mesurées (tâche 4.3) avant toute élévation de droits. Le client généré par Kiota n’est pas adopté pour l’agent.
