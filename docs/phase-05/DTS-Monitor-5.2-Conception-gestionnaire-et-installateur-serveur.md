# DTS Monitor · 5.2 — Conception du gestionnaire graphique et de l'installateur du serveur

**Validée le 22/12/2026 (ADR 0012).** Objectif (ADR 0010) : installer, configurer et exploiter le serveur local
uniquement par interfaces graphiques, puis faire le test sur réseau local. S'appuie sur le serveur minimal (note 5.1).

## 1. Composants

| Composant | Rôle |
|---|---|
| **Service hôte** `DtsMonitorEdge` (.NET 10, autonome) | Démarre `node.exe` avec le serveur, le redémarre en cas d'arrêt anormal, écrit son journal, transmet les mots de passe de la base sans les écrire en clair |
| **Gestionnaire** « DTS Monitor — Serveur » (WPF .NET 10, autonome, exécuté en administrateur) | Assistant de première configuration, état, démarrage/arrêt, codes d'enrôlement, postes et leur fiche, révocation, journal |
| **Installateur** MSI (WiX 5) | Installe service, gestionnaire, Node et le serveur ; règle du pare-feu ; droits du dossier de données |

Le gestionnaire parle au service par le **Gestionnaire de services Windows** (état, démarrage, arrêt) et au serveur
par l'**API d'administration locale** 127.0.0.1:8444 (jeton lu dans le dossier de données, réservé aux Administrateurs).

## 2. Décisions à valider

| Réf. | Proposition | Justification |
|---|---|---|
| G1 | Base dédiée `dts_monitor_edge` et rôles `pcs_edge_owner` / `pcs_edge_app` (mots de passe aléatoires de 32 caractères), **créés par l'assistant** à partir du compte administrateur PostgreSQL (`postgres`) saisi une seule fois, jamais conservé | Séparée de la base de développement ; aucun script à lancer ; PostgreSQL déjà installé sur votre poste (son installation automatique reste hors périmètre) |
| G2 | Mots de passe de la base chiffrés par DPAPI « machine » dans `edge-config.json` ; seul le service hôte les déchiffre et les passe à Node par variables d'environnement | Aucun secret en clair sur disque |
| G3 | Service sous compte virtuel `NT SERVICE\DtsMonitorEdge`, démarrage automatique différé, redémarrage après incident ; Node placé dans un *Job Object* (il s'arrête avec le service) ; arrêt propre en fermant son entrée standard, arrêt forcé après 15 s | Même modèle que l'agent ; pas de processus orphelin |
| G4 | Journal `%ProgramData%\DtsMonitor\Edge\logs\edge-AAAA-MM-JJ.log`, conservé 14 jours, consultable dans le gestionnaire | Diagnostic sans console |
| G5 | **Node 26.15.1 LTS** officiel (licence MIT) embarqué, téléchargé à la construction et vérifié par son empreinte SHA-256 publiée ; serveur compilé + dépendances de production + contrat + migrations | Aucun prérequis Node sur le serveur |
| G6 | Pare-feu : entrée TCP 8443 autorisée **depuis le sous-réseau local uniquement**, sur tous les profils réseau (les réseaux domestiques sont souvent classés « Public ») | Agents du LAN acceptés, Internet non exposé |
| G7 | Dossier de données `%ProgramData%\DtsMonitor\Edge` réservé à SYSTEM, aux Administrateurs et au service (héritage coupé) ; **conservé à la désinstallation** (autorité locale, configuration) | Une réinstallation garde la même empreinte : les agents restent valides |
| G8 | L'installateur **ne démarre pas** le service : l'assistant du gestionnaire (ouvert en fin d'installation) configure la base puis le démarre | Pas de service en échec avant configuration |
| G9 | Gestionnaire : manifeste « administrateur » (invite UAC à chaque ouverture) ; écrans **État**, **Enrôler un poste** (code en grand, adresse et empreinte à copier, compte à rebours), **Postes** (liste, fiche matériel/logiciels/mesures, révocation avec motif), **Configuration**, **Journal** ; même charte que l'interface de l'agent | Validé dans l'ADR 0010 |

## 3. Découpage

1. Serveur : arrêt propre sur fermeture de l'entrée standard ; préparation du paquet (Node vérifié, dépendances de production).
2. Service hôte + tests (supervision, redémarrage, journal, secrets).
3. Gestionnaire + tests (modèles de vue, rendu des écrans en images, intégration avec le vrai serveur).
4. Installateur MSI + validation ICE.
5. Installation réelle sur votre PC (double-clic), assistant, enrôlement de l'agent déjà installé ; puis test sur le réseau local avec un second PC.

## 4. Limites assumées

Windows uniquement (le déploiement Docker Linux suit en phase 5 complète) ; PostgreSQL doit être installé au préalable ;
pas de signature de code (phase 10) : Windows SmartScreen affichera un avertissement ; une seule organisation.
