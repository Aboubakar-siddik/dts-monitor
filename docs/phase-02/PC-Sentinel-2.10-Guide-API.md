# PC Sentinel · 2.10 — Guide des contrats API

**Version 0.1.0 · Phase 2.10 validée pour poursuivre en phase 2.11.**

La spécification OpenAPI 3.1 jointe est un document de conception. Ses serveurs portent des adresses fictives en `.invalid`. Elle ne fournit ni backend, ni identifiants de connexion, ni service en ligne. Elle décrit le périmètre de supervision et de synchronisation, sans commande système sur les PC.

## 1. Qui communique avec qui ?

| Interface | Frontière et identité | Comportement attendu |
|---|---|---|
| Agent Windows | API Edge, connexion sortante ; TLS vérifié à l’inscription, puis certificat individuel mTLS | Les lots, le contact actuel et les résultats d’application de politiques sont distincts. La fermeture de WPF ne coupe pas le service. |
| Console Windows et Web du LAN | Même API Edge, session nominative locale et MFA selon droits | Même périmètre, même révision et mêmes décisions dans les deux interfaces. Les clients n’accèdent jamais directement à la base. |
| Administration centrale | API Cloud et session centrale indépendante | Un utilisateur choisit une organisation autorisée. Les droits centraux n’ouvrent aucun accès local implicite. |
| Service Edge | API Cloud, connexion initiée par le site, identité mTLS par rattachement | Le Cloud ne contacte ni la base locale ni les PC. L’Edge relève les demandes autorisées et confirme leur résultat. |

Les adresses réelles seront configurables par installation. L’agent et l’Edge utilisent le réseau local même lorsqu’Internet est coupé. La liaison de l’interface WPF au service Windows et le diagnostic local des services ne sont pas des API HTTP. La délivrance et la révocation des sessions humaines, les facteurs MFA, les preuves de reprise et la rotation des certificats seront spécifiés en 2.11 ; les modèles de session de ce contrat ne constituent pas un protocole d’identité complet.

## 2. Conventions obligatoires

- Préfixes distincts `/edge/v1` et `/cloud/v1`. Les conventions JSON emploient `camelCase`, des UUID et des dates UTC terminées par `Z`. Les intervalles temporels incluent le début et excluent la fin. Refuser une fin antérieure ou égale au début.
- Les compteurs de séquence sont des chaînes décimales positives, comparées numériquement, pour éviter une perte de précision en JavaScript. La borne continue peut valoir zéro. Appliquer la borne maximale du type PostgreSQL côté serveur, au-delà du contrôle syntaxique.
- Un champ facultatif absent n’est pas un zéro. Les propriétés imprévues sont refusées par les objets fermés. Les contrats de lots sont versionnés. Avant ajout d’un champ, vérifier la compatibilité du lecteur précédent ; si nécessaire, publier une nouvelle version en parallèle.
- Les permissions `x-permission` sont contrôlées sur le serveur, y compris pour la lecture, les flux, les exports et les tâches. `X-Organization-Id` sélectionne un contexte mais ne constitue jamais une preuve de droit. Pour les machines, le rattachement vérifié impose l’organisation. Les répertoires propres à l’utilisateur et les opérations de plateforme ont une portée distincte.
- Les codes d’invitation sont temporaires, à usage unique, sans cache ni journalisation en clair. Les quatre opérations d’enrôlement ou de reprise n’exigent pas une session établie ; elles exigent TLS et une preuve vérifiable dans le corps. Les réponses ne transportent aucune clé privée.
- Pagination par curseur opaque lié au contexte, aux filtres et à un ordre stable. Proposition : 50 éléments par défaut, 200 au maximum. Absence de `nextCursor` : fin de liste. Les résultats de la carte signalent une éventuelle limitation par `partial`.
- La console Web et WPF relisent les données autorisées après un avis de changement SSE. Un avis n’est pas la preuve d’une écriture. Si le flux tombe, repasser à des lectures périodiques. Un arrêt de l’API doit être visible et doit suspendre les modifications.

