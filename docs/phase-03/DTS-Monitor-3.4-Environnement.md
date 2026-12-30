# DTS Monitor · 3.4 — Alignement de l’environnement

**Version 0.1 · Réalisée le 18/12/2026, à valider.**

## 1. Résultats

| Point | Avant | Après | Méthode |
|---|---|---|---|
| Espace libre sur C: | 5,6 Gio | 50,7 Gio | Libéré par le porteur du projet ; aucune suppression par l’assistant |
| Gestionnaire de versions Node | Aucun | fnm 1.39.0 (compte utilisateur) | `winget`, empreinte du paquet vérifiée |
| Node.js du projet | 24.19.0 | 26.15.1 disponible, npm 11.21.3 | `fnm install 26` |
| Node.js par défaut du poste | 24.19.0 | 24.19.0, inchangé | `fnm default system`, pour ne pas affecter les deux autres projets Node détectés |
| Docker | Moteur arrêté | Moteur 29.9.2 linux/amd64 prêt ; 8 processeurs et environ 7,6 Gio de mémoire alloués | Démarrage de Docker Desktop (installation du compte utilisateur) |
| Windows | 11 Pro 24H2, hors support | Inchangé | Mise à jour à réaliser par le porteur du projet |

fnm est distribué sous licence GPL-3.0. Il sert uniquement au poste de développement et n’est pas livré avec DTS Monitor : aucune incidence sur la licence commerciale du produit.

Docker contient déjà 6 conteneurs et 4 images appartenant à d’autres projets. Ils ne seront ni modifiés ni supprimés. Les ressources de DTS Monitor porteront des noms préfixés `dts-monitor`.

## 2. Point ouvert : changement automatique de version de Node

La stratégie d’exécution PowerShell du poste n’est définie à aucun niveau, ce qui revient au mode `Restricted` de Windows : aucun script de profil n’est exécuté. Le changement automatique vers Node 26 à l’entrée du dossier du projet nécessite :

1. d’autoriser les scripts locaux pour le compte utilisateur (`RemoteSigned`, portée `CurrentUser`) ;
2. d’ajouter l’activation de fnm au profil PowerShell.

En attendant cette décision, l’assistant exécute les commandes Node du projet explicitement avec Node 26 (`fnm exec --using=26 …`). Un développeur peut aussi saisir `fnm use` dans un terminal ouvert dans le dossier du projet.

## 3. Étape suivante : 3.5

Création des projets vides (.NET et TypeScript), téléchargement des dépendances retenues, première compilation, essai de génération des modèles depuis le contrat OpenAPI 3.1 et premier pipeline d’intégration continue (préparé localement, activé lors de l’envoi sur GitHub).
