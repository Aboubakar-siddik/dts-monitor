# PC Sentinel · 5.1 — Note de tâche : serveur local minimal

**Date :** 22/12/2026 · **Conception :** `PC-Sentinel-5.0-Conception-serveur-local-minimal.md` · **ADR :** 0011

## Réalisé

| Élément | Fichiers |
|---|---|
| Configuration (fichier du dossier de données + variables `PC_SENTINEL_*`) | `src/node/apps/edge/src/config/edge-config.ts` |
| Migrations versionnées (empreinte, verrou, droits du rôle applicatif) | `src/database/migrator.ts`, `database/edge/migrations/0001_serveur_minimal.sql` |
| Contexte par défaut (serveur, organisation, site PCS, groupe « Postes », politique 30 s / 60 s / 24 h), jeton d'administration | `src/bootstrap/edge-context.ts` |
| Autorité locale ECDSA P-256, certificat serveur (nom + IPv4 du réseau local, réémis si une adresse apparaît), certificats d'agents 120 j, vérification PKCS#10 et preuve de reprise | `src/pki/` |
| Enrôlement : code 80 bits 15 min à usage unique (empreinte seule en base), rejeu idempotent, défi 2 min, reprise avec preuve, 5 échecs/min/adresse | `src/enrollment/` |
| Opérations mTLS de l'agent : signe de vie, politique, résultat, renouvellement (nouvelle clé exigée, 5/jour), lots (validation par lot, doublon, conflit, séquence réutilisée, mesures, inventaire) | `src/agent/`, `src/http/guards.ts` |
| API d'administration locale 127.0.0.1:8444 (état, codes, postes, fiche, révocation) | `src/admin/` |
| Erreurs Problem+json, refus précoce sans certificat client avant lecture du corps, limites de taille | `src/http/` |
| Validation par le contrat OpenAPI 0.4.0 (Ajv, mode strict) | `src/contract/contract-validator.ts` |

## Tests

- **47 tests Vitest** (`npm run test --workspace @pc-sentinel/edge`) dont 23 d'intégration avec **PostgreSQL réel**
  (schéma isolé supprimé ensuite) et **TLS réel** : réponses validées contre le contrat, refus attendus
  (code réutilisé, expiré, inconnu ; 429 après 5 échecs ; preuve falsifiée ; défi expiré ou rejoué ; certificat
  étranger ; installation révoquée, y compris sur une connexion déjà ouverte), rôle applicatif sans droit de
  structure, migration modifiée détectée, redémarrage sans recréation.
- **Bout en bout avec le vrai agent .NET** (`tests/windows/PcSentinel.Agent.Service.Tests/EdgeServerEndToEndTests.cs`,
  2 tests) contre le serveur compilé : vérification de l'empreinte (bonne et mauvaise), enrôlement, mesures,
  inventaire réel du poste (Lenovo, i7-8565U, SSD 256 Go, 42 logiciels, 18 interfaces), signe de vie, renouvellement
  à J+80 avec nouvelle clé, révocation constatée par l'agent ; réponse d'enrôlement perdue puis reprise avec preuve,
  sans seconde installation.

## Écarts corrigés pendant la tâche

- **Horloge de l'agent en retard** : le certificat serveur n'était antidaté que de 5 min ; un agent dont l'horloge
  retarde le refusait. Il est désormais antidaté d'un jour (`Validity.serverBackdateMs`). Mis en évidence par le test
  de bout en bout.
- `.prettierignore` : le fichier WiX de l'installateur de l'agent était analysé à tort par Prettier.

## Limites assumées (tranche minimale)

- Limitation des essais d'enrôlement en mémoire : remise à zéro au redémarrage.
- Clé de l'autorité et jeton d'administration protégés par les droits du dossier de données : l'installateur du
  serveur (étape suivante) restreindra ce dossier aux Administrateurs et au compte du service.
- Une organisation, un site, un groupe ; pas de comptes techniciens ni de tableau de bord ; pas de TimescaleDB,
  d'agrégats ni de conservation des mesures.
- Éditeur des logiciels et attributs complémentaires des interfaces réseau (passerelle, DNS) non conservés : le
  modèle minimal n'a pas ces colonnes.
- Après renouvellement, l'ancien certificat reste valide jusqu'à son échéance (la révocation de l'installation les
  révoque tous).
- Le certificat serveur couvre toutes les IPv4 actives, y compris celles des cartes virtuelles (Hyper-V, VMware).

## Points ouverts

- Le test de rendu WPF de l'agent (`VisualRenderingTests`) échoue de façon reproductible depuis 10 h (« L'objet
  Application est en cours de fermeture ») alors qu'il réussissait à 08 h 18 ; aucun fichier de l'agent Desktop ni de
  ses tests n'a changé (vérifié par Git), reconstruction complète sans effet, verrouillage de session écarté.
  Diagnostic : la vue d'accueil se charge seule mais échoue imbriquée dans la fenêtre principale. Les 12 autres tests
  de l'interface réussissent. À résoudre au début de l'étape suivante (gestionnaire graphique, mêmes tests WPF).
- Écoute sur toutes les interfaces : la règle du pare-feu Windows (port 8443) sera créée par l'installateur du
  serveur.
