# ADR 0016 — Organisation du parc (contrat 0.6.0)

- **Statut :** acceptée (31/12/2026)
- **Décideur :** porteur du projet
- **Conception :** `docs/phase-05/DTS-Monitor-5.5-Conception-organisation-du-parc.md`

## Contexte

Le serveur local créait une organisation, un site et un groupe par défaut ; le groupe d'un poste se déduisait du code
d'enrôlement utilisé. Le cahier des charges (§5, §6, §8) demande une arborescence Organisation → Site → Groupe →
Équipement modifiable sans perte d'historique, des étiquettes techniques, des QR codes, l'enregistrement manuel, la
détection des agents inconnus, le cycle de vie du matériel et l'état « En maintenance ».

## Décisions

| Repère | Décision |
|---|---|
| O1 | Plusieurs organisations par serveur local ; toutes les données sont filtrées par organisation ; un poste ne change jamais d'organisation (transfert = réforme puis nouvel enrôlement). |
| O2 | Préfixe de 2 à 8 caractères par site, modifiable tant qu'aucun numéro n'a été attribué. Numéro de parc attribué à l'enrôlement, **jamais modifié** (même en changeant de site) ni réutilisé. **Complément validé :** le nom d'usage du poste se modifie à tout moment, distinct du nom Windows relevé par l'agent ; chaque renommage est historisé. |
| O3 | Archivage (restaurable) dès qu'un élément a servi ; suppression réelle seulement s'il n'a jamais servi ; contrôle de version `If-Match` sur organisations, sites et groupes. Un groupe peut changer de site dans son organisation. |
| O4 | Affectations historisées : au plus une ouverte par poste, clôture et ouverture dans une même transaction, motif obligatoire, responsable en texte libre (pas d'annuaire), auteur selon les acteurs des incidents. Reprise des postes existants par la migration. |
| O5 | Étiquettes techniques libres normalisées (minuscules, sans espace, 2 à 40 caractères, 20 par poste), non historisées. |
| O6 | Cycle de vie : `inService`, `inStock`, `maintenance` (aucune nouvelle alerte, fin prévue facultative), `retired` (définitif, révoque l'installation). |
| O7 | QR = référence opaque `DTSM-` + 16 caractères base 32 (80 bits aléatoires), unique sur le serveur, sans donnée sensible ; impression à nouveau avec la même référence ; remplacement = nouvelle référence et révocation de l'ancienne. |
| O8 | Planche A4 63,5 × 38,1 mm (21 étiquettes) ou étiquette unitaire ; impression Windows ou PDF ; bibliothèque QRCoder (licence à vérifier au développement). |
| O9 | Enregistrement manuel d'équipements sans agent ; code d'enrôlement pouvant viser un poste existant dont l'installation est révoquée ou absente. |
| O10 | Journal des tentatives refusées (enrôlement, connexion), propre à l'instance, regroupé, sans secret, conservé 30 jours ; aucune admission automatique ; pas de découverte réseau dans ce lot. |

## Conséquences

- **Contrat 0.6.0** : `Organization`, `OrganizationPage`, `AssetUpdate`, `LifecycleChange`, `Assignment`,
  `AssignmentPage`, `AssetEvent`, `AssetEventPage`, `LabelResolution`, `TagList`, `Refusal`, `RefusalPage` ;
  compléments de `Location`, `SiteInput`, `Asset` (`lifecycle` et `tags` obligatoires), `AssetInput`,
  `AssignmentInput` (`responsible` en texte remplace `responsibleRef`) et `QrReference` ; opérations d'organisation,
  d'archivage, de suppression, de renommage, de cycle de vie, d'historiques, d'étiquettes et d'agents inconnus.
  L'API de l'agent est inchangée : aucune nouvelle version de l'agent.
- **Migration `0004_organisation_parc.sql`** : `organisation.revision`, `bien.cycle`, `bien.maintenance_fin`, `bien.nom_personnalise` (l'inventaire ne remplace plus un nom choisi), tables
  `affectation`, `tag_bien`, `etiquette`, `evenement_bien`, `refus`, colonne `invitation.bien_cible`.
- **Dictionnaire 2.12 révisé** : 95 tables, 673 colonnes, 167 références.
- Écart avec le dictionnaire 2.12 initial : `affectation.responsable_ref` (référence) devient `responsable` (texte),
  `affectation.auteur_id` (compte) devient `auteur` / `auteur_ref` en attendant les comptes du lot 5.6 ; la référence
  QR est unique sur tout le serveur (et non par entreprise) pour que la recherche multi-organisations reste sans
  ambiguïté.
- **Serveur rendu multi-organisations** (constat de l'étape 2) : l'agent est rattaché à l'organisation de son
  installation (recherche du certificat sans organisation présupposée), le code d'enrôlement est cherché dans toutes
  les organisations actives, la politique et les règles sont lues par organisation, l'évaluation des alertes et
  l'agrégation parcourent toutes les organisations actives. Chaque organisation créée reçoit son périmètre, sa
  politique révision 1 et le catalogue de règles. Index ajoutés : `certificat(empreinte)`, `invitation(empreinte)`,
  `demande(id)`.
- **Limite** : les agrégats journaliers d'une organisation suivent le fuseau de son plus ancien site actif ; des sites
  d'une même organisation dans des fuseaux différents partagent ce découpage.
- **Nom personnalisé** : `bien.nom_personnalise` empêche l'inventaire de remplacer un nom choisi par le nom Windows.
- Les comptes techniciens par organisation et la séparation par politiques SQL restent au lot 5.6 : d'ici là,
  l'administrateur local voit toutes les organisations du serveur.
