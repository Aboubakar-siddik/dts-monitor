# PC Sentinel · 2.11 — Architecture de sécurité

**Version 0.1 · Conception à valider.** Les décisions A et B de la phase 2.10 sont approuvées. Les paramètres de sécurité ci-dessous sont proposés ; ils ne décrivent pas un système déjà installé. Aucun test en fonctionnement n’a été réalisé.

## 1. Périmètre et principe d’autorité

L’Edge du site reste responsable de la supervision locale, de ses comptes et de ses installations. Le Cloud est facultatif. Une indisponibilité du Cloud ne désactive ni la collecte ni les administrateurs locaux. Elle ne doit pas non plus créer de droits de remplacement. Le pilote reste en lecture seule sur les PC. Les comptes techniques n’ont aucun accès interactif au parc.

| Frontière | Identité et autorité | Limite obligatoire |
|---|---|---|
| WPF client → service Windows | Identité Windows de la session et canal limité à la machine | Données de son poste seulement. L’interface ne détient ni clé privée ni accès direct au cache. |
| Service Windows → Edge | Certificat propre à l’installation après enrôlement | Installation active et rattachement vérifiés à chaque opération ; pas d’autorité sur un autre poste. |
| Console WPF ou navigateur → Edge | Session locale nominative | Même API et mêmes règles sur les deux interfaces. Aucune dépendance à un annuaire en ligne. |
| Gestionnaire local → hôte Windows | Autorisations d’exploitation de l’hôte | Le diagnostic reste indépendant de l’API, sans accès parallèle aux fiches du parc. |
| Edge → Cloud | Identité par rattachement et entreprise | Connexions sortantes uniquement. La base du site n’est jamais accessible au Cloud. |
| Utilisateur → Cloud | Session centrale distincte | Un contexte d’entreprise explicite. L’exploitant de plateforme ne reçoit pas automatiquement les données des entreprises. |

### Lecture de la matrice

Les 65 opérations métier sont reprises une seule fois. Le profil indiqué est un exemple de bénéficiaire possible, jamais une attribution automatique. La permission déclarée, les droits sur la cible et l’état courant restent obligatoires. Les quatre opérations d’inscription et de reprise n’ont pas de session préalable dans OpenAPI ; elles ne sont pas anonymes au sens métier. TLS vérifié et preuve adaptée restent obligatoires. Définir explicitement ces exigences dans la documentation des clients générés.

## 2. Identités humaines et accès hors ligne

**Choix proposé :** autorité d’identité maintenue localement pour l’Edge et autorité centrale distincte. Favoriser une solution éprouvée, disponible hors ligne, sans développer de primitives cryptographiques. Les mots de passe ne sont jamais stockés en clair ni réversiblement. Utiliser un mécanisme adaptatif de hachage de mots de passe fourni par le composant d’identité, avec paramètres évalués sur le serveur cible. Limiter les tentatives et tracer les refus sans exposer l’existence d’un compte.

- Première activation locale à usage unique, sans compte administrateur partagé. Enregistrer deux moyens de récupération indépendants avant le pilote. Un compte désactivé perd ses droits pour toutes les nouvelles opérations ; interrompre aussi les flux en cours et réévaluer les travaux différés.
- MFA obligatoire pour les administrateurs et les accès sensibles. Privilégier les clés matérielles compatibles avec la connexion locale ; prévoir un facteur temporel hors ligne en solution de repli, avec une horloge fiable sur le LAN. La compatibilité de l’interface native sans navigateur doit être qualifiée avant le choix définitif du composant.
- Propositions de durée pour les humains : 15 minutes d’inactivité, 8 heures au maximum par session et confirmation MFA datant de moins de 5 minutes pour les actions indiquées dans la matrice. Une activité automatique de tableau de bord ne prolonge pas la session humaine. Les agents ne dépendent pas de cette session.
- Le serveur vérifie domaine, destinataire, durée et révocation. Un accès central n’est pas accepté par l’Edge. Les sessions locales restent renouvelables sans Internet. Pas de jeton dans une URL, un journal ou le stockage Web persistant. Pour le navigateur, privilégier une session protégée par le serveur Web de même origine ; dans ce modèle, le serveur Web présente le jeton à l’API métier. Prévoir contrôle d’origine et protection des requêtes modifiant l’état. Les flux d’événements utilisent le même contexte et s’arrêtent à la perte des droits.
- La console Windows utilise un contexte nominatif protégé par le système. Le poste client et le gestionnaire de services ne reçoivent pas de session d’administration globale. Procédure de récupération à double contrôle administratif, tracée et utilisable hors Internet, sans secret universel de dépannage.

