# PC Sentinel · 4.10 — Canal local

**Tâche réalisée le 21/12/2026, à valider.** Feuille de route : `docs/decisions/0010-feuille-de-route-test-lan.md`.

## 1. Conception

| Élément | Rôle |
|---|---|
| Canal nommé `PcSentinel.Agent.v1` | Limité à la machine : l’identité NETWORK est explicitement refusée. Les utilisateurs authentifiés peuvent se connecter, sans droit de créer une instance concurrente ni de modifier les droits. |
| Identité de l’appelant | Lue par le service lui-même (emprunt d’identité au niveau « identification »), jamais déclarée par l’interface. Administrateur = session élevée membre des Administrateurs. |
| Vérification du service par l’interface | Le client compare le processus propriétaire du canal au processus du service Windows `PcSentinelAgent` déclaré par le gestionnaire de services : un autre programme ne peut pas se faire passer pour le service. |
| Protocole | Version 1, trames bornées à 256 Kio (longueur + JSON), réponses typées, codes d’erreur (`forbidden`, `invalid_request`, `unsupported_version`, `unknown_type`, `unavailable`, `internal`). Le détail d’une erreur interne est journalisé par le service, jamais renvoyé. |
| Opérations | `status.get` (tout utilisateur) : version, identité de l’appelant, installation, demande en attente, politique, file d’envoi, travaux, autodiagnostic. `server.check`, `enrollment.start`, `enrollment.resume` : administrateur uniquement, saisies validées avant tout contact avec le serveur. |
| Service | `LocalChannelHost` ouvre le canal dès le démarrage, y compris si le stockage est indisponible (pour l’afficher) ; `AgentLocalChannelHandler` contrôle les droits à chaque requête. |

## 2. Défaut trouvé et corrigé

Essai réel (service en console + client) : la lecture de l’état échouait (« unable to open database file »). Sous .NET, l’emprunt d’identité utilisé pour identifier l’appelant restait actif dans le contexte d’exécution des traitements suivants : le service agissait alors avec un jeton d’identification, sans droit d’accès aux fichiers. Correction : identification confinée à une tâche distincte et contrôle, avant chaque traitement, que le service agit sous sa propre identité ; test de non-régression ajouté.

## 3. Tests

Canal (réel, sur ce poste) : identification de l’appelant par le service ; traitement exécuté sous l’identité du service (non-régression) ; version inconnue refusée ; erreur interne signalée sans détail et canal toujours utilisable ; quatre interfaces simultanées ; messages trop volumineux refusés à l’émission et à la réception ; canal n’appartenant pas au service attendu refusé ; service absent signalé ; droits du canal. Service : lecture de l’état par un utilisateur standard ; vérification, enrôlement et reprise refusés à un utilisateur standard même si l’interface est contournée ; saisies invalides refusées sans contact réseau ; vérification du serveur par un administrateur ; reprise sans demande ; stockage indisponible présenté ; requête inconnue refusée.

Essai réel : utilisateur standard → état lu (autodiagnostic entièrement réussi), enrôlement refusé (`forbidden`).

Solution complète : **414 tests réussis** (2 passes), compilation sans avertissement.

## 4. Limites

- Le contrôle « administrateur » repose sur la session élevée ; l’interface (4.11) proposera de se relancer en administrateur pour l’enrôlement.
- La vérification du service par le client nécessite que le service soit installé ; en console (développement), elle est désactivée explicitement.
