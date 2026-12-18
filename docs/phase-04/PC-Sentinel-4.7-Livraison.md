# PC Sentinel · 4.7 — Livraison

**Tâche réalisée le 18/12/2026, à valider.**

## 1. Architecture

| Couche | Contenu |
|---|---|
| Application (`Agent.Application/Delivery`) | Port `IEdgeAgentClient` (lots, signe de vie, lecture de politique, résultat de politique) et nature des échecs (`TransportFailure`). `DeliveryJob` : livraison toutes les 15 s, enveloppes de 50 lots au plus, 20 enveloppes au plus par passage. `HeartbeatJob` : signe de vie à l’intervalle de la politique, mise à jour de la politique. |
| Application (`Outbox`, `Scheduling`) | Ports `IDeliveryOutbox` (lecture des lots échus, enregistrement des résultats, profondeur de file) et `IPolicyStore`, implémentés par la file SQLite (4.6). |
| Infrastructure (`Transport`) | `AgentHttpClientFactory` : HTTPS TLS 1.2/1.3, certificat client, pas de proxy ni de redirection, délais de 10 s (connexion) et 30 s (échange), réponses limitées à 1 Mio. `ServerTrustAnchor` : confiance par empreinte SHA-256 (A3). `EdgeAgentHttpClient` : traduction de chaque réponse du contrat. |

## 2. Règles de livraison

| Situation | Comportement |
|---|---|
| Résultat par lot | Accepté ou déjà reçu → retiré ; refusé ou en conflit → isolé ; « réessayer » → renvoi différé |
| Accusé partiel (résultat absent) | Lot conservé, renvoyé plus tard à l’identique ; écart signalé |
| Accusé perdu (connexion coupée, délai dépassé, réponse illisible) | Tous les lots de l’enveloppe conservés ; envoi suspendu avec un délai croissant et aléatoire |
| 429 / 503 | Lots conservés ; délai au moins égal au `Retry-After` (secondes ou date), sinon délai croissant |
| 400 / 409 / 413 / 422 sur l’enveloppe | Enveloppe redécoupée par moitiés pour isoler le ou les lots en cause ; seul un lot refusé seul est isolé |
| 401 / 403 / 404, serveur non reconnu | Aucun lot isolé ; envoi suspendu 15 min au moins (réenrôlement ou intervention, tâche 4.8) |
| Arrêt du service | Les résultats déjà obtenus sont enregistrés avant l’arrêt |

Aucun lot n’est retiré sans confirmation explicite du serveur.

**Signe de vie** : envoyé seulement après enrôlement (la politique reçue à l’enrôlement a une révision ≥ 1). Il annonce la révision en vigueur et la profondeur de file. Si le serveur attend une révision plus récente, la politique est lue, évaluée, enregistrée si elle est appliquée, et le résultat (appliquée, ou refusée avec son code) est transmis. Une révision refusée n’est pas relue à chaque signe de vie.

**Confiance dans le serveur (A3)** : l’empreinte transmise avec le code d’enrôlement peut être celle de l’autorité locale ou celle du certificat du serveur. Le nom d’hôte ou l’adresse IP doit figurer dans le certificat ; la chaîne doit être valide jusqu’à l’élément de confiance ; aucune exception n’est possible. Si l’empreinte est celle de l’autorité, **le serveur local doit présenter sa chaîne complète** (exigence pour la phase 5).

## 3. Tests

Application (doublures) : enveloppes 50/50/20 et retrait après confirmation ; accusé partiel ; accusé perdu, suspension puis renvoi des mêmes lots ; 429 avec `Retry-After` ; 503 avec délai croissant ; refus et conflit isolés ; enveloppe refusée en bloc redécoupée ; identité refusée (15 min, aucun lot isolé) ; file vide sans appel ; signe de vie non envoyé avant enrôlement, contenu du signe de vie, politique plus récente appliquée, enregistrée et confirmée, politique invalide refusée et non relue, signe de vie non reçu.

Infrastructure, **réseau réel** (serveur Kestrel local en HTTPS, certificats générés, certificat client exigé) : résultat par lot en mTLS ; résultat absent ; 429, 503 (avec et sans délai), 401, 403, 404, 413, 422 ; `Retry-After` daté ; connexion coupée avant l’accusé ; réponse non conforme ; délai dépassé ; autorité inconnue refusée sans rien envoyer ; empreinte du certificat serveur ; chaîne absente refusée ; absence de certificat client refusée par le serveur ; signe de vie, lecture et résultat de politique ; adresse non HTTPS refusée. **De bout en bout** : file SQLite + livraison + HTTPS réel, accusé perdu puis renvoi identique reconnu comme doublon, file vide et repère continu à jour.

Solution complète : **332 tests réussis**, compilation sans avertissement ; tests réseau stables sur 6 passages. Sur 12 passes complètes (projets de test exécutés en parallèle), une passe a présenté un échec isolé non reproduit sur les 11 suivantes ; le test en cause n’a pas pu être identifié (la sortie n’était pas conservée). Un test sensible au temps sous forte charge est probable : point de vigilance, les passes suivantes conservent désormais le détail.

## 4. Incident corrigé pendant les tests

Sous Windows, un serveur .NET qui présente sa chaîne recopie l’autorité dans le magasin « Autorités intermédiaires » de l’utilisateur. Les premières exécutions y ont laissé 85 autorités de test portant le même nom, ce qui a perturbé la construction des chaînes. Ces 85 certificats de test ont été supprimés (aucun autre certificat touché) ; les tests utilisent désormais un nom unique et retirent leurs certificats en fin d’exécution. Aucune clé privée de test ne reste sur le disque.

## 5. Limites

- Révocation du certificat serveur non vérifiée (autorité locale sans liste de révocation) ; la rotation de l’empreinte sera traitée avec l’enrôlement (4.8).
- Le certificat client et sa clé non exportable seront fournis par l’enrôlement (4.8) ; les tests utilisent des certificats générés.
- Aucun serveur local réel n’existe encore : la conformité est vérifiée contre le contrat et un serveur de test, pas contre l’Edge de la phase 5.
- Le planificateur, la file et la livraison ne sont pas encore démarrés par le service Windows (4.9).
