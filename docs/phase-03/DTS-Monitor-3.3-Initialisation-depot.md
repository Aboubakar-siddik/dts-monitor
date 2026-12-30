# DTS Monitor · 3.3 — Initialisation du dépôt

**Version 0.1 · Réalisée le 18/12/2026, à valider.** Aucune dépendance n’a été téléchargée et aucun projet applicatif n’a été créé.

## 1. Actions réalisées

| Action | Résultat vérifié |
|---|---|
| Git ajouté au PATH du compte utilisateur | Dossier `AppData\Local\Programs\Git\cmd` ajouté au PATH utilisateur uniquement (14 entrées). Visible dans les nouveaux terminaux après réouverture. |
| Dépôt Git local | Initialisé sur la branche `main` dans le dossier de travail. 67 fichiers prêts pour le premier commit, 3,1 Mo au total. Aucun commit : identité Git non configurée. |
| SDK .NET épinglé | `global.json` sélectionne bien le SDK 10.0.403 (bande 10.0.4xx, correctifs uniquement). |
| Solution .NET | `DtsMonitor.slnx` créée, vide. Les projets seront ajoutés en phase 3.5. |
| Règles communes .NET | Nullabilité, analyse recommandée, style vérifié à la compilation, avertissements bloquants, versions NuGet centralisées (aucun paquet encore retenu). |
| Espaces de travail npm | `package.json` racine déclarant les applications et paquets, Node.js 26 exigé. Aucun `npm install` exécuté. |
| Conventions | `.editorconfig`, `.gitattributes` (fins de ligne), `.gitignore`, modèle de demande de fusion GitHub. |
| Exclusion des secrets | Vérifiée : `.env`, dossier `secrets`, certificats `.pfx`, bases SQLite, `bin` et `node_modules` sont ignorés ; `.env.example` reste versionnable. |
| Arborescence | 21 dossiers créés avec un fichier README décrivant leur rôle. |
| Contrat de référence | Contrat OpenAPI 0.2.0 copié dans `contracts/openapi`, identique à la version de la revue 2.12. |
| Registre des décisions | Cinq décisions acceptées (D1, D2, D3, V1–V3, N1) dans `docs/decisions`. |

Avertissement attendu : Git signale la conversion des fins de ligne de certains documents Markdown. Elle découle du réglage système `core.autocrlf=true` et des règles de `.gitattributes` ; le contenu n’est pas modifié.

## 2. Qualification des outils candidats

Licences relevées sur les dépôts officiels. Une licence permissive n’exempte pas de conserver les mentions de copyright dans l’inventaire des composants tiers livré avec le produit.

| Besoin | Outil | Licence | Statut | Réserve |
|---|---|---|---|---|
| Accès PostgreSQL (Node) | Kysely | MIT | Retenu sous réserve | Prototype en phase 5 : clés composites, partitions, politiques par entreprise |
| Alternative | Drizzle ORM | Apache-2.0 | Écarté pour l’instant | Conservé comme solution de repli |
| Migrations | node-pg-migrate | MIT | Retenu sous réserve | Vérifier l’exécution identique depuis l’EXE Windows et Docker |
| Alternative | dbmate | MIT | Repli | Binaire Go supplémentaire à distribuer |
| Types TypeScript depuis OpenAPI | openapi-typescript | MIT | Retenu sous réserve | Vérifier la génération sur notre contrat 3.1 en phase 3.5 |
| Modèles C# depuis OpenAPI | Kiota ou NSwag | MIT | À tester | Prise en charge d’OpenAPI 3.1 non confirmée. Repli : modèles C# écrits à la main, vérifiés par les tests de contrat |
| MVVM WPF | CommunityToolkit.Mvvm | MIT | Retenu sous réserve | — |
| Tests .NET | xUnit.net | Apache-2.0 | Retenu | — |
| Tests TypeScript | Vitest | MIT | Retenu | — |
| Installateur EXE | Inno Setup 6 | Licence Inno Setup | Recommandé | Relire la licence au moment du gel des versions |
| Installateur MSI + EXE | WiX Toolset v6 | MS-RL + frais OSMF | Non recommandé pour l’instant | Frais de maintenance exigés pour les entreprises de plus de 10 000 $ de chiffre d’affaires annuel utilisant les binaires officiels |

**Point d’attention pour la commercialisation :** les entreprises déploient souvent leurs logiciels en masse par stratégie de groupe ou Intune, qui privilégient le format MSI. Le format EXE répond à votre demande ; un paquet MSI de l’agent pourra être étudié en phase 10 pour les déploiements de masse (décision I1).

## 3. Actions à réaliser par le porteur du projet

**A. Configurer votre identité Git** (une seule fois, dans un nouveau terminal) :

```powershell
git config --global user.name "Votre Nom"
git config --global user.email "adresse-associee-a-github@exemple.com"
```

Pour ne pas exposer votre adresse personnelle, GitHub propose une adresse de type `…@users.noreply.github.com` dans les paramètres de messagerie du compte.

**B. Créer le dépôt GitHub privé**

1. Sur github.com, créer un dépôt nommé `dts-monitor`, visibilité **Private**, sans README, sans `.gitignore` et sans licence (ils existent déjà localement).
2. Communiquer l’adresse du dépôt. Le premier commit et l’envoi seront alors réalisés :

```powershell
git commit -m "chore: initialiser la structure du dépôt DTS Monitor"
git remote add origin https://github.com/<compte>/dts-monitor.git
git push -u origin main
```

Lors du premier envoi, le gestionnaire d’identifiants fourni avec Git ouvre le navigateur pour l’authentification GitHub. Aucun mot de passe ni jeton n’est enregistré dans le dépôt.

## 4. Étape suivante : 3.4

| Point | État | Action prévue |
|---|---|---|
| Espace libre sur C: | 14,8 Gio | Atteindre au moins 20 Gio : caches npm et NuGet, image d’installation Kali (avec votre accord) |
| Node.js | 24.19 installé | Installer Node.js 26 LTS |
| Windows | 11 Pro 24H2, hors support | Mise à niveau par Windows Update (décision et exécution par vous) |
| Docker | Moteur arrêté | Démarrage et vérification après libération d’espace |

## 5. Décisions à valider

| Réf. | Décision | Recommandation |
|---|---|---|
| T1 | Outils candidats ci-dessus | Valider les statuts « retenu sous réserve » ; les réserves seront levées par des essais |
| I1 | Installateurs | Inno Setup pour les EXE ; étude d’un MSI pour l’agent en phase 10 |
