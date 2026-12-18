# PC Sentinel · 4.3 — Collecteurs de mesures

**Tâche réalisée le 18/12/2026, à valider.** Décision appliquée : A5 (API Windows et .NET, sans compteurs de performance localisés).

## 1. Architecture

| Couche | Contenu | Testable sans Windows |
|---|---|---|
| Application (`Agent.Application/Collection`) | Calculs : charge CPU entre deux échantillons, mémoire, volumes, débits ; exécution isolée des collecteurs | Oui |
| Infrastructure (`Agent.Infrastructure/Collection`) | Lectures brutes : `GetSystemTimes`, `GlobalMemoryStatusEx`, volumes fixes, `GetIfTable2` | Non (tests sur le poste) |

| Collecteur | Mesures | Comportements garantis |
|---|---|---|
| CPU | `cpu.usage` (%) | Première collecte « en préparation » ; compteurs immobiles ou en recul : nouvelle référence, pas de fausse valeur ; accès refusé ou erreur signalés |
| Mémoire | `memory.used`, `memory.available` (octets) | Lecture incohérente (total nul, disponible > total) signalée en erreur, sans valeur |
| Volumes | `volume.free` par volume fixe | Volume non prêt, refusé ou en erreur signalé ; jamais compté comme vide ; noms limités à 100 caractères |
| Réseau | `network.rx`, `network.tx` par carte (octets/s) | Calcul sur l’horloge monotone ; nouvelle interface, compteur remis à zéro ou durée nulle : « en préparation » ; interface disparue oubliée |
| Exécuteur | — | Budget de 2 s par collecteur ; l’échec de l’un n’empêche pas les autres ; un collecteur bloqué n’est pas relancé tant que l’appel précédent n’est pas terminé |

## 2. Défauts découverts sur le poste réel et corrigés

| Constat | Cause | Correction |
|---|---|---|
| 78 mesures par minute au lieu de 6 ; la circulation Wi-Fi comptée 7 fois | .NET liste aussi les **modules de filtrage** (Npcap, QoS, pare-feu WFP) comme des interfaces | Lecture native `GetIfTable2`, qui indique si une interface est un filtre ou une carte matérielle. Les filtres sont toujours exclus |
| 10 cartes virtuelles sans trafic mesurées (VMware, WSL, Wi-Fi Direct) | Cartes virtuelles actives | Par défaut, seules les cartes matérielles sont mesurées ; option `includeVirtualAdapters` pour les inclure (future règle de politique). Les cartes virtuelles restent prévues dans l’inventaire (4.4) |
| Nom d’interface tronqué à « W » | Le marshaleur .NET convertissait les caractères UTF-16 en ANSI | Lecture directe de la mémoire native ; test de concordance des noms avec .NET ajouté |

Ces défauts n’apparaissaient pas avec des données simulées : ils justifient les tests sur poste réel.

## 3. Mesures réelles sur le poste de développement

Second passage d’une collecte de démonstration (code hors dépôt, supprimé ensuite) :

| Mesure | Composant | Valeur |
|---|---|---|
| Charge CPU | system | 34,83 % |
| Mémoire utilisée / disponible | system | 13,97 Gio / 1,81 Gio |
| Espace libre | C: | 42,24 Gio |
| Débit reçu / émis | Wi-Fi | 13,72 Kio/s / 8,66 Kio/s |

Durée d’une collecte complète : 8 ms. Aucun collecteur en échec.

## 4. Tests

| Projet | Tests |
|---|---|
| `PcSentinel.Agent.Application.Tests` (nouveau) | Calculs avec sources simulées : 75 % de charge sur un intervalle connu, vrai zéro, compteurs incohérents, débits de 1 000 o/s, remise à zéro, interface revenue, collecteur bloqué puis libéré |
| `PcSentinel.Agent.Infrastructure.Tests` | Lectures réelles (catégorie `Windows`) : CPU entre 0 et 100 %, mémoire cohérente, volume système, débits positifs, collecte complète dans le budget, structure native de 1 352 octets, concordance des compteurs et des noms avec .NET, aucun filtre mesuré |

Solution complète : **186 tests réussis**, compilation sans avertissement.

## 5. Limites et points restant à vérifier

- **Droits du compte de service virtuel (A1) :** les API utilisées sont documentées comme accessibles sans droits d’administration, mais la vérification sous le compte `NT SERVICE\PcSentinelAgent` exige l’installation du service (droits administrateur). Elle est reportée à la tâche 4.9.
- La structure native `MIB_IF_ROW2` est vérifiée pour Windows 64 bits ; la plateforme ARM64 n’est pas qualifiée.
- La latence et les pertes réseau (P1), les températures, la charge GPU et la santé SMART (P2) ne sont pas collectées.
