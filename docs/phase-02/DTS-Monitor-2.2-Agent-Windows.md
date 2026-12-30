# DTS Monitor · 2.2 — Architecture détaillée de l’agent Windows

**Version 0.1 · Conception validée pour poursuivre en phase 2.3**
Périmètre : Windows 11 x64 maintenu, PC autorisés, agent à interface graphique. Références : phase 1, révision 3 ; phase 2.1, orientations A1 à A4. Ce document spécifie un comportement attendu. Aucun composant n’est livré ni testé.

## 1. Décision centrale : un service par machine, une interface par session

Le service est le seul propriétaire de la collecte, de l’identité de l’installation, des échanges avec l’Edge et du cache. L’application de bureau WPF affiche son état. Fermer la fenêtre, changer d’utilisateur ou redémarrer sans ouvrir de session ne doit pas interrompre la supervision. Deux sessions Windows ne doivent jamais produire deux séries de mesures.

```text
Session utilisateur                  Machine Windows 11
┌───────────────────────┐            ┌─────────────────────────────────┐
│ Interface WPF         │            │ Service .NET 10                 │
│ Assistant et état     │◄──────────►│ Accès local et autorisations    │
│ Mesures et diagnostic │ canal local│ Planificateur et collecteurs    │
└───────────────────────┘            │ Validation, qualité, horodatage │
                                     │ File durable et expédition     │
                                     └──────┬──────────┬──────────┬────┘
                                            │          │          │
                                         SQLite   Identité OS    HTTPS
                                                                  │
                                                           Edge du site
```

Aucune liaison directe vers le Cloud, aucun port réseau entrant requis sur l’agent. Le pilote supervise en lecture seule ; il n’embarque ni exécution de commandes, ni bureau distant, ni transfert de fichiers.

### Organisation logique et dépendances

| Bloc | Responsabilité et limite |
|---|---|
| Domaine | Définir observation, qualité, identité, politique et transitions d’état. Ne dépend ni de Windows, ni de SQLite, ni de WPF. |
| Application | Orchestrer enrôlement, collecte, conservation, transmission et reprise. Dépend de contrats abstraits pour l’heure, les collecteurs, la persistance, l’identité et le réseau. |
| Adaptateurs Windows | Accéder aux API système, WMI/CIM et compteurs avec les droits minimums. Signaler les limites du matériel et les erreurs par source. |
| Adaptateurs de stockage et transport | File SQLite, clés protégées par Windows, client HTTPS. Distinguer refus, réponse temporaire et confirmation durable. |
| Hôte du service | Démarrage automatique, arrêt ordonné, gestion des délais, diagnostic de santé et canal local. Aucun écran en session 0. |
| Présentation WPF | Séparer vues, état des écrans et client du canal local. Ne lit ni la base ni les clés privées et n’interroge pas le matériel indépendamment du service. |

Le découpage est logique. Les projets, dossiers et dépendances exacts seront préparés après validation de la conception.

## 2. Écrans et droits locaux

| Écran | Ce que voit l’utilisateur | Limites et états d’erreur |
|---|---|---|
| Assistant | Adresse ou nom DNS, port, vérification du serveur, code, résumé du rattachement | Réservé au technicien habilité. Aucun code demandé avant validation TLS. Aucun bouton pour ignorer une erreur de certificat. |
| Accueil | Nom du poste, numéro de parc, état du service, état du lien Edge, dernière mesure, dernier envoi confirmé et attente de transmission | Une donnée ancienne est datée. Si le service est arrêté, l’interface le signale au lieu de conclure à une panne réseau. |
| Performances | CPU, RAM, volumes et débits avec unités ; capteurs disponibles selon la politique | Première lecture en attente, mesure périmée, accès refusé et composant non pris en charge ont des libellés différents. |
| Diagnostic | Versions, santé des collecteurs, date du dernier contact, volume et ancienneté de la file, erreur compréhensible et référence de suivi | Pas de code d’enrôlement, clés, jetons ni journaux sensibles. Export expurgé sur autorisation distincte. |
| Paramètres | Préférences d’affichage et de notification, politique appliquée en lecture seule | Changement d’Edge et réenrôlement soumis à habilitation. Aucune action locale permettant de contourner les règles de l’organisation. |

