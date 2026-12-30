# DTS Monitor · 2.1 — Architecture générale

**Version 0.1 · Architecture générale validée pour poursuivre en phase 2.2**
Référence : cahier des charges de phase 1, révision 3. Document de conception ; aucun système n'a encore été installé ou testé.

## 1. Décision principale

Chaque site qui doit rester autonome possède son propre serveur Edge. Un seul produit serveur est distribué sous deux formes : installateur graphique Windows natif et conteneurs Docker pour Linux. Le Cloud est facultatif. Les agents ne changent pas de destination en cas de panne Internet. Ils ne dépendent jamais du Cloud pour démarrer.

### Diagramme de contexte

```text
ENTREPRISE — réseau du site

Utilisateur → Application graphique Windows 11
                         ↕ canal local contrôlé
                  Service de collecte ── HTTPS/mTLS ──┐
                                                     ↓
Technicien → Console WPF ou navigateur ─── HTTPS → EDGE DU SITE
                                                     │    │
Exploitant → Gestionnaire Windows local (si Windows) ─┘    ├→ Sauvegarde hors hôte
                                                          │
────────────────────── limite du réseau local ──────────────┼────────────
                                                          │ HTTPS sortant
                                                          ↓ facultatif
Administrateur central → Navigateur ── HTTPS ─────────→ CLOUD
                                                          ↑
Autres sites autorisés → Edge de chaque site ───────────────┘
```

Les flèches réseau indiquent qui ouvre la connexion. Les politiques centrales reviennent en réponse aux demandes de l'Edge. Aucun accès entrant depuis Internet vers une agence, aucun accès direct aux bases des autres sites et aucune communication agent–Cloud ne sont nécessaires.

## 2. Composants et responsabilités

```text
POSTE WINDOWS 11                  SERVEUR EDGE — WINDOWS OU LINUX
┌──────────────────────┐          ┌─────────────────────────────────────┐
│ Interface WPF        │          │ Point d'entrée HTTPS                │
│ Service .NET         │          │ ├─ Interface Web locale React       │
│ Collecteurs          │ ───────→ │ ├─ API agents                       │
│ Cache local SQLite   │          │ └─ API techniciens                  │
└──────────────────────┘          │                ↓                    │
                                  │ Modules métier NestJS               │
                                  │ ├─ Identité, parc, droits et audit  │
                                  │ ├─ Mesures, présence et incidents   │
                                  │ └─ Politiques et synchronisation    │
                                  │                ↕                    │
                                  │ PostgreSQL : état, mesures, file    │
                                  │                ↕                    │
                                  │ Traitements différés et reprise     │
                                  └──────────────────┬──────────────────┘
                                                     ↓ facultatif
                                  ┌─────────────────────────────────────┐
                                  │ Cloud : réception, consolidation,   │
                                  │ politiques, Web et base distincte   │
                                  └─────────────────────────────────────┘
```

| Frontière | Responsabilité | Ce qu'elle ne doit pas faire |
|---|---|---|
| Application client WPF | Enrôlement, état du poste, consultation des mesures locales, consentement | Piloter la collecte par sa présence, exposer les données d'autres postes ou détenir la clé privée du service |
| Service agent .NET | Identité locale, collecte et livraison fiable à son Edge | Interpréter un capteur absent comme une valeur normale |
| Console de parc WPF (option C) | Administrer le parc sans navigateur depuis Windows, via la même API que le Web, y compris si le serveur fonctionne sous Linux | Accéder directement à PostgreSQL ou confondre les droits de technicien et d'administrateur de l'hôte |
| Gestionnaire graphique du serveur Windows | Lire l'état des services via Windows, guider la configuration, proposer les opérations d'exploitation autorisées | Devenir indispensable au fonctionnement de l'Edge ou créer un accès parallèle aux données du parc |
| Tableau de bord Web commun | Administrer le parc depuis un navigateur du LAN ; afficher les droits, délais et données indisponibles | Dépendre d'un service externe pour charger l'interface ou décider seul des permissions |
| API Edge | Appliquer les droits et les règles métier ; accepter durablement les observations | Attendre le Cloud pour accepter une mesure locale |
| Tâches de fond | Évaluer les règles, produire les agrégats, notifier et rattraper le retard | Laisser une synchronisation en retard bloquer les alertes locales |
| Cloud | Consolider par organisation, présenter la fraîcheur par site, gérer ses propres délégations et versions de politiques | Présumer qu'une politique a été appliquée avant confirmation locale |

**Organisation du logiciel.** Un monolithe modulaire pour le métier de l'Edge, avec des traitements de fond exécutés séparément. Les interfaces Web et les contrats d'échange sont communs aux distributions. Les intégrations au système d'exploitation, l'installation et la supervision des services sont spécifiques. Une seule version du schéma PostgreSQL et des migrations pour les deux distributions. Aucun composant Windows n'est requis dans les conteneurs Linux.

## 3. Déploiement et périmètre de compatibilité

| Cible | Expérience prévue | Position proposée |
|---|---|---|
| Windows 11 x64, poste supervisé | Installation de l'agent, assistant WPF et service automatique | Cible client principale |
| Windows Server 2022 ou 2025, Expérience utilisateur | Installateur graphique EXE signé, services natifs, gestionnaire local WPF et Web ; sans Docker, WSL ni VM | Cibles Windows de production à qualifier pour chaque édition et licence |
| Windows 11 Pro, hôte Edge | Compatibilité du gestionnaire et de l'installation à étudier séparément du droit d'héberger le service | Cible demandée conservée ; ne pas commercialiser comme hôte de production sans confirmation des droits applicables |
| Linux, hôte Edge | Images Docker versionnées et Compose, volumes persistants, administration Web depuis le LAN | Cible de production à qualifier ; pas de bureau Linux requis |
| Cloud | Infrastructure séparée avec base dédiée, accessible via HTTPS | Option ultérieure ; absence totale possible au pilote |