## 3. Envois et reprise sans doublons

### Du PC à l’Edge

Le client écrit le lot dans SQLite avant l’envoi. Propositions initiales : 50 lots par enveloppe, 500 observations par lot de mesures. Un instantané est borné à 2 000 éléments dans cette version ; ne pas marquer une collecte tronquée comme complète. La segmentation des inventaires plus volumineux doit être définie avant généralisation.

Toute enveloppe mal formée doit être refusée avant traitement. Après validation structurelle, évaluer séparément chaque lot. La réponse HTTP 200 signifie que l’enveloppe a été traitée, et non que tous ses éléments ont été enregistrés. Chaque identifiant doit recevoir exactement un résultat. Tout identifiant manquant reste en attente.

| Résultat | Règle |
|---|---|
| `accepted` | Le serveur a validé durablement le lot et sa réception. Retirer le lot correspondant du cache. |
| `duplicate` | Contenu et identité identiques à une réception durable. Retirer le lot sans répéter l’effet métier. |
| `retry` | Réessayer le même identifiant et le même contenu après le délai prévu, sans bloquer les autres lots. |
| `rejected` | Isoler le lot et signaler la cause. Un rejet n’est pas un succès. |
| `conflict` | Même identité, contenu différent : ne pas remplacer les données. Isoler et demander un rapprochement. |

La perte de réponse n’autorise jamais la création d’une nouvelle identité pour les mêmes données. Cible de cache : 24 h de panne du lien PC–Edge au profil retenu. Si la file sature, signaler les lacunes. Ne pas rejouer les anciens signes de vie.

### De l’Edge au Cloud

Une enveloppe porte sur un seul flux et une seule génération, avec au plus 250 événements. La liste d’export autorise uniquement état pseudonymisé, agrégats de cinq minutes et incidents expurgés, dans la limite de l’accord du site. Vérifier le partage lors de la remise en ligne, même si le lot avait été préparé avant la coupure. Une exclusion décidée après coup exige un rapprochement traçable des séquences.

`through` représente la dernière séquence confirmée sans trou depuis l’origine du flux. `confirmedBeyond` contient les intervalles déjà acceptés au-delà, `gaps` les lacunes. Les bornes des intervalles sont inclusives, ordonnées et disjointes ; le serveur doit le vérifier. Ne pas franchir un trou ni mélanger les générations. Le site reprend les événements manquants en parallèle du trafic courant.

Objectif : 30 jours sans Internet, avec capacité proposée de 37 jours de production. Aucune échéance de suppression automatique des éléments encore exigibles. Le Cloud distingue dernier contact, dernier événement reçu et dernière période complète projetée. Une agence injoignable ne signifie pas que tous ses PC sont éteints.

## 4. Concurrence, autorisations et réponses

Une édition protégée commence par la lecture du `ETag` fort, repris dans `If-Match`. Si deux techniciens lisent la même version, la première écriture reçoit une nouvelle révision. La seconde reçoit 412 ; recharger la fiche et faire confirmer la modification, jamais de fusion silencieuse. Une précondition manquante reçoit 428. Les vérifications d’autorisation restent obligatoires même pour un rejeu.

Pour les créations métier annotées, `Idempotency-Key` reste stable de tentative en tentative. La clé est limitée à l’identité, au périmètre et à l’opération. Même clé et requête différente : 409. Ne pas conserver de code secret en clair pour rejouer une invitation. Si le code ne peut plus être révélé, indiquer son statut et exiger une nouvelle invitation plutôt que le reproduire.

HTTP 201 : création ; 202 : demande enregistrée, pas encore exécutée. La seule demande Cloud portant sur un incident est l’acquittement d’une révision connue, avec date d’expiration. L’Edge accepte ou refuse ; aucun résultat ne doit être présumé. Une demande d’acquittement ne déclenche aucune opération sur un PC. Pour les rapports différés, consulter le statut puis télécharger uniquement si le rapport est prêt et les droits encore valides.

