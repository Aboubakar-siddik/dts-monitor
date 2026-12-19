# E1–E4 · Enrôlement et identité de l’agent (contrat 0.4.0)

- **Statut :** acceptée
- **Date :** 2026-12-18
- **Validée par :** porteur du projet
- **Lève :** réserve S2 de la revue 2.12 pour l’agent (le rattachement Edge–Cloud reste à traiter en phase 7)

## Contexte

La tâche 4.8 met en œuvre l’enrôlement (A2, A3). Le contrat 0.3.0 ne permettait pas une reprise interopérable après réponse perdue (preuve générique), ne prévoyait pas le renouvellement des certificats de 120 jours (architecture de sécurité 2.11) et ne transmettait pas l’organisation ni le serveur local, colonnes obligatoires de la base du poste.

## Décision

| Réf. | Décision |
|---|---|
| E1 | `POST /edge/v1/enrollments/challenges` délivre un défi aléatoire de 32 octets, à usage unique, valable 2 minutes au plus. `ResumeRequest` porte le défi et une preuve : signature ECDSA P-256 / SHA-256 au format IEEE P1363, en base64url, du texte `PCS-ENROLLMENT-RESUME-V1\n{requestId}\n{challenge}\n{empreinte}` (empreinte SHA-256 en hexadécimal majuscule de l’ancre de confiance utilisée par l’agent). La preuve est liée à la demande, à la clé initiale et au serveur destinataire. |
| E2 | `POST /edge/v1/agent/certificate` (mTLS) renouvelle le certificat avec une nouvelle clé ; renouvellement à partir de 45 jours avant l’échéance. |
| E3 | `Enrollment` contient `organizationId` et `edgeId`. |
| E4 | Demande PKCS#10 en PEM, clé ECDSA P-256 ; certificat en PEM suivi de la chaîne de l’autorité ; codes `AGENT_REVOKED`, `INVITATION_INVALID`, `REQUEST_UNKNOWN`, `CHALLENGE_EXPIRED`, `PROOF_INVALID`. |

Choix de mise en œuvre de l’agent :

- Clé ECDSA P-256 non exportable, liée au compte du service, créée dans la puce TPM (fournisseur « Microsoft Platform Crypto Provider ») lorsqu’elle est disponible, sinon dans le fournisseur logiciel de Windows ; la protection obtenue est visible dans l’état de l’agent.
- Le serveur est vérifié (empreinte, nom, dates) avant toute saisie ou transmission du code d’invitation. La demande est enregistrée localement avant son envoi ; le code n’est jamais conservé.
- `AGENT_REVOKED` fait passer l’installation à l’état révoqué : collecte et envoi suspendus, lots conservés pour diagnostic ; un réenrôlement exige un nouveau code.
- Schéma du poste version 2 : `installation.empreinte_serveur`, `installation.certificat`, `installation.certificat_expire_le`, `demande.empreinte_serveur`. Ajoutées par `ALTER TABLE`, ces colonnes sont facultatives pour SQLite mais contrôlées par contrainte de format et toujours renseignées par l’agent.

## Conséquences

Le schéma `ResumeRequest` est partagé avec le rattachement Edge–Cloud : l’opération de défi équivalente côté Cloud reste à définir en phase 7. Dictionnaire : 91 tables, 634 colonnes. Le serveur local (phase 5) devra implémenter E1 à E4 et présenter sa chaîne de certificats.
