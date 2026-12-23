# PC Sentinel · 4.11 partie 2 — Conception : écrans Performances et Paramètres

**Validée le 23/12/2026 ; réalisation : `PC-Sentinel-4.11-Interface-agent-partie-2.md`.** Suite de `PC-Sentinel-4.11-Interface-agent-partie-1.md` (plan 4.0 : écrans Accueil,
Performances, Diagnostic, Paramètres). Aucune fonction non opérationnelle n'est affichée.

## 1. Constat

Les mesures du poste sont écrites, chiffrées, dans la file d'envoi du service ; le canal local ne les expose pas. L'interface
ne peut donc pas les afficher aujourd'hui.

## 2. Décisions à valider

| Réf. | Proposition | Justification |
|---|---|---|
| P1 | Le service garde **en mémoire** la dernière valeur de chaque mesure et l'historique des **60 dernières minutes** (une valeur par minute et par série), rempli par les travaux de mesure. Rien de plus n'est écrit sur disque ; l'historique repart à zéro au redémarrage du service. | Simple, sans nouvelle base locale ; l'historique long relève du serveur (phase 5) |
| P2 | Nouvelle opération du canal local `measurements.get`, **ajoutée au protocole version 1** (rétrocompatible), accessible à **tout utilisateur connecté** comme `status.get` : ces valeurs (processeur, mémoire, réseau, espace libre) ne sont pas confidentielles. | Même règle d'accès que l'état du poste |
| P3 | Écran **Performances** : processeur, mémoire, réseau (par interface), espace libre (par volume), carte graphique et température ; courbes des 60 dernières minutes pour le processeur et la mémoire, dessinées par WPF (aucune bibliothèque tierce). Une mesure absente affiche sa **raison réelle** (« non disponible sur ce poste », « en préparation », « accès refusé »). | Limites des capteurs signalées honnêtement (règle 14) |
| P4 | Écran **Paramètres** en **lecture seule** : serveur, identifiant d'installation, protection de la clé, échéance du certificat, politique de collecte en vigueur (révision, cadences, origine), version du service, dossier de données. Bouton « Changer de serveur ou réenrôler », qui ouvre l'écran Enrôlement existant. La politique ne se modifie pas sur le poste : elle vient du serveur. | Le serveur reste l'autorité ; pas de nouveau chemin de modification |

## 3. Tests prévus

Service : historique borné à 60 minutes, une valeur par minute, dernière valeur et qualité conservées ; opération
`measurements.get` accessible à un utilisateur standard. Interface : modèles de vue (formats, raisons d'absence, courbes),
rendu des deux écrans en images ; essai réel avec le service installé.

## 4. Limites assumées

Historique perdu au redémarrage du service ; pas d'historique au-delà d'une heure sur le poste (consultation longue sur le
serveur, phase 5) ; la température et la charge de la carte graphique dépendent des capteurs exposés par le matériel.