Les erreurs globales sont en `application/problem+json`, avec `traceId` de corrélation. Aucun détail sensible. Les réponses 429 et 503 peuvent indiquer `Retry-After` en secondes. Ne pas réessayer aveuglément les refus d’accès, les conflits, les rejets définitifs ni les erreurs de validation.

## 5. Exemples fictifs soumis aux schémas


### Envoi local : CPU réellement à zéro, température indisponible

```json
{
  "batches": [
    {
      "id": "8f7d67c2-c6b4-453d-a12a-f643e43c4601",
      "sequence": "41",
      "schemaVersion": 1,
      "payload": {
        "kind": "measurements",
        "observations": [
          {
            "metric": "cpu.usage",
            "component": "system",
            "measuredAt": "2026-12-17T08:00:00Z",
            "unit": "percent",
            "quality": "valid",
            "value": 0
          }
        ]
      }
    },
    {
      "id": "83c92654-a60f-4206-8bbf-7a71d2846238",
      "sequence": "42",
      "schemaVersion": 1,
      "payload": {
        "kind": "measurements",
        "observations": [
          {
            "metric": "temperature",
            "component": "cpu0",
            "measuredAt": "2026-12-17T08:00:00Z",
            "unit": "celsius",
            "quality": "unsupported"
          }
        ]
      }
    }
  ]
}
```

### Réponse : le premier lot est déjà reçu ; seul le second reste à renvoyer

```json
{
  "receivedAt": "2026-12-17T08:00:02Z",
  "results": [
    {
      "id": "8f7d67c2-c6b4-453d-a12a-f643e43c4601",
      "status": "duplicate"
    },
    {
      "id": "83c92654-a60f-4206-8bbf-7a71d2846238",
      "status": "retry",
      "code": "STORAGE_BUSY",
      "retryAfterSeconds": 60
    }
  ]
}
```

### Flux Cloud indépendant : 42 est confirmé, 41 manque, la borne reste à 40

```json
{
  "generation": 1,
  "through": "40",
  "confirmedBeyond": [
    {
      "first": "42",
      "last": "42"
    }
  ],
  "gaps": [
    {
      "first": "41",
      "last": "41"
    }
  ]
}
```

### Conflit entre les interfaces Windows et Web

```json
{
  "type": "urn:pc-sentinel:problem:stale-revision",
  "title": "Révision obsolète",
  "status": 412,
  "code": "STALE_REVISION",
  "traceId": "59ddd72d-7af5-4b7d-8aa8-619600f1a6c8"
}
```

## 6. Catalogue des opérations

Chaque type renvoie au schéma OpenAPI homonyme. Les identifiants UC renvoient à la phase 2.5. Les tables déclarées dans `x-storage` signalent les dépendances principales, pas un droit d’accès direct.

### Agent · 6 opérations

| Méthode et chemin | Entrée → réponse | Droit ou preuve | Fonction |
|---|---|---|---|
| `POST /edge/v1/enrollments` | EnrollmentRequest → 201 Enrollment | `invitation` | Enrôler une installation auprès du site |
| `POST /edge/v1/enrollments/resume` | ResumeRequest → 200 Enrollment | `proof` | Reprendre la demande avec preuve de possession |
| `POST /edge/v1/agent/contact` | Heartbeat → 200 Contact | `agent.contact` | Dater le dernier contact actuel authentifié |
| `GET /edge/v1/agent/policy` | — → 200 CollectionPolicy | `agent.policy` | Lire la politique effective du poste |
| `POST /edge/v1/agent/policy-results` | ApplicationResult → 200 Receipt | `agent.policy` | Confirmer la version réellement appliquée |
| `POST /edge/v1/agent/batches` | BatchRequest → 200 BatchResult | `agent.publish` | Confirmer chaque lot indépendamment |

### Parc local · 35 opérations