## 3. Identités machine et confiance TLS

TLS 1.2 au minimum, 1.3 privilégié. Vérifier la chaîne, le nom DNS ou l’adresse inscrite au certificat, les dates et l’usage attendu. Aucun mode « ignorer le certificat ». Distribuer la confiance initiale par un support vérifié indépendant du code d’invitation. Une installation sans domaine public reste possible avec une autorité locale appropriée.

1. Sur le poste, créer une identité d’installation et une clé privée protégée par Windows, non exportable lorsque le matériel et le fournisseur le permettent. Ne pas incorporer cette identité à une image clonée.
2. L’invitation vise une organisation et un périmètre précis. Proposer 15 minutes de validité et un usage unique. La consommation et l’inscription de la demande sont atomiques. Le serveur vérifie la possession de la clé publique présentée. La demande de rattachement Cloud exige aussi un accord distinct de l’organisation locale.
3. Si la réponse est perdue, une référence seule ne suffit pas : exiger une preuve fraîche liée à la demande, à la clé initiale et au service destinataire. Une demande expirée ou non vérifiable doit être reprise par un intervenant habilité. Ne jamais réafficher le code d’origine.
4. Une fois inscrit, l’agent s’authentifie par mTLS. L’Edge contrôle le certificat et le statut applicatif courant. L’identité Cloud de l’Edge est différente des identités de ses agents. La terminaison TLS transmet une identité fiable uniquement au travers de la frontière interne contrôlée.
5. Proposer des certificats machine de 120 jours avec renouvellement dès 45 jours avant échéance et alerte avant expiration. La durée ne garantit pas la continuité à elle seule : renouveler les agents sur le LAN, rendre disponibles localement l’heure et les informations de révocation nécessaires. Un certificat Cloud expiré bloque uniquement cette synchronisation ; la reprise exige une confiance rétablie explicitement.
6. Après révocation par l’Edge, aucune nouvelle publication n’est acceptée pour cette installation, même sur une connexion déjà ouverte. La révocation Cloud est immédiate côté Cloud mais ne peut être connue instantanément d’un site isolé. Les opérations exigeant une autorisation centrale courante restent indisponibles jusqu’au retour du lien.

## 4. Entreprises, permissions et décisions concurrentes

Refus par défaut. Appliquer l’identité, le droit explicite, la portée entreprise–site–groupe–bien et la durée de délégation au moment réel de l’opération. Le contexte transmis sélectionne une entreprise, il ne donne aucun droit. Contrôler également les listes, compteurs, exports, notifications, caches et processus de traitement. Un gestionnaire ne peut déléguer davantage que ses droits propres. Un téléchargement différé doit être réautorisé.

Dans PostgreSQL, séparer propriétaire de schéma, compte de migration, compte applicatif et traitements. Pour les tables cloisonnées, associer les références à l’organisation, imposer des politiques SQL de périmètre en complément des règles métier et contrôler la remise à zéro du contexte des connexions réutilisées. Prévoir un traitement explicite des objets communs et des traces de plateforme hors entreprise.

**Décisions A et B approuvées.** Une révision monotone protège les modifications de site, groupe et organisation. La transaction compare la version et la modifie en une seule décision. Les invitations Cloud sont à usage unique. Chaque serveur sépare l’idempotence des créations humaines de ses registres de livraison technique. Une répétition ne restitue jamais un secret et ne contourne jamais une révocation. L’onglet Évolutions décrit les changements à intégrer dans la révision finale ; le classeur 2.9 n’est pas encore modifié.

