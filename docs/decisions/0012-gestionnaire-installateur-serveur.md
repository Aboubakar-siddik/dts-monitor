# G1–G9 · Gestionnaire graphique et installateur du serveur local

- **Statut :** acceptée
- **Date :** 2026-12-22
- **Validée par :** porteur du projet

## Contexte

Installer, configurer et exploiter le serveur local uniquement par interfaces graphiques (ADR 0010), avant le test sur
réseau local. Conception : `docs/phase-05/PC-Sentinel-5.2-Conception-gestionnaire-et-installateur-serveur.md`.

## Décision

| Réf. | Décision |
|---|---|
| G1 | Base `pc_sentinel_edge`, rôles `pcs_edge_owner` / `pcs_edge_app` créés par l'assistant à partir du compte administrateur PostgreSQL saisi une fois, jamais conservé. |
| G2 | Mots de passe de la base chiffrés par DPAPI « machine » dans `edge-config.json`, déchiffrés par le seul service hôte et transmis à Node par variables d'environnement. |
| G3 | Service `PcSentinelEdge` (.NET 10 autonome, compte virtuel, démarrage automatique différé, redémarrage après incident) supervisant `node.exe` dans un *Job Object* ; arrêt propre par fermeture de l'entrée standard, forcé après 15 s. |
| G4 | Journal quotidien dans `%ProgramData%\PcSentinel\Edge\logs`, conservé 14 jours. |
| G5 | Node 26.15.1 LTS officiel embarqué, vérifié par SHA-256 à la construction, avec le serveur compilé, ses dépendances de production, le contrat et les migrations. |
| G6 | Pare-feu : TCP 8443 entrant depuis le sous-réseau local uniquement, tous profils. |
| G7 | Dossier de données réservé à SYSTEM, aux Administrateurs et au service ; conservé à la désinstallation. |
| G8 | L'installateur ne démarre pas le service ; l'assistant du gestionnaire configure puis démarre. |
| G9 | Gestionnaire WPF exécuté en administrateur : État, Enrôler un poste, Postes, Configuration, Journal. |

## Conséquences

PostgreSQL doit être installé au préalable ; Windows uniquement pour cette étape (Docker Linux en phase 5 complète) ;
sans signature de code, SmartScreen avertit à l'installation (phase 10).