| Méthode et chemin | Entrée → réponse | Droit ou preuve | Fonction |
|---|---|---|---|
| `GET /edge/v1/me` | — → 200 Viewer | `profile.read` | Consulter ses périmètres locaux |
| `GET /edge/v1/locations` | — → 200 LocationPage | `locations.read` | Lister les sites et les groupes accessibles |
| `POST /edge/v1/sites` | SiteInput → 201 Location | `sites.manage` | Créer une agence |
| `PUT /edge/v1/sites/{siteId}` | SiteInput → 200 Location | `sites.manage` | Modifier les propriétés du site dans son périmètre |
| `GET /edge/v1/sites/{siteId}` | — → 200 Location | `locations.read` | Lire la révision du site |
| `POST /edge/v1/groups` | GroupInput → 201 Location | `groups.manage` | Créer un groupe |
| `PUT /edge/v1/groups/{groupId}` | GroupInput → 200 Location | `groups.manage` | Modifier un groupe sans changer son site |
| `GET /edge/v1/groups/{groupId}` | — → 200 Location | `locations.read` | Lire la révision du groupe |
| `POST /edge/v1/grants` | GrantInput → 201 Receipt | `grants.manage` | Déléguer un droit local limité |
| `POST /edge/v1/grants/{grantId}/revocations` | EndGrant → 200 Receipt | `grants.manage` | Révoquer une habilitation locale |
| `POST /edge/v1/invitations` | InvitationRequest → 201 Invitation | `enrollment.invite` | Créer un code d’enrôlement à usage unique |
| `POST /edge/v1/installations/{installationId}/revocations` | EdgeRevocation → 200 Receipt | `agents.revoke` | Retirer le droit de publier à une installation |
| `GET /edge/v1/assets` | — → 200 AssetPage | `assets.read` | Rechercher des équipements autorisés |
| `POST /edge/v1/assets` | AssetInput → 201 Asset | `assets.manage` | Inscrire manuellement un bien |
| `GET /edge/v1/assets/{assetId}` | — → 200 Asset | `assets.read` | Lire la fiche et son état daté |
| `POST /edge/v1/assets/{assetId}/assignments` | AssignmentInput → 200 Asset | `assets.assign` | Clôturer et ouvrir les affectations en une transaction |
| `POST /edge/v1/assets/{assetId}/labels` | — → 201 QrReference | `assets.label` | Émettre une référence opaque imprimable |
| `POST /edge/v1/labels/lookup` | QrLookup → 200 Asset | `assets.read` | Résoudre une référence QR après contrôle des droits |
| `GET /edge/v1/assets/{assetId}/inventory` | — → 200 Inventory | `inventory.read` | Lire le dernier inventaire autorisé et sa couverture |
| `GET /edge/v1/assets/{assetId}/series` | — → 200 SeriesPointPage | `metrics.read` | Consulter les séries de performances du poste |
| `GET /edge/v1/map` | — → 200 NetworkMap | `maps.read` | Lire les nœuds et les relations attestées |
| `POST /edge/v1/reports` | ReportRequest → 202 ReportStatus | `reports.export` | Demander un rapport différé |
| `GET /edge/v1/reports/{reportId}` | — → 200 ReportStatus | `reports.read` | Vérifier la disponibilité du rapport |
| `GET /edge/v1/reports/{reportId}/content` | — → 200 text/csv, application/pdf | `reports.export` | Obtenir le document après nouvelle autorisation |
| `POST /edge/v1/rules` | RuleInput → 201 Receipt | `alerts.configure` | Créer une règle de mesure avec seuil de retour |
| `POST /edge/v1/assets/{assetId}/maintenance` | MaintenanceWindow → 201 Receipt | `maintenance.plan` | Programmer une fenêtre de notification adaptée |
| `GET /edge/v1/incidents` | — → 200 IncidentPage | `incidents.read` | Lister les incidents du périmètre |
| `GET /edge/v1/incidents/{incidentId}` | — → 200 Incident | `incidents.read` | Lire l’état et la révision d’un incident |
| `POST /edge/v1/incidents/{incidentId}/transitions` | Transition → 200 Incident | `incidents.manage` | Traiter un incident sans écraser une décision concurrente |
| `GET /edge/v1/health` | — → 200 EdgeHealth | `operations.read` | Consulter la santé locale et le dernier contrôle de sauvegarde |
| `GET /edge/v1/changes` | — → 200 text/event-stream | `dashboard.read` | Recevoir des notifications de changement limitées aux droits |
| `GET /edge/v1/audit` | — → 200 AuditEntryPage | `audit.read` | Lire les traces locales autorisées |
| `POST /edge/v1/bindings` | BindingRequest → 201 Receipt | `sharing.manage` | Confirmer localement le partage et rattacher ce site |
| `GET /edge/v1/bindings/{bindingId}/sharing` | — → 200 SharingPolicy | `sharing.read` | Lire le partage effectif |
| `PUT /edge/v1/bindings/{bindingId}/sharing` | SharingPolicy → 200 SharingPolicy | `sharing.manage` | Remplacer la liste des catégories autorisées |