**Canal local proposé :** canal nommé Windows limité à la machine, avec autorisations explicites. Le service contrôle l’identité Windows et la permission à chaque opération. Il ne fait pas confiance à un rôle transmis par l’écran. L’interface vérifie qu’elle parle au service attendu. Un technicien doit aussi disposer de l’autorisation d’enrôlement côté Edge. L’utilisateur standard n’accède qu’aux informations du poste que la politique l’autorise à voir.

**Exemple de présentation, non opérationnel :** « Collecte active · Serveur local injoignable depuis 14 h 06 · Dernière mesure à 14 h 17 · Dernier envoi confirmé à 14 h 05 · 12 lots en attente ». Le nombre de lots n’est pas un nombre d’incidents.

## 3. Cycle de vie et enrôlement

### Première installation

1. L’installateur signé vérifie la plateforme, installe le service et l’interface puis place le poste dans l’état **non enrôlé**. Aucune collecte d’inventaire métier ni publication avant autorisation. Ne pas cloner une installation déjà enrôlée.
2. Le technicien fournit la destination. Le service vérifie la chaîne de confiance, la validité et le nom ou l’IP du certificat Edge. Sans infrastructure existante, l’administrateur doit fournir la confiance initiale par un moyen indépendant vérifié. Le code d’enrôlement ne remplace pas la validation TLS.
3. Le service crée une clé privée locale protégée et une référence de demande persistante. L’interface transmet le code temporaire au service, sans le conserver. L’Edge vérifie sa durée, son périmètre et son usage unique. Durée proposée : 15 minutes.
4. L’Edge associe la demande, l’identité publique, l’installation et un bien nouveau ou rapproché par un responsable. Il attribue le numéro d’inventaire et renvoie l’identité délivrée, le périmètre et la politique initiale. L’agent ne choisit jamais lui-même son organisation.
5. Le service valide et enregistre le rattachement puis ouvre la communication authentifiée mutuellement. L’interface distingue « enrôlé » et « première mesure confirmée ».
6. Si la réponse se perd, le service reprend la même demande auprès de l’Edge avec preuve de possession de la clé. L’Edge ne crée pas un second bien. Si la reprise ne peut être vérifiée, une intervention est requise. Aucun code temporaire n’est stocké en clair pour une nouvelle tentative.

### États indépendants

| Dimension | États principaux | Règle |
|---|---|---|
| Identité | Non enrôlé, demande en cours, actif, renouvellement requis, révoqué, retiré | Une panne réseau ou un certificat expiré n’est pas une révocation. |
| Service | Démarrage, actif, dégradé, arrêté | La défaillance d’un capteur ne doit pas arrêter les autres collecteurs. |
| Liaison | Inconnue, joignable, indisponible, identité du serveur non vérifiée, authentification refusée | Une erreur de confiance interdit l’envoi. Seul un échange valide rétablit la liaison. |
| Livraison | À jour, lots en attente, reprise, quota menacé, stockage indisponible | La liaison peut être rétablie alors que la file n’est pas encore vide. |

**Redémarrage et veille.** Charger la dernière politique valide, rouvrir la file, vérifier l’identité et planifier une nouvelle observation. Après veille, reprendre les compteurs nécessitant deux lectures sans produire de faux pic. Ne pas inventer de valeurs pendant le sommeil ou l’arrêt. Une déconnexion Windows n’est pas une mise hors tension.

**Rotation et révocation.** Renouvellement auprès de l’Edge local avant échéance, sans Cloud ; bascule après validation de la nouvelle identité. Si l’identité expire, suspendre la transmission et signaler la cause. Sur révocation confirmée, l’Edge refuse l’ancienne identité ; le service cesse la collecte métier et isole les lots résiduels selon la politique de conservation. S’il est déconnecté, il ne peut connaître immédiatement une révocation décidée sur l’Edge. Au réenrôlement, aucune transmission automatique des anciens lots à une autre organisation.

**Retrait.** Distinguer réparation, mise à niveau, changement d’Edge et désinstallation. Préserver l’identité et la file lors d’une mise à niveau valide. Pour le retrait définitif, révoquer côté Edge, traiter les données résiduelles selon la règle de conservation et supprimer les secrets locaux. L’historique du bien reste côté serveur.

## 4. Collecte et qualité des données

