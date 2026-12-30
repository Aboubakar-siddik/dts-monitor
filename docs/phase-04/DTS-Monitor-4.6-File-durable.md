# DTS Monitor · 4.6 — File SQLite durable

**Tâche réalisée le 18/12/2026, à valider.** Corrections du modèle D1 et D2 validées : `docs/decisions/0008-file-durable-agent.md`.

## 1. Architecture

| Élément (`Agent.Infrastructure/Storage`) | Rôle |
|---|---|
| `AgentDataDirectory` | Dossier `%ProgramData%\DtsMonitor\Agent` réservé à SYSTEM, aux Administrateurs et au compte de l’agent ; héritage coupé ; un dossier existant trop ouvert est corrigé, sinon erreur `InsecureLocation`. |
| `AgentDatabase`, `AgentSchema` | Base `agent.db` : contrôle d’intégrité à l’ouverture, journal WAL, `synchronous=FULL`, clés étrangères, migrations numérotées (`user_version`), base plus récente refusée, fichier illisible signalé et laissé intact. |
| Schéma version 1 | 7 tables `STRICT` : `installation`, `demande`, `politique`, `lot`, `livraison`, `etat_serie`, `inventaire_envoye` ; domaines fermés vérifiés par la base ; une seule installation active et une seule politique active. |
| `DpapiContentProtector` | Chiffrement DPAPI lié au compte de l’agent, entropie propre à DTS Monitor, appel direct de l’API Windows (aucun paquet). |
| `SqliteBatchOutbox` | Implémente `IBatchOutbox` : écriture atomique avant tout envoi, séquences consécutives sans réutilisation (D1), contenu au format du contrat chiffré + empreinte SHA-256, quota (5 000 lots, 64 Mio, alerte à 80 %, refus explicite `OutboxFullException`), lecture des lots échus par séquence, isolement des lots altérés, enregistrement des résultats (retrait après confirmation uniquement, isolement des refus), état de transmission (`livraison`). |
| `SqliteInventoryStateStore` | Implémente `IInventoryStateStore` dans `inventaire_envoye` (D2). |
| `SqlitePolicyStore` | Enregistre la politique appliquée (seule active) et la recharge au démarrage ; politique altérée signalée. |

## 2. Cycle de vie d’un lot

| Étape | Effet en base |
|---|---|
| Mise en file | `lot` en `pending`, échéance immédiate, `livraison.seq_attribuee` avancée dans la même transaction |
| Sans résultat ou « réessayer » | Même identifiant, même séquence, même contenu ; `essais` et `reprise_le` mis à jour |
| Accepté ou déjà reçu | Lot supprimé ; `confirme_le` mis à jour |
| Refusé ou en conflit | Lot `quarantined`, conservé pour diagnostic, jamais renvoyé |
| Contenu altéré ou indéchiffrable | Lot `unreadable`, jamais envoyé |
| Repère continu | `seq_continue` = plus petite séquence encore présente − 1 : il ne franchit jamais une lacune ; état `clear`, `pending` ou `blocked` |

## 3. Dépendance ajoutée

`Microsoft.Data.Sqlite` 10.0.16 (Microsoft, MIT) dans la couche Infrastructure uniquement, avec SQLitePCLRaw 2.1.14 (Apache-2.0) et le moteur SQLite 3.54.0 (domaine public). Les règles d’architecture interdisent toujours SQLite dans le domaine et l’application.

## 4. Tests

Base : 7 tables, WAL, clés étrangères, écriture synchrone complète, initialisation rejouable ; droits du dossier ; correction d’un dossier trop ouvert ; fichier illisible signalé et intact ; base plus récente refusée ; contraintes de la base ; version du moteur. DPAPI : aller-retour et refus d’un contenu altéré. File : séquences consécutives et contenu non lisible en clair ; **arrêt brutal simulé** (copie de la base et du journal WAL pendant que la base est ouverte) puis reprise avec les mêmes identifiants ; renvoi à l’identique après absence de résultat ; retrait après confirmation sans réutilisation de séquence ; refus isolé bloquant le repère ; quota en nombre et en taille sans suppression ; contenu altéré isolé ; écriture refusée sans installation active ; résultat pour un lot inconnu refusé. États : dernier inventaire, absence de renvoi après redémarrage, politique active unique rechargée, politique altérée signalée.

Solution complète : **297 tests réussis**, compilation sans avertissement ; tests de stockage stables sur 5 passages.

## 5. Limites

- DPAPI et droits testés sous le compte du développeur ; le fonctionnement sous le compte virtuel `NT SERVICE\DtsMonitorAgent` sera vérifié en tâche 4.9.
- Le code du serveur associé à un refus n’est pas conservé (pas de colonne prévue) ; le lot isolé reste consultable.
- La mise en file d’un inventaire et l’enregistrement de son empreinte sont deux transactions : un arrêt entre les deux provoque au plus un renvoi identique.
- Les tables `installation`, `demande` et `etat_serie` sont créées mais seront alimentées en tâches 4.8 (enrôlement) et 4.10 (interface locale) ; leurs domaines `statut` restent à confirmer en 4.8.
- Rien n’est encore branché dans le service Windows (tâche 4.9).
