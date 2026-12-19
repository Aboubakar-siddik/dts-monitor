# PC Sentinel · 4.8 — Enrôlement et identité

**Tâche réalisée le 19/12/2026, à valider.** Décisions : `docs/decisions/0009-enrolement-identite-agent.md` (contrat 0.4.0, E1 à E4, schéma du poste v2). Réserve S2 de la revue 2.12 levée pour l’agent.

## 1. Architecture

| Couche | Contenu |
|---|---|
| Contrat 0.4.0 | Défi de reprise (`POST /edge/v1/enrollments/challenges`), preuve signée dans `ResumeRequest`, `organizationId` et `edgeId` dans `Enrollment`, renouvellement `POST /edge/v1/agent/certificate`, formats et codes d’erreur. Modèles C#, exemples, types TypeScript et cas Ajv à jour. |
| Domaine (`Agent.Domain/Identity`) | `TrustFingerprint` (empreinte saisie, séparateurs admis), `EdgeAddress` (HTTPS seul, sans identifiants ni paramètres), `InstallationRecord`, `PendingEnrollment`, `KeyReference` (TPM ou logiciel), texte canonique de la preuve, règle de renouvellement à J-45. |
| Application (`Agent.Application/Enrollment`) | Ports `IMachineKeyStore`, `IIdentityStore`, `IEnrollmentClient` ; `IdentityState` (installation courante, révocation) ; `EnrollmentService` (vérification du serveur, demande, reprise avec preuve) ; `IdentityJob` (reprise automatique et renouvellement toutes les 15 min) ; `ActiveInstallationGate` (collecte et envoi suspendus sans installation active). Livraison et signe de vie enregistrent `AGENT_REVOKED`. |
| Infrastructure | `CngMachineKeyStore` (ECDSA P-256 non exportable, puce TPM sinon fournisseur logiciel, demande PKCS#10, signature IEEE P1363, contrôle de correspondance certificat/clé) ; `InstallationCertificateSource` (certificat client associé à la clé, suit les renouvellements) ; `EdgeEnrollmentHttpClient` (sans certificat client, empreinte vérifiée à chaque appel) ; `SqliteIdentityStore` ; migration 2 du schéma ; échange HTTP commun `ContractHttpExchange`. |

## 2. Déroulement

1. **Vérification du serveur** avec l’empreinte fournie par l’administrateur, avant toute saisie ou transmission du code. Un certificat différent, un nom ou une adresse absents du certificat : refus immédiat.
2. **Demande** : clé non exportable créée (TPM si possible), demande de certificat signée, demande enregistrée localement **avant** l’envoi. Le code n’est jamais conservé.
3. **Réponse reçue** : contrôle que le certificat porte bien la clé de l’agent et que la politique initiale est valide, puis enregistrement atomique (installation active, demande terminée, politique active). Un réenrôlement remplace l’installation précédente et supprime son ancienne clé.
4. **Réponse perdue** : la demande est conservée ; au prochain passage (ou avant tout nouvel enrôlement), l’agent obtient un défi, signe le texte canonique et récupère **la même installation**. Un nouveau code n’est jamais utilisé tant qu’une demande antérieure peut avoir abouti.
5. **Refus** (code invalide, demande inconnue, preuve invalide) ou demande de plus de 7 jours : demande abandonnée et clé supprimée.
6. **Renouvellement** à partir de 45 jours avant l’échéance, avec une nouvelle clé ; l’ancienne clé n’est supprimée qu’après l’enregistrement du nouveau certificat ; en cas d’échec, l’ancien certificat reste utilisé.
7. **Révocation** (`AGENT_REVOKED` sur la livraison, le signe de vie ou le renouvellement) : installation révoquée en base, certificat client retiré, collecte et envoi suspendus, lots conservés, réenrôlement par un nouveau code.

## 3. Tests

Domaine : empreintes (formats acceptés, refus), adresses (normalisation, refus de HTTP, d’identifiants, de paramètres), références de clé, texte de preuve, échéance de renouvellement. Application : serveur non reconnu refusé avant le code ; enrôlement complet ; réponse perdue reprise avec preuve vérifiée sans double installation ; nouveau code non utilisé tant qu’une demande peut avoir abouti ; code refusé ; demande inconnue ou trop ancienne ; certificat portant une autre clé ; réenrôlement ; renouvellement (avant échéance, réussi, en échec, révocation) ; révocation à la livraison et au signe de vie ; garde des travaux.

Infrastructure, **sur ce poste** : clé créée dans la **puce TPM 2.0** et non exportable ; repli logiciel non exportable ; demande PKCS#10 vérifiée ; signature vérifiée avec la clé publique du certificat ; contrôle certificat/clé ; suppression. Base : demande puis installation et politique, réenrôlement, renouvellement, contrainte sur l’empreinte, **migration d’une base version 1 vers 2**. **De bout en bout** (HTTPS réel, serveur simulé appliquant le contrat 0.4.0) : empreinte différente refusée sans aucune requête ni clé créée ; réponse perdue puis reprise avec preuve vérifiée par le serveur, installation unique, puis **authentification mTLS avec la clé TPM** ; renouvellement mTLS avec nouvelle clé et suppression de l’ancienne ; révocation respectée ; code refusé sans clé ni installation restantes.

Solution complète : **390 tests .NET réussis sur 5 passes**, compilation sans avertissement ; tests TypeScript : 35 tests de contrat réussis. Aucune clé ni aucun certificat de test ne reste sur le poste.

## 4. Limites

- Clés et certificats créés sous le compte du développeur ; le fonctionnement sous le compte virtuel du service (profil, accès à la puce TPM) sera vérifié en tâche 4.9.
- Les stockages construits pour une installation (file, inventaire, politique) devront être recréés après un réenrôlement : à traiter lors de l’assemblage du service (4.9).
- La révocation du certificat du serveur n’est pas vérifiée (autorité locale sans liste de révocation) ; l’expiration du certificat de l’agent sans renouvellement possible impose un réenrôlement.
- L’opération de défi équivalente pour le rattachement Edge–Cloud reste à définir (phase 7). Le serveur local (phase 5) devra implémenter E1 à E4.
- L’assistant graphique de saisie (adresse, empreinte, code) sera livré avec l’interface locale.
