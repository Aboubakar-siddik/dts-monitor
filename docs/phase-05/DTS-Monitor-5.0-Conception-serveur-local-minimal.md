# DTS Monitor · 5.0 — Conception du serveur local minimal

**Validée le 22/12/2026 (ADR 0011) ; réalisation : note 5.1.** Objectif (ADR 0010) : premier test réel sur réseau local, entièrement par interfaces graphiques. Ce serveur est la **première tranche** de la phase 5 ; il n’en supprime aucune exigence.

## 1. Périmètre

| Inclus | Reporté (phase 5 complète, 6, 7) |
|---|---|
| Les 8 opérations agent du contrat 0.4.0 : enrôlement, défi, reprise, signe de vie, politique, résultat de politique, lots, renouvellement | Comptes techniciens, MFA, rôles, sessions humaines |
| Autorité de certification locale, certificat serveur couvrant les adresses du réseau local | Tableau de bord Web, API de consultation du parc |
| Codes d’enrôlement à usage unique (15 min) | Alertes, incidents, règles, rapports |
| Enregistrement des lots (dédoublonnage, conflits), mesures, inventaire, présence | TimescaleDB, agrégats, conservation |
| Révocation d’une installation | Organisations, sites et groupes multiples (une organisation, un site, un groupe créés par défaut) |
| API d’administration **locale** pour le gestionnaire graphique | Synchronisation Cloud, sauvegardes |

## 2. Choix techniques

| Réf. | Proposition | Justification |
|---|---|---|
| E5-1 | NestJS 12 sur Node 26 (squelette existant), `pg` 8.23 (MIT) pour PostgreSQL, migrations SQL versionnées dans `database/edge/migrations`, `@peculiar/x509` 3.1 (MIT) pour lire les demandes PKCS#10 et émettre les certificats | Pile validée en phase 1 ; pas d’ORM : requêtes SQL explicites et contrôlées ; Node ne sait pas émettre de certificats seul |
| E5-2 | Autorité locale ECDSA P-256 (10 ans) créée au premier démarrage. Certificat serveur (1 an) émis par elle avec le nom de la machine et **toutes ses adresses IPv4 du réseau local**, réémis automatiquement si une adresse change. **L’empreinte communiquée aux agents est celle de l’autorité** : elle ne change pas avec l’adresse IP. Le serveur présente sa chaîne complète (exigence de la tâche 4.7). | Confiance A3 sans exception de certificat |
| E5-3 | Certificats des agents : 120 jours, sujet = identifiant d’installation, usage « authentification client », émis depuis la demande PKCS#10 après vérification de sa signature | Architecture de sécurité 2.11 |
| E5-4 | Écoute HTTPS sur **toutes les interfaces, port 8443** ; certificat client demandé mais facultatif pour les seules opérations d’enrôlement ; exigé et vérifié (autorité locale + installation active) pour toutes les autres ; installation révoquée → 401 `AGENT_REVOKED` | mTLS (contrat) |
| E5-5 | Codes d’enrôlement : 16 caractères sans ambiguïté (`K7QM-2XPA-9DRT-H4WE`, 80 bits), valables 15 min, usage unique, conservés uniquement sous forme d’empreinte, 5 essais invalides par minute et par adresse au plus | Conception 2.2 et 2.10 |
| E5-6 | API d’administration sur **127.0.0.1:8444 uniquement**, protégée par un jeton local lisible par les seuls Administrateurs ; le gestionnaire graphique s’exécute donc en administrateur | Simplification temporaire validée (ADR 0010) |
| E5-7 | Numéros de parc attribués par le serveur : préfixe du site + séquence (`DTS-PC-0001`) | Cahier des charges § 6 |
| E5-8 | Hébergement Windows (étape suivante) : service Windows .NET qui supervise `node.exe` embarqué (binaire officiel, licence MIT) ; aucun composant tiers d’hébergement | Cohérent avec les outils déjà utilisés |

## 3. Tables utilisées (dictionnaire 2.12)

`organisation`, `site`, `groupe`, `bien`, `invitation`, `demande`, `installation`, `certificat`, `politique`, `application_politique`, `presence`, `reception`, `serie`, `observation`, `inventaire`, `composant`, `logiciel`, `interface_reseau`, `audit_instance`, `serveur`.

**Compléments nécessaires (à valider, ADR 0011) :**

| Réf. | Manque | Proposition |
|---|---|---|
| S1 | La reprise exige de vérifier la preuve avec la clé publique de la demande ; `demande` n’en conserve que l’empreinte | Colonne `demande.cle_publique` (SPKI DER) |
| S2 | La reprise doit renvoyer la même réponse, certificat compris ; `certificat` n’en conserve que l’empreinte | Colonne `certificat.pem` (partie publique) |
| S3 | Défis de reprise à usage unique (E1) | Nouvelle table `defi` (`org_id`, `id`, `demande_id`, `empreinte_defi`, `expire_le`, `consomme_le`) |

La clé privée de l’autorité locale n’est **jamais** en base : fichier du dossier de données du serveur, réservé aux Administrateurs et au service.

## 4. Comportements clés

- **Enrôlement** : code valide → demande, bien, installation, certificat et politique initiale créés dans une seule transaction ; code consommé atomiquement. Même `requestId` rejoué → même réponse, sans nouvelle installation.
- **Lots** : `reception` garde l’identifiant, la séquence et l’empreinte du contenu. Même identifiant et même contenu → `duplicate` ; contenu différent → `conflict` ; lot invalide → `rejected` avec motif ; résultat individuel pour chacun des 50 lots au plus.
- **Signe de vie** : met à jour `presence` ; renvoie la révision de politique attendue.
- **Révocation** (gestionnaire) : installation révoquée, certificat marqué révoqué ; refus immédiat des opérations, y compris sur une connexion ouverte.
- **Journal** : chaque décision sensible (enrôlement, refus, révocation, renouvellement) dans `audit_instance`, sans code ni preuve.

## 5. Tests prévus

Tests unitaires et d’intégration avec une base PostgreSQL de test ; **test de bout en bout avec le vrai agent .NET** (enrôlement, reprise, lots, signe de vie, renouvellement, révocation) ; contrôle de conformité des réponses au contrat OpenAPI (Ajv).

## 6. Limites assumées

Une seule organisation ; pas de comptes techniciens ; clé de l’autorité protégée par les droits du fichier seulement (pas de module matériel) ; pas d’agrégats ni de conservation ; le serveur doit disposer de PostgreSQL (déjà installé sur le poste de développement ; l’installateur du serveur traitera ce point).