## 5. Données, audit et reprise après sinistre

- SQLite : accès du seul service et des exploitants autorisés. Protéger le volume et les fichiers temporaires ; proposer une protection applicative des charges sensibles avec des clés gérées par Windows. Le format SQLite standard ne garantit pas le chiffrement. Vérifier les données résiduelles dans les journaux locaux et les sauvegardes.
- PostgreSQL : stockage chiffré sur les deux distributions, réseau privé et accès distincts par service. Clés et sauvegardes séparées. Pour les éléments sensibles qui doivent rester protégés au-delà du volume, utiliser un mécanisme de chiffrement applicatif maintenu avec rotation et récupération documentées.
- Cloud : liste explicite de catégories autorisées, réévaluée après une coupure. Par défaut, ni MAC, ni numéros de série, ni noms de personnes, ni journaux bruts. Les données pseudonymisées ne sont pas anonymes. Une réduction du partage entraîne le traitement documenté des éléments déjà en attente.
- Journaliser les opérations sensibles, refus, délégations, états des identités, exports, décisions et restaurations. Conserver date UTC, acteur ou service, périmètre si identifié, cible, résultat et corrélation. Ne pas inscrire de code d’enrôlement, de preuve, de session, de clé ni de document exporté. Restreindre les modifications du journal et conserver des copies indépendantes. Une consultation d’audit est elle-même tracée.
- Prévoir des sauvegardes hors hôte chiffrées et une restauration périodique en isolement. Recontrôler les révocations, suppressions et repères de synchronisation avant toute publication. Si l’état de confiance reste incertain, maintenir l’isolement. L’autonomie Internet de 30 jours ne couvre pas la destruction du serveur ; le cache des agents vise 24 heures de perte du lien local.

## 6. Distribution, licence et assistance

Le lot EXE Windows et les images Linux doivent avoir une provenance vérifiable hors ligne. Contrôler l’intégrité, la signature, la compatibilité et le retour possible avant migration. Séparer la signature de publication de l’identité TLS et des preuves de licence. Prévoir un inventaire des dépendances et de leurs licences ainsi qu’un mécanisme de retrait des versions défectueuses. Aucune compatibilité binaire n’est affirmée avant qualification.

Distinguer l’abonnement Cloud du droit local. Une panne Internet seule n’empêche ni la collecte ni l’export local. Prévoir un renouvellement hors ligne. Proposition commerciale à confirmer : période de continuité de 37 jours si une licence valide au début d’une panne arrive à échéance avant le retour de la liaison. Ne jamais effacer des données à l’échéance.

Aucune opération de commande distante n’est publiée par le pilote. Pour une éventuelle phase ultérieure, une assistance interactive nécessite une demande nominative, une approbation indépendante, une durée bornée, le consentement requis et une trace du résultat ; refus ou retrait interrompent l’autorisation. Une demande centrale d’acquittement d’incident reste une opération métier, pas une commande système.

## 7. Points à fermer avant le gel technique

1. Compléter la description du service d’identité et des parcours Web et WPF : connexion, MFA, déconnexion, récupération, expiration et invalidation des flux. Les 65 opérations existantes ne constituent pas à elles seules une API d’identité complète.
2. Définir les contrats de preuve fraîche et de renouvellement des identités machine à l’aide d’un composant éprouvé. Préciser les règles de rotation et de remise en confiance hors Internet. Les champs de preuve génériques de 2.10 ne suffisent pas pour une implémentation interopérable.
3. Reporter les décisions A et B dans le modèle révisé, puis distinguer les journaux d’entreprise et les opérations de plateforme. Fixer les durées de conservation des preuves d’idempotence et la politique d’expiration commerciale.
4. Exécuter ultérieurement les scénarios de recette du classeur sur les deux distributions et des données de qualification. Les seuls contrôles effectués à ce stade concernent la cohérence des documents. La phase 2.12 nécessite une nouvelle validation explicite.