**Réserve de licence.** Les [conditions Microsoft OEM pour Windows 11](https://www.microsoft.com/content/dam/microsoft/usetm/documents/windows/11/oem-(pre-installed)/Useterms_OEM_Windows_11_French.pdf), sections 2(c) et 2(d), restreignent l'usage comme serveur. La limite de 20 appareils vise des services expressément énumérés et ne constitue pas une autorisation générale pour DTS Monitor. Vérifier les conditions propres au contrat du client, y compris en [licences en volume](https://www.microsoft.com/licensing/terms/en-US/product/WindowsDesktopOperatingSystem/all), avant toute offre. Cette réserve ne concerne pas l'usage normal du poste comme agent. Vérifier également les droits d'accès Windows Server et de redistribution des dépendances avant commercialisation.

**Installation initiale.** Prévoir un lot utilisable hors ligne. Vérifier le stockage, les ports, le certificat et la présence d'une base existante sans la remplacer. Windows installe les services et le gestionnaire ; Linux démarre les conteneurs. Le premier administrateur est créé par une procédure locale à usage unique, sans identifiant par défaut exposé sur le réseau. L'assistant Web finalise l'organisation et le site. La fermeture de l'assistant, du navigateur ou de la session Windows ne doit arrêter aucun service.

## 4. Autorité des données et flux

1. **Enrôlement.** L'assistant valide l'identité TLS de l'Edge. Le code limité au groupe permet une association unique. Le poste garde sa clé privée. L'Edge attribue une identité d'installation distincte de l'identité du bien. Une réinstallation exige un rapprochement explicite pour réutiliser un bien.
2. **Collecte.** L'agent regroupe et date les observations. Il conserve un lot tant que l'Edge ne l'a pas accepté durablement. Le dernier contact et la date de mesure restent distincts. Un lot historique n'est pas une preuve de présence actuelle.
3. **Supervision.** L'Edge conserve les mesures et les affectations, évalue les incidents et actualise les vues locales. Les demandes du navigateur sont contrôlées par organisation, site, groupe et permission. Les tâches de fond appliquent le même périmètre. Les mesures brutes restent locales par défaut.
4. **Synchronisation.** Si le Cloud est activé, l'Edge enregistre chaque événement exportable avec le changement métier. Une file persistante transmet les données autorisées. Le Cloud confirme après enregistrement, déduplique les renvois et signale les lacunes. Une installation purement locale ne remplit pas indéfiniment une file destinée à un Cloud jamais configuré.
5. **Politiques.** Le Cloud possède ses politiques centrales. L'Edge vérifie leur version et leur périmètre puis renvoie le résultat. Les révocations centrales sont différées si le site est coupé ; les droits locaux restent gérés localement. Les opérations nécessitant une validation centrale indisponible sont refusées.

## 5. Autonomie et reprise

| Événement | Effet attendu | Démonstration à prévoir |
|---|---|---|
| Internet coupé 30 jours, LAN et Edge actifs | Supervision, alertes locales, MFA, enrôlement et sauvegardes opérationnels. Cloud marqué périmé | Ouvrir une nouvelle session et enrôler un poste au jour 30 sans dépendance en ligne, y compris pour la licence et les certificats |
| Edge ou lien local inaccessible | Cache agent proposé de 24 h ; pas de nouvelles alertes serveur pour les postes isolés | Reprendre après redémarrage et perte d'accusé sans créer de doublons |
| Interface Windows fermée | Services indépendants de la session | Vérifier collecte et ingestion après fermeture, déconnexion et redémarrage sans ouverture de session |
| Internet rétabli | Priorité aux alertes locales et aux nouveaux événements ; reprise de l'historique en parallèle | Vérifier les séquences, les doublons et les notifications des incidents déjà clos |
| Perte de l'hôte Edge | Restaurer une sauvegarde hors hôte, puis rapprocher les droits, identités et accusés avant reprise | Restauration isolée avec mesure de la perte et du délai ; objectifs distincts de l'autonomie Internet |

**Hypothèse de dimensionnement.** Pour 500 postes produisant un agrégat toutes les 5 minutes, la file reçoit \(500 \times 288 \times 30 = 4\,320\,000\) agrégats pendant la coupure. Prévoir la capacité de 37 jours, hors incidents et autres événements à chiffrer séparément. Ce n'est pas une durée de suppression automatique : ne pas purger un événement exigible non confirmé. Si le Cloud n'est pas encore activé, son historique initial fera l'objet d'un import limité par la politique de partage.

## 6. Orientations retenues pour la conception détaillée

- **A1.** Un Edge autonome par site qui doit fonctionner sans liaison intersites. Le Cloud reste facultatif.
- **A2.** Deux distributions pour le même serveur : Windows natif et Linux Docker. Précision de phase 2.3 : toutes deux accessibles depuis la console de parc Windows native et le tableau de bord Web. Le diagnostic de l'hôte Windows demeure local.
- **A3.** Windows Server 2022/2025 et Linux comme premières cibles de production à qualifier. Maintenir Windows 11 Pro dans l'étude, sous réserve des droits d'hébergement.
- **A4.** Maintenir la séparation entre les 30 jours sans Internet et le cache agent de 24 h en cas d'interruption du lien local. Les volumes et délais proposés restent à tester.

Étape autorisée : phase 2.2, architecture détaillée de l'agent Windows. Les schémas UML complets, contrats API, spécifications de persistance et choix des versions exactes restent dans leurs sous-phases respectives. Aucune autorisation de développement n'est déduite de la revue d'architecture.