### Cloud · 16 opérations

| Méthode et chemin | Entrée → réponse | Droit ou preuve | Fonction |
|---|---|---|---|
| `GET /cloud/v1/me` | — → 200 Viewer | `profile.read` | Consulter ses organisations et délégations |
| `POST /cloud/v1/organizations` | OrganizationInput → 201 Receipt | `platform.organizations` | Créer une organisation centrale |
| `PUT /cloud/v1/organizations/{organizationId}/state` | OrganizationState → 200 Receipt | `platform.organizations` | Suspendre ou réactiver le contrat Cloud |
| `GET /cloud/v1/organizations/{organizationId}/state` | — → 200 OrganizationState | `platform.organizations` | Lire le statut du contrat et sa révision |
| `GET /cloud/v1/bindings` | — → 200 SiteStatusPage | `sites.read` | Distinguer site en retard et parc hors ligne |
| `POST /cloud/v1/grants` | GrantInput → 201 Receipt | `grants.manage` | Déléguer un périmètre central |
| `POST /cloud/v1/grants/{grantId}/revocations` | EndGrant → 200 Receipt | `grants.manage` | Révoquer une délégation centrale |
| `POST /cloud/v1/pairing-invitations` | PairingInvitationRequest → 201 Invitation | `sharing.manage` | Inviter un site avec périmètre proposé |
| `POST /cloud/v1/bindings/{bindingId}/withdrawals` | CloudWithdrawal → 200 Receipt | `sharing.manage` | Arrêter la réception sans désactiver le site local |
| `GET /cloud/v1/bindings/{bindingId}/aggregates` | — → 200 SharedAggregatePage | `metrics.read` | Consulter les synthèses par période |
| `GET /cloud/v1/bindings/{bindingId}/incidents` | — → 200 SharedIncidentPage | `incidents.read` | Consulter les incidents expurgés |
| `POST /cloud/v1/bindings/{bindingId}/requests` | CloudActionRequest → 202 CloudChange | `incidents.request` | Proposer un acquittement sous réserve de décision locale |
| `GET /cloud/v1/requests/{requestId}` | — → 200 CloudChange | `incidents.read` | Distinguer la demande du résultat effectif |
| `POST /cloud/v1/bindings/{bindingId}/policies` | SitePolicyInput → 201 Receipt | `policies.manage` | Proposer une politique de collecte au site |
| `GET /cloud/v1/bindings/{bindingId}/policies/{policyId}` | — → 200 SiteDecision | `policies.read` | Lire la décision rapportée par le site |
| `GET /cloud/v1/audit` | — → 200 AuditEntryPage | `audit.read` | Lire les traces centrales de son périmètre |

### Échanges · 8 opérations