| Priorité | Domaine et source candidate | Fréquence initiale | Point de contrôle |
|---|---|---|---|
| P0 | Signe de vie émis par le service | 30 s | Léger et distinct des lots historiques. Ne pas rejouer les signes de vie passés. |
| P0 | CPU et mémoire physique, API Windows et compteurs | 60 s | Distinguer charge moyenne sur l’intervalle, capacité et mémoire disponible ; pas de faux zéro à l’initialisation. |
| P0 | Octets reçus et émis par interface locale | 60 s | Calculer sur un intervalle réel. Réinitialiser la référence au changement de carte, à la remise à zéro du compteur ou après veille. |
| P0 | Capacité et espace libre des volumes locaux | 5 min | Distinguer volume logique et disque physique. Une erreur d’accès n’est pas un volume vide. |
| P0 | Windows, matériel, carte mère, BIOS, disques, interfaces et logiciels de base | Après enrôlement, puis 24 h ou changement significatif | Indiquer la couverture, notamment celle des logiciels par utilisateur. Une lecture partielle ne supprime aucun composant antérieur. |
| P1 | Services, pilotes, démarrage et diagnostics autorisés | Selon politique | Pas de collecte continue des processus ou de leurs arguments par défaut. |
| P2 | GPU, températures et santé SMART | Après qualification matérielle | Fournisseur facultatif. Ne pas augmenter les droits du service entier pour accéder à un capteur. |

**Planification.** Répartir les démarrages dans le temps pour éviter les envois simultanés de tout un site. Interdire le chevauchement de deux exécutions d’un même collecteur ; imposer des délais et limiter la concurrence. Une source bloquée passe en état dégradé avec nouvelle tentative espacée. Prévoir une isolation séparée pour les fournisseurs matériels non interruptibles si les tests la rendent nécessaire.

**Observation.** Conserver source, composant, unité, date UTC de mesure, qualité, identité de l’installation, version de format et identifiant unique. L’Edge ajoute sa date de réception. Utiliser une base de temps monotone pour les durées. Une valeur valide égale à zéro reste une donnée ; une valeur absente n’a pas de valeur numérique. Une ancienne valeur affichée conserve son heure de mesure et la mention « dernière valeur connue ».

**Politique.** Le service ne prend en compte qu’une politique autorisée, versionnée, compatible et respectant les bornes de collecte. En cas de refus, conserver la dernière politique valide et exposer l’écart. Les exclusions de confidentialité ont priorité sur une consigne de collecte plus large. Le calcul des incidents et les seuils d’alerte relèvent de l’Edge, pas du client.

## 5. Cache SQLite et reprise

**But : 24 h de perte de liaison entre le PC et l’Edge**, sous le profil de charge retenu, poste allumé et espace disponible. L’autonomie de 30 jours sans Internet concerne le serveur local : si celui-ci reste joignable, l’agent lui livre normalement ses mesures.

- Le service est l’unique propriétaire de l’écriture et des migrations locales. Conserver la configuration non secrète, la dernière politique valide, les lots à transmettre, les métadonnées de reprise et des diagnostics bornés. Pas de duplication de l’historique complet du parc.
- Stocker les clés privées hors de SQLite. Restreindre les fichiers de données, journaux et fichiers temporaires au service et aux administrateurs autorisés. Protéger les contenus sensibles avec une solution de chiffrement à qualifier ; SQLite standard ne fournit pas cette garantie à lui seul.
- Enregistrer durablement un lot avant émission. Sa référence stable, sa séquence et son rattachement sont conservés lors des nouvelles tentatives, y compris après redémarrage. Un lot n’est supprimé de la file active qu’après confirmation durable explicite de l’Edge ou décision de traitement documentée pour un rejet définitif.
- L’Edge confirme les lots individuellement ou par plages sans trou. En cas de confirmation partielle, ne reprendre que les éléments non confirmés. Un lot rejeté pour format incompatible est isolé et signalé sans bloquer le reste. Une réponse perdue entraîne le renvoi du même identifiant, pas la création d’un second événement.
- Sur erreur temporaire, espacer les tentatives avec une variation aléatoire et respecter les délais demandés par l’Edge. Préserver la présence actuelle et partager le débit entre observations récentes et rattrapage. Une indisponibilité de l’Edge ne bloque pas le planificateur local.
- Surveiller l’âge, le volume, le nombre de lots et l’espace disque restant. Prévenir avant saturation ; suspendre d’abord les collectes facultatives si nécessaire. Ne pas effacer silencieusement des éléments non confirmés. Si le stockage est épuisé, afficher l’incapacité de conserver les nouvelles mesures et déclarer les lacunes dès que possible. Un cache illisible ne doit pas être réinitialisé automatiquement sans diagnostic.

