# PC Sentinel · 2.4 — Architecture du serveur Cloud

**Version 0.1 · Conception validée pour poursuivre en phase 2.5**  
Références : cahier des charges révision 4, F16, F17, F23 et N01–N08 ; décisions A1–A4 et B1–B4. Document de conception, sans code ni déploiement. Les chiffres sont des hypothèses de qualification.

## 1. Décision structurante : Cloud facultatif, autorité locale conservée

Une entreprise peut acheter et exploiter PC Sentinel localement sans créer de compte Cloud. Si elle active le Cloud, chaque Edge transmet le sous-ensemble autorisé de ses données. Le Cloud consolide les vues, gère les droits centraux et propose des politiques. Il ne reçoit aucune connexion directe des agents et ne commande pas les PC. La console Windows native et le tableau de bord local continuent de fonctionner sur le LAN sans Internet.

```text
Agence A : agents Windows → Edge A ──┐
Agence B : agents Windows → Edge B ──┼── HTTPS sortant / mTLS ──► API de synchronisation
Autre entreprise : agents → Edge C ──┘                                     │
                                                                            ▼
Administrateur → navigateur HTTPS → API utilisateurs ───────► Modules métier Cloud
                                                                  ↕          ↕
                                                          PostgreSQL     Traitements
                                                          du Cloud       différés
```

Les Edge ouvrent les connexions et récupèrent les réponses : accusés, politiques et demandes métier autorisées. Aucun port entrant depuis Internet à ouvrir dans les agences. Les bases locales et Cloud sont indépendantes. Aucune opération locale courante n’attend une réponse du Cloud.

## 2. Hébergement et composants

**Pilote proposé :** VPS Linux dédié au pilote, distribution Docker Compose, domaine maîtrisé et certificat HTTPS. Utiliser des données de qualification, sans données réelles de clients avant approbation de l’hébergement et des conditions de traitement. Un VPS unique est un point de panne : ne pas vendre de haute disponibilité sur cette base.

| Composant | Rôle | Limite |
|---|---|---|
| Entrée HTTPS | Séparer les accès navigateurs des échanges authentifiés des Edge, contenir la charge par entreprise et site | Aucun accès public direct à PostgreSQL |
| Console Web React | Vues multisites, incidents, politiques, rapprochement et états de synchronisation | Le navigateur ne décide pas du périmètre autorisé |
| API NestJS | Comptes, rôles, organisations, licences, rattachements et décisions métier | Aucun accès direct aux bases Edge ni fonction de relais de commandes |
| Réception Edge | Contrôler identité, périmètre, format, séquence et doublons ; confirmer les écritures durables | Ne pas attendre le recalcul complet des rapports avant d’accuser réception |
| Traitements différés | Projections de consultation, agrégats, notifications, purge et rapprochement | Isoler le rattrapage historique des événements actuels |
| PostgreSQL Cloud | Registre de réception, données métier, tâches persistantes, historique autorisé et audit | Partitionnement temporel des séries, unicité des réceptions indépendante des partitions |
| Exploitation | Santé des traitements, sauvegardes chiffrées hors hôte, alertes d’exploitation et restauration | La copie Cloud n’est pas la sauvegarde d’un Edge |

Commencer par un monolithe modulaire et des processus de traitement séparés. Mesurer les temps d’écriture, la profondeur et l’âge des files, les délais de lecture et les coûts par organisation. Si la charge le justifie, isoler la base sur un service privé, augmenter les processus de traitement par périmètre et répliquer les API sans état. Un changement d’infrastructure ne doit pas imposer un nouvel enrôlement des postes.

## 3. Rattachement d’un Edge et séparation des clients

1. L’administrateur de l’entreprise autorise dans le Cloud un site précis et un périmètre de partage. Le Cloud émet une invitation temporaire à usage unique. L’installation locale existe déjà ; l’invitation ne remplace pas l’enrôlement des agents.
2. L’administrateur local valide la destination, l’entreprise, le site et les catégories proposées. L’Edge vérifie le certificat serveur et dispose de sa propre identité de synchronisation, distincte des certificats des agents. La clé privée reste locale.
3. Enregistrer le rattachement confirmé des deux côtés. Une réponse perdue doit permettre de reprendre la même demande sans créer un second site. Un Edge gérant plusieurs entreprises utilise des rattachements, identités de synchronisation, files et autorisations distincts pour chacune.
4. Première publication : état actuel et inventaire limité au périmètre consenti, avec un repère de séquence pour les changements intervenus en parallèle. L’historique antérieur n’est pas envoyé automatiquement. Le registre des événements exportables commence à l’activation.
5. Une rotation de clé conserve le rattachement. Une révocation bloque les prochains échanges dans le Cloud, sans arrêter la supervision locale. Une identité expirée pendant la coupure nécessite une reprise de confiance autorisée ; aucun contournement du contrôle TLS.