| Méthode et chemin | Entrée → réponse | Droit ou preuve | Fonction |
|---|---|---|---|
| `POST /cloud/v1/pairings` | PairingInput → 201 Pairing | `invitation` | Confirmer le rattachement depuis le site |
| `POST /cloud/v1/pairings/resume` | ResumeRequest → 200 Pairing | `proof` | Récupérer la même identité après interruption |
| `POST /cloud/v1/streams/{streamId}/events` | ExportPacket → 200 ExportReceipt | `edge.publish` | Recevoir les événements autorisés par flux |
| `GET /cloud/v1/streams/{streamId}/position` | — → 200 StreamPosition | `edge.position` | Comparer les séquences après rétablissement |
| `GET /cloud/v1/site/policies` | — → 200 PolicyProposalPage | `edge.policy` | Relever les révisions destinées à ce site |
| `PUT /cloud/v1/site/policies/{policyId}/decision` | PolicyDecision → 200 Receipt | `edge.policy` | Confirmer la décision locale et la couverture |
| `GET /cloud/v1/site/requests` | — → 200 PendingActionPage | `edge.requests` | Lire les demandes métier en attente |
| `PUT /cloud/v1/site/requests/{requestId}/result` | ActionResult → 200 CloudChange | `edge.requests` | Rapporter la décision locale sans double effet |

## 7. Traçabilité des 40 cas d’utilisation

| Cas | Scénario | Opérations ou limite de périmètre |
|---|---|---|
| UC01 | Enrôler le poste | enrollAgent, resumeAgent, inviteAgent |
| UC02 | Recevoir la politique de collecte | readAgentPolicy, recordAgentPolicy |
| UC03 | Transmettre les mesures et l’inventaire | receiveLocalBatches |
| UC04 | Consulter les performances locales | Lecture locale par l’interface WPF via le service Windows. |
| UC05 | Vérifier le dernier envoi confirmé | receiveLocalBatches |
| UC06 | Gérer les sites et les groupes | listLocations, createSite, updateSite, readSite, createGroup, updateGroup, readGroup |
| UC07 | Attribuer les droits locaux | localViewer, grantLocal, endLocalGrant |
| UC08 | Rattacher un agent à un bien | enrollAgent, resumeAgent, inviteAgent, revokeInstallation |
| UC09 | Affecter ou déplacer un équipement | createAsset, assignAsset |
| UC10 | Imprimer ou lire une étiquette QR | issueLabel, lookupLabel |
| UC11 | Publier un signe de vie actuel | recordContact |
| UC12 | Consulter une fiche d’inventaire | listAssets, readAsset, readInventory |
| UC13 | Examiner les courbes de performance | readSeries, watchChanges |
| UC14 | Consulter les cartes autorisées | readMap |
| UC15 | Consulter un rapport de parc | requestReport, readReport, downloadReport |
| UC16 | Définir les seuils et les délais | createRule |
| UC17 | Planifier une maintenance | planMaintenance |
| UC18 | Recevoir une alerte locale | listIncidents, readIncident, watchChanges |
| UC19 | Prendre en charge un incident | changeIncident, watchChanges, requestAcknowledgment, getRequest, pollRequests, reportOutcome |
| UC20 | Vérifier le retour à la normale | readIncident, changeIncident |
| UC21 | Installer le serveur Windows natif | Installation EXE sur l’hôte, sans route publique. |
| UC22 | Déployer le serveur Linux avec Docker | Déploiement Docker sur l’hôte Linux. |
| UC23 | Vérifier et appliquer une mise à jour | Mise à niveau signée, gérée localement. |
| UC24 | Vérifier une sauvegarde hors hôte | edgeHealth |
| UC25 | Restaurer après approbation | Restauration isolée et approuvée, hors API métier. |
| UC26 | Créer ou suspendre une organisation | createOrganization, setOrganizationState, getOrganizationState |
| UC27 | Suivre la disponibilité des Edge | listBindings |
| UC28 | Déléguer les accès multisites | centralViewer, grantCentral, endCentralGrant |
| UC29 | Définir les données à partager | activateCloud, localSharing, changeSharing, inviteEdge, withdrawBinding |
| UC30 | Consulter les indicateurs consolidés | listAggregates, cloudIncidents |
| UC31 | Rattacher un Edge autorisé | activateCloud, inviteEdge, withdrawBinding, registerEdge, resumePairing |
| UC32 | Publier les agrégats et incidents | acceptExport |
| UC33 | Reprendre les lots non confirmés | acceptExport, readPosition |
| UC34 | Confirmer la politique appliquée | proposePolicy, readDecision, pollPolicy, reportDecision |
| UC35 | Contrôler les lacunes de synchronisation | edgeHealth, listBindings, readPosition |
| UC36 | Demander une assistance motivée | Assistance P2 : demande future, exclue du pilote. |
| UC37 | Accepter ou refuser la demande | Assistance P2 : approbation future. |
| UC38 | Accepter ou refuser la session | Assistance P2 : consentement de l’utilisateur du poste. |
| UC39 | Consigner le résultat de l’intervention | Assistance P2 : résultat à tracer dans une phase ultérieure. |
| UC40 | Consulter les traces d’audit | localAudit, centralAudit |