**Ordre de grandeur.** Avec un lot de performances de 2 ko par minute, une journée représente \(24 \times 60 = 1\,440\) lots, soit \(1\,440 \times 2\,000 = 2{,}88\,\text{Mo}\) de charge utile décimale. Ce chiffre exclut inventaires, autres événements, index, protection et journaux SQLite. Ce n’est pas le quota à déployer. Le quota sera mesuré sur les profils réels puis dimensionné avec une marge de reprise.

## 6. Contrat attendu du serveur, sans figer les API

La phase 2.3 devra prévoir : reprise d’une demande d’enrôlement, gestion des identités et de la révocation locale, distribution des politiques, signe de vie distinct de l’historique, réception idempotente des lots, accusés partiels, refus explicites et limitation du débit. L’Edge déduit la présence d’un contact actuel authentifié, jamais de la date d’insertion d’un ancien lot. Seuils proposés pour la cadence initiale : retard après 90 secondes, hors ligne après 180 secondes ; réviser les seuils si la cadence change. L’état physique du PC reste inconnu sans autre preuve.

## 7. Recette prévue — aucun test exécuté

| Test | Scénario | Critère de réussite | Référence |
|---|---|---|---|
| T01 | Démarrage sans session, fermeture de WPF puis deux sessions | Un seul service et aucune duplication des observations | F24 |
| T02 | Certificat non valide, code expiré, réponse d’enrôlement perdue | Refus sûr des deux premiers cas ; un seul bien et une seule installation après reprise du troisième | F03 |
| T03 | Première lecture, température absente, inventaire incomplet, collecteur bloqué | Pas de faux zéro, de suppression fictive ni d’arrêt de la collecte restante | F07–F09 |
| T04 | Coupure locale de 24 h avec redémarrage, puis confirmations partielles ou perdues | Tous les lots durables attendus sont rapprochés, sans effet métier en double ; pas de mesure inventée pendant l’arrêt | F04, N05 |
| T05 | Internet coupé 30 jours, LAN fonctionnel | Envois locaux continus ; pas de croissance de la file agent imputable à la panne Internet ; enrôlement et renouvellement locaux possibles | N01, N05 |
| T06 | Veille, réveil, changement d’heure et reprise d’anciens lots | Aucun pic artificiel ni fausse présence, dates de mesure et réception distinctes | F10, N12 |
| T07 | Révocation, réinstallation, changement d’organisation | Ancienne identité refusée ; aucun transfert automatique de données entre entreprises | F04, N06 |
| T08 | Disque presque plein, écriture impossible ou cache corrompu | État dégradé explicite, lacunes déclarées et aucun faux accusé | N05, N09 |
| T09 | Charge normale sur 24 h, interface fermée, puis inventaire et reprise mesurés séparément | Cibles du service : CPU moyen inférieur à 1 % de la capacité totale et mémoire de travail inférieure à 150 Mio en régime normal. Rapporter séparément les pics et le coût de WPF | N04 |
| T10 | Utilisateur standard demandant une modification réservée | Refus du service même si l’écran est contourné ; secret absent des diagnostics | F24, N06 |

Les premiers essais de phase 4 utiliseront un serveur de test identifié comme tel. Les parcours réels, l’autonomie et les objectifs de performance ne seront déclarés validés qu’après essais avec les deux distributions Edge.

## 8. Références et point de décision

- Microsoft : [isolation des services interactifs](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services), [hébergement d’un service .NET](https://learn.microsoft.com/en-us/dotnet/core/extensions/windows-service) et [droits d’accès aux canaux nommés](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights).
- Microsoft : [lecture des compteurs différentiels](https://learn.microsoft.com/fr-fr/dotnet/api/system.diagnostics.performancecounter.nextvalue) et [conditions de prise en charge du chiffrement SQLite](https://learn.microsoft.com/fr-fr/dotnet/standard/data/sqlite/connection-strings).

**Orientations retenues en phase 2.2 :** séparation service et WPF ; canal local à droits contrôlés ; collecte initiale en lecture seule ; cache de 24 h avec reprise confirmée par lot. Les versions exactes des dépendances, le moyen de protection des données au repos, le quota disque et la couverture des capteurs restent à qualifier. Étape autorisée : conception du serveur local en phase 2.3.
