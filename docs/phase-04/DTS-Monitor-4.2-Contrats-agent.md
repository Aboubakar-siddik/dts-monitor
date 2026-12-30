# DTS Monitor · 4.2 — Modèles d’échange de l’agent

**Tâche réalisée le 18/12/2026, à valider.** Décision appliquée : A6 (modèles écrits à la main, conformité vérifiée par les tests de contrat).

## 1. Contenu

| Élément | Emplacement | Rôle |
|---|---|---|
| Modèles d’échange | `src/windows/DtsMonitor.Contracts/Agent` | Requêtes et réponses des 6 opérations de l’agent, plus l’erreur normalisée |
| Sérialisation générée | `AgentJsonContext` | System.Text.Json généré à la compilation : camelCase, énumérations textuelles aux noms exacts du contrat (`cpu.usage`, `bytesPerSecond`…), propriétés nulles omises, champs non nullables vérifiés à la lecture |
| Dates | `UtcDateTimeOffsetJsonConverter` | Écriture systématique en UTC avec le suffixe `Z` ; lecture refusée pour une date sans fuseau |
| Séquences et capacités | Attributs de sérialisation | Transmises sous forme de chaîne décimale, comme l’exige le contrat |
| Contenu polymorphe | `LocalBatchPayloadDto` | Distinction `measurements` / `inventory` par la propriété `kind` |
| Conversion | `src/windows/DtsMonitor.Agent.Infrastructure/Transport` | Domaine vers contrat, et interprétation des résultats du serveur |

**Interprétation défensive des réponses :** un résultat absent, en double, sans code obligatoire ou mal formé est traité comme une absence de résultat. Le lot reste alors en file et sera renvoyé ; il n’est jamais retiré ni isolé sur la foi d’une réponse non conforme. Chaque écart est signalé pour être journalisé. Un délai de nouvel envoi hors bornes est ignoré.

## 2. Vérification croisée C# ↔ contrat

1. Les tests C# sérialisent 11 exemples fictifs couvrant tous les schémas de l’agent et les comparent aux fichiers versionnés de `contracts/examples/agent`.
2. Les tests TypeScript valident ces mêmes fichiers avec Ajv, par rapport au contrat OpenAPI 0.2.0.
3. Les exemples officiels du contrat (envoi de lots et résultats) sont relus puis réécrits par le C# sans aucune perte.

Ainsi, toute divergence entre l’agent et le contrat fait échouer l’une des deux chaînes de tests. **Contre-épreuve réalisée :** l’ajout d’une valeur fictive à une température indisponible a bien été rejeté par Ajv, puis le fichier a été restauré à l’identique.

Régénération volontaire des exemples après une évolution du contrat : `DTS_MONITOR_UPDATE_EXAMPLES=1`, puis relecture des différences dans Git.

## 3. Résultats

| Contrôle | Résultat |
|---|---|
| Compilation .NET, avertissements bloquants | 0 avertissement |
| Tests .NET | 142 réussis sur 142 |
| Tests de contrat TypeScript | 23 réussis sur 23 (dont 12 pour les exemples de l’agent) |
| Formatage, analyse statique, types | Réussis |

## 4. Limites

Une valeur d’énumération inconnue envoyée par le serveur provoque une erreur de lecture de toute la réponse ; la tâche 4.7 la traitera comme une réponse non conforme (lots conservés). La conversion de l’inventaire et de la politique de collecte vers le domaine sera ajoutée avec les tâches 4.4 et 4.5.