## 8. Vérifications de conception

Les contrôles portent sur des données fictives, pas sur un serveur. Les références internes, paramètres de chemin, identifiants d’opération, schémas JSON et références aux tables ont été contrôlés. Pas de certification OpenAPI complète par un validateur dédié, ni de test réseau, d’authentification ou de charge.

| Exemple | Modèle | Résultat conforme à l’attendu |
|---|---|---|
| Zéro réellement mesuré | Reading | Accepté |
| Température indisponible | Unavailable | Accepté |
| Valeur fictive sur donnée absente | Unavailable | Refusé |
| Pourcentage supérieur à 100 | Reading | Refusé |
| Unité incompatible | Reading | Refusé |
| Deux lots correctement identifiés | BatchRequest | Accepté |
| Enveloppe vide | BatchRequest | Refusé |
| Réponse partielle | BatchResult | Accepté |
| Rejet sans code | DeliveryResult | Refusé |
| Séquence avec lacune | StreamPosition | Accepté |
| Agrégat autorisé | SharedAggregate | Accepté |
| Identifiant réseau ajouté à un agrégat | SharedAggregate | Refusé |
| Moyenne sans observation | AggregateValue | Refusé |
| Décision pas encore reçue | SiteDecision | Accepté |
| Décision annoncée mais absente | SiteDecision | Refusé |
| Attribution sans technicien | Transition | Refusé |
| Révision obsolète | Problem | Accepté |
| Date sans zone UTC | Reading | Refusé |

## 9. Arbitrages avant les migrations

**A — Révisions des sites et des groupes.** Les tables approuvées en 2.9 ne portent pas de colonne de révision pour ces objets. Pour contrôler les modifications concurrentes, proposer une révision monotone sur les deux tables, incrémentée dans la transaction métier. Pour le statut de l’organisation, employer une révision de même nature. L’ETag retourné est opaque et non une date fournie par le poste.

**B — Invitations Cloud et reprise des écritures humaines.** Les tables de phase 2.9 ne matérialisent pas complètement la durée de vie des invitations de rattachement ni le rejeu des créations humaines. Proposer un registre des invitations Cloud à usage unique avec empreinte, expiration, référence de demande et rattachement, ainsi qu’un registre d’idempotence dans chaque serveur pour les créations concernées. Ne pas enregistrer un code brut ou une réponse secrète. Les tables de réception des lots techniques restent séparées.

**C — Décisions reportées à la phase 2.11.** Confirmer le mécanisme de session des interfaces humaines, le cycle des certificats, le mode de preuve de possession et les durées de rétention. Les chemins d’accès décrivent les responsabilités métier, pas une solution d’identité déployée. Les seuils de taille, les limites de débit et la reprise d’inventaire segmenté devront être qualifiés avant mise en service.

Le dictionnaire validé en phase 2.9 n’a pas été modifié. Les décisions A et B sont approuvées et seront intégrées à la révision finale du modèle. La phase 2.11 est autorisée.