**Isolation.** Déduire l’entreprise et les sites accessibles de l’identité authentifiée et des rattachements enregistrés. Ne pas accepter le périmètre indiqué dans un lot comme preuve d’autorisation. Appliquer les permissions dans l’API, les tâches, les requêtes PostgreSQL, les vues, les exports, les liens de téléchargement, les caches et les notifications. Prévoir des politiques SQL de séparation avec rôles non propriétaires. Ne jamais partager un contexte d’entreprise entre requêtes réutilisant une connexion.

| Acteur | Accès par défaut |
|---|---|
| Exploitant de plateforme | Santé technique, capacité et contrats ; pas de consultation automatique des fiches des clients |
| Administrateur d’entreprise | Ses sites, partages, délégations et politiques autorisées ; MFA obligatoire |
| Technicien multisite | Sites explicitement délégués, contexte d’entreprise visible, demandes d’intervention métier traçables |
| Lecteur ou auditeur | Indicateurs ou traces autorisés ; export distinct de la lecture |
| Identité Edge | Publier son périmètre et récupérer ses propres demandes et confirmations, sans privilège utilisateur |

Les comptes des techniciens locaux restent indépendants. Une session Cloud ne donne aucun droit implicite sur le LAN. Une assistance fournisseur nécessiterait une délégation distincte, limitée dans le temps et auditée.

## 4. Données et autorité des modifications

| Objet | Autorité | Partage proposé par défaut |
|---|---|---|
| Bien, affectation et état observé | Edge | Identifiant pseudonymisé propre à l’entreprise, site, groupe autorisé, état et date de mesure. Pas de nom d’utilisateur ni de nom Windows libre. |
| Mesures | Edge | Agrégats de cinq minutes avec unité, couverture et qualité. Pas de série brute à la minute. |
| Incident | Edge | Identifiant, catégorie, gravité, état, révision et dates. Texte libre, pièces jointes et commentaires exclus par défaut. |
| Synchronisation | Chaque extrémité pour son observation | Dernier contact, dernier événement confirmé, retard, lacunes et version de politique appliquée |
| Politique centrale et délégation Cloud | Cloud | Versions autorisées pour le seul périmètre visé, état d’application confirmé par l’Edge |
| Contrat commercial | Émetteur de la licence | Édition, droits, échéances et nombre agrégé de postes si prévu au contrat ; pas d’inventaire nominatif pour la facturation |

**Restent locaux par défaut :** adresses IP et MAC des postes, numéros de série, utilisateurs responsables, logiciels détaillés, processus, journaux Windows bruts et fichiers. Ne pas mettre ces données dans les diagnostics de synchronisation. Distinguer les métadonnées techniques de connexion de l’Edge, susceptibles d’être journalisées pour l’exploitation, des adresses des postes supervisés. La pseudonymisation n’est pas une anonymisation.

**Exemple de conflit.** Un technicien central demande d’attribuer un incident alors que Garoua vient de le clôturer. La demande porte la révision consultée. L’Edge refuse la modification devenue obsolète et renvoie l’état actuel. Le Cloud affiche le refus, pas une attribution fictive. L’heure d’un PC ne départage jamais deux écritures.

**Politiques.** Autoriser uniquement des réglages définis : fréquence de collecte dans des bornes, seuils d’alerte, calendriers et préférences de notification. Pas de contenu exécutable. Distinguer « proposée », « reçue », « appliquée », « refusée » et « expirée ». Une demande d’élargissement du partage nécessite l’accord local. Le site garde sa dernière politique valide hors connexion. Les droits centraux temporaires expirent à l’échéance ; une révocation centrale ne peut être connue instantanément d’un site déconnecté.

## 5. Synchronisation et reprise après 30 jours

**Engagement proposé :** livraison au moins une fois, effet métier unique. Les échanges sont identifiés par rattachement, flux, génération, numéro de séquence et UUID d’événement. Chaque modification versionnée garde aussi sa révision, ses heures de mesure et de réception et sa version de format.

