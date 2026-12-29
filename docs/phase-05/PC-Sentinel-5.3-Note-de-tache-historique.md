# PC Sentinel · 5.3 — Note de tâche : historique des mesures

**Date :** 28/12/2026 · **Conception :** `PC-Sentinel-5.3-Plan-phase-5-et-conception-historique.md` · **ADR :** 0013 · **Version :** serveur 0.5.1, puis 0.5.2 (correctif du gestionnaire)

## Réalisé

| Domaine | Contenu |
|---|---|
| Base | Migration `0002_historique_mesures` : `observation` convertie en table partitionnée par jour UTC (mesures existantes conservées), `agregat` partitionnée par mois, `etat_traitement` (repère du calcul) ; dictionnaire 2.12 révisé (93 tables) |
| Partitions | `history/partitions.ts` : création au démarrage puis toutes les heures, de la limite de conservation à J+2 ; suppression des jours sortis de la conservation et des mois d'agrégats au-delà de 12 mois ; rôle propriétaire, verrou consultatif |
| Réception | Mesures plus anciennes que la conservation ou datées de plus d'un jour dans le futur ignorées ; rang d'origine conservé |
| Agrégats | `history/aggregation.ts` : toutes les 5 minutes, heures UTC et jours du fuseau du site touchés par les nouvelles réceptions ; minimum, maximum, somme, valides, attendus (cadence de la politique, 300 s pour l'espace libre) ; révision incrémentée à chaque recalcul (lot tardif) |
| Lecture | `GET /admin/v1/assets/{assetId}/series` (provisoire, administration locale) : brut ≤ 24 h, horaire ≤ 8 jours, journalier au-delà ; pages de 200 points ; point sans mesure valide = pas de moyenne |
| Configuration | Conservation 7 à 30 jours (défaut 30) : `retentionDays` dans `edge-config.json` ou `PC_SENTINEL_EDGE_RETENTION_DAYS` |
| Gestionnaire | Configuration : section « Conservation des mesures » (7, 14, 30 jours) appliquée sans relancer l'assistant ; fiche poste : carte « Historique » (processeur, mémoire utilisée, espace libre, réseau reçu/envoyé ; 1 h, 24 h, 7 j, 30 j ; une courbe par composant, interrompue sur les lacunes) |
| Livrable | `PcSentinel-Server-0.5.1-x64.msi` (paquet Node vérifié, audit des dépendances : 0 vulnérabilité) |

## Tests automatisés

- Vitest : 58 tests (dont 8 nouveaux pour l'historique : migration 0002 sur une base 0001 contenant des mesures, partitions créées et supprimées, conservation réduite à 7 jours, filtrage à la réception, agrégats et lacunes, lot tardif, séries brutes/horaires/journalières, pagination, conformité `SeriesPointPage`, refus).
- .NET : 485 tests, 483 réussis, 2 ignorés (bout en bout sans serveur désigné) ; nouveaux : conservation dans la configuration, client des séries (pagination, dates UTC), modèle de vue « Historique » (coupures, échelle, erreurs), rendu réel de la fiche poste.
- Lint, format, vérification des types : conformes.

## Défauts trouvés et corrigés pendant les tests

- Paramètres SQL sans type dans le calcul des attendus (`numeric / text`) : conversion explicite ajoutée.

## Essai réel (29/12/2026) et correctif 0.5.2

- Mise à jour 0.5.0 → 0.5.1 sur le serveur installé : migration 0002 appliquée, courbes affichées pour PCS-PC-0002 (capture de la fiche).
- Défaut signalé : l'écran Postes se reconstruisait toutes les 5 secondes, ce qui recréait la fiche (retour à « Processeur / 24 heures », liste déroulante refermée, clignotement).
- Correction : liste et fiche mises à jour sur place (sélection, choix de l'historique et saisie en cours conservés) ; courbes relues au plus une fois par minute. Deux tests reproduisent le défaut. Suite complète : .NET 487 (485 réussis, 2 ignorés), Vitest 58.
- `PcSentinel-Server-0.5.2-x64.msi` installé par-dessus la 0.5.1 : choix « Mémoire utilisée / 7 jours » conservé pendant l'actualisation (capture), moyennes horaires du 22/12 au 29/12 affichées avec interruptions aux périodes d'arrêt.
- Mise en veille d'un poste : déconnexion normale (service suspendu par Windows), reprise automatique au réveil confirmée par le porteur du projet ; distinction « En veille » / « Hors ligne » reportée au lot 5.4.

**Lot 5.3 clos le 29/12/2026.**

## Limites et points ouverts

- La courbe sur 30 jours affiche des moyennes journalières (30 points) ; « Personnalisé » n'est pas encore proposé (tableau de bord Web, phase 6).
- Le maximum affiché au-delà de 24 h est la plus haute moyenne horaire ou journalière, pas le pic instantané (non exposé par le contrat).
