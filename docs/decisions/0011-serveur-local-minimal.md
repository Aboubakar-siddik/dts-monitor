# E5 / S1–S3 · Serveur local minimal

- **Statut :** acceptée
- **Date :** 2026-12-22
- **Validée par :** porteur du projet

## Contexte

Première tranche de la phase 5 pour le test sur réseau local (ADR 0010). Conception : `docs/phase-05/PC-Sentinel-5.0-Conception-serveur-local-minimal.md`.

## Décision

Choix techniques E5-1 à E5-8 de la conception : NestJS 12 sur Node 26, `pg` (MIT), migrations SQL versionnées, `@peculiar/x509` (MIT) ; autorité locale ECDSA P-256 dont l’empreinte est communiquée aux agents ; certificat serveur couvrant les adresses du réseau local ; certificats d’agents de 120 jours ; écoute HTTPS 8443 sur toutes les interfaces avec certificat client facultatif pour l’enrôlement seulement ; codes de 80 bits, 15 min, usage unique, conservés en empreinte ; API d’administration locale 127.0.0.1:8444 à jeton ; numéros de parc préfixe + séquence ; hébergement Windows par un service .NET qui supervise `node.exe`.

Compléments du modèle :

| Réf. | Décision |
|---|---|
| S1 | `Edge.demande.cle_publique` (bytea, SPKI DER) pour vérifier la preuve de reprise. |
| S2 | `Edge.certificat.pem` (text) pour renvoyer la même réponse lors d’une reprise. |
| S3 | Table `Edge.defi` (`org_id`, `id`, `demande_id`, `empreinte_defi`, `expire_le`, `consomme_le`) : défis à usage unique, jamais conservés en clair. |

## Conséquences

Dictionnaire : 92 tables, 642 colonnes, 164 références. Une seule organisation, un site et un groupe créés par défaut ; comptes techniciens, MFA et tableau de bord reportés. Clé privée de l’autorité protégée par les droits du fichier uniquement.