| Étape | Règle de traitement |
|---|---|
| Production locale | Enregistrer le changement et l’événement autorisé dans la même transaction. La file contient les données requises indépendamment de la rétention des mesures sources. |
| Réception Cloud | Valider chaque élément. Enregistrer ensemble son identité, son contenu accepté et la tâche de projection. Accuser réception uniquement après validation durable. Un accusé de réception ne signifie pas encore « visible dans le rapport ». |
| Doublons et erreurs | Même identité et même contenu : reconfirmer sans répétition. Contenu différent : isoler pour rapprochement. Accusés partiels avec trous explicites ; aucun rejet silencieux. Un élément invalide ne bloque pas les autres flux indépendants. |
| Coupure Internet | L’Edge poursuit collecte, gestion, authentification et alertes. Le Cloud conserve la dernière vue datée. Seuls les sites activés alimentent une file. Ne supprimer aucun élément exigible non confirmé pour cause d’ancienneté seule. |
| Retour de liaison | Réauthentifier le rattachement, vérifier les droits de partage actuels, rapprocher les séquences et publier un état actuel distinct des historiques. Répartir le débit entre nouveautés et rattrapage. Une ancienne révision ne remplace jamais une plus récente. |
| Lacune durable ou restauration | Comparer les repères et contrôler les générations. Si le rejeu n’est plus possible, reprendre par un instantané borné et marquer les périodes historiques non récupérables. Ne jamais inventer les mesures manquantes. |

Si un partage a été réduit pendant la coupure, filtrer à nouveau les éléments avant émission. Une exclusion volontaire fait l’objet d’une décision auditée et d’un rapprochement de séquences sans divulgation du contenu. Pour les incidents, traiter l’historique à des fins de consultation, sans renotifier les urgences déjà closes. Définir un seul responsable d’envoi par canal et par règle.

### Cas de référence : agence de Garoua

- **Avant la panne :** la direction consulte les dernières données autorisées du site.
- **Pendant la panne :** la console Windows locale permet au technicien de traiter un incident disque. Le Cloud affiche « Dernière synchronisation : [date] · État actuel inconnu ». Il ne classe pas tous les PC comme arrêtés.
- **Au retour :** le Cloud indique « Connexion rétablie · Historique en rattrapage ». L’incident déjà résolu apparaît dans l’historique, sans notification urgente. Une ancienne demande centrale incompatible avec la résolution est refusée.
- **Fin de reprise :** la vue passe à « À jour » uniquement après rapprochement des flux et actualisation des vues concernées. Un trou non résolu reste visible.

## 6. Tableau de bord central

1. **Vue portefeuille :** organisations accessibles, sites à jour ou en retard, couverture des données, incidents ouverts et disponibilité de la plateforme. Le total des équipements connus est distinct du nombre dont l’état est récent.
2. **Entreprise et site :** dernière réception, dernière mesure, historique complet jusqu’à telle date, retard, volume de la file déclaré lors du dernier contact et politiques effectives. Une file non observée n’est pas affichée comme vide.
3. **Fiche de bien :** référence autorisée, tendances, incidents et lacunes. Afficher « non partagé » plutôt qu’une valeur supposée lorsque le champ reste local.
4. **Incidents :** origine, révision, prise en charge, demandes en attente et résultat confirmé. Filtres par période, site et gravité.
5. **Administration :** rôles, MFA, rattachements, périmètres partagés, licences, rapports et export tracé. Les opérations d’exploitation de l’hôte Windows ne sont pas accessibles depuis le Cloud.

## 7. Dimensionnement de référence

Premier palier : cinq entreprises, deux sites par entreprise et 500 postes par site, soit 5 000 postes. Un enregistrement agrégé par poste toutes les cinq minutes, hors incidents, inventaire initial et tâches internes. Il s’agit d’enregistrements métier, pas de requêtes HTTP : plusieurs enregistrements sont transmis dans un lot.

| Indicateur | Ordre de grandeur |
|---|---:|
| Production de l’ensemble du parc | \(5\,000 \times 288 = 1\,440\,000\) agrégats par jour |
| Régime moyen | \(1\,440\,000 / 86\,400 \approx 16{,}7\) agrégats par seconde |
| Retard de dix sites après 30 jours | \(1\,440\,000 \times 30 = 43\,200\,000\) agrégats en attente sur les Edge |
| Débit moyen pour rattraper en sept jours sans interrompre les nouvelles données | \(16{,}67 + 43\,200\,000 / (7 \times 86\,400) \approx 88{,}1\) agrégats par seconde |
| Historique théorique de 365 jours | \(1\,440\,000 \times 365 = 525\,600\,000\) agrégats |

Une moyenne n’est pas un maximum. Mesurer la taille réelle des événements, des index et journaux, les lectures concurrentes, les pointes synchronisées, les fenêtres de sauvegarde et les reprises partielles. Répartir équitablement le débit par entreprise. Ne pas choisir le VPS sur le seul nombre de PC. Comparer le coût d’un historique de cinq minutes sur douze mois à celui d’une granularité réduite pour les périodes anciennes ; aucun changement de résolution sans validation du propriétaire du projet.

## 8. Licence commerciale, sauvegardes et fin de contrat

**Licence proposée :** dissocier le droit d’usage local de l’option de consolidation Cloud. L’Edge vérifie localement une preuve de licence signée et dispose d’une voie de renouvellement hors ligne. Une simple perte d’Internet ne bloque ni l’authentification, ni la supervision, ni l’export des données pendant les 30 jours requis. Définir avant commercialisation le renouvellement, les dépassements et le cas particulier d’une échéance pendant une coupure. Ne pas désactiver silencieusement la collecte ni supprimer les données.

**Conservation proposée :** agrégats douze mois ; incidents et audit vingt-quatre mois, sous réserve des obligations contractuelles et légales. Pour les sauvegardes Cloud, définir une rétention dédiée. Chiffrer les sauvegardes hors hôte et séparer les clés. Après restauration, réappliquer les révocations et suppressions, vérifier les repères déjà confirmés aux Edge et traiter explicitement les lacunes. Les objectifs locaux de perte maximale d’une heure et de reprise sous quatre heures ne deviennent pas automatiquement des engagements Cloud.

**Fin de contrat :** proposer un export autorisé, arrêter le rattachement, refuser les nouveaux envois, traiter les files restantes selon décision documentée puis purger les copies, projections, exports et sauvegardes selon le calendrier convenu. Une restauration ne doit pas réactiver un ancien contrat. Distinguer la résiliation du Cloud du retrait complet de l’installation locale.

## 9. Recette prévue — aucun essai exécuté

| Réf. | Scénario | Résultat attendu |
|---|---|---|
| C01 | Site jamais rattaché au Cloud | Supervision locale complète et aucune file d’export sans destination |
| C02 | Activation interrompue puis reprise | Un seul rattachement, premier envoi limité aux champs approuvés |
| C03 | Technicien multi-entreprises changeant de contexte | Aucun mélange de recherche, rapport, téléchargement, cache ou notification |
| C04 | Coupure Internet 30 jours | Nouvelle connexion locale possible au dernier jour, collecte maintenue, Cloud daté sans fausse panne de masse |
| C05 | Réponse perdue et lot partiellement accepté | Pas de doublon métier ; les éléments absents ou rejetés restent identifiables |
| C06 | Retour simultané des dix sites | Mesurer débit, équité et délai de reprise ; ne pas sacrifier les données actuelles aux anciens lots |
| C07 | Incident résolu localement et demande centrale dépassée | Refus motivé, historique complet, aucune urgence répétée |
| C08 | Politique expirée ou partage réduit pendant la coupure | Dernière politique valide conservée, aucune donnée nouvellement exclue ne quitte le site |
| C09 | Identité Edge révoquée ou contrat Cloud résilié | Flux central refusé, accès local conforme au contrat distinct, aucune réactivation lors d’une restauration |
| C10 | Sinistre Cloud après accusés déjà transmis | Restauration chronométrée, rapprochement des séquences et déclaration des lacunes irréparables |

## 10. Validation et décisions différées

**Orientations validées pour le passage en 2.5 :** Cloud optionnel ; aucun lien direct PC–Cloud ; partage minimal par défaut ; séparation des entreprises ; politique centrale applicable seulement après confirmation du site ; déduplication et reprise sans fausse urgence.

**Avant hébergement réel :** fixer le pays et les obligations de traitement, le budget, le niveau de disponibilité contractuel, les objectifs de restauration Cloud et les modalités de licence. Aucune location de VPS n’est requise pour poursuivre la conception. Les cas d’utilisation UML relèvent de la phase 2.5, les contrats précis de la phase 2.10 et la revue de sécurité de la phase 2.11.