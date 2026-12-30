# DTS Monitor · 4.4 — Inventaire matériel et logiciel

**Tâche réalisée et validée le 18/12/2026. Évolution du contrat C1, C2 acceptée et appliquée (contrat 0.3.0, voir `docs/decisions/0007-contrat-0-3-0-inventaire.md`).**

## 1. Architecture

| Couche | Contenu |
|---|---|
| Domaine (`Agent.Domain/Inventory`) | `InventoryItem` normalisé (valeurs génériques des fabricants écartées, longueurs du contrat, adresse matérielle normalisée, attributs complémentaires), `InventorySnapshot` trié de façon stable avec empreinte SHA-256, `InventoryBatch`. Les lots de mesures et d’inventaire partagent désormais la base `LocalBatch`. |
| Application (`Agent.Application/Inventory`) | `InventoryCollector` : sections lues en parallèle, chacune dans un budget de temps ; relevé « complet » seulement si toutes les sections sont lues et qu’aucun élément n’est écarté |
| Infrastructure (`Agent.Infrastructure/Inventory`) | Sections WMI (délai de 15 s par requête), table native des interfaces réseau, registre en vues 64 et 32 bits |

| Section | Source | Contenu |
|---|---|---|
| system | `Win32_OperatingSystem`, `Win32_ComputerSystem`, `Win32_BIOS`, registre | Édition et version complète de Windows, version d’affichage, architecture, date d’installation ; fabricant, modèle, numéro de série, mémoire totale, domaine ou groupe de travail |
| board | `Win32_BaseBoard`, `Win32_BIOS` | Carte mère ; version et date du BIOS/UEFI |
| cpu | `Win32_Processor` | Modèle, fabricant, cœurs, processeurs logiques, fréquence maximale |
| memory | `Win32_PhysicalMemory` | Barrettes : emplacement, fabricant, capacité, référence, fréquence |
| gpu | `Win32_VideoController` | Modèle, fabricant, version du pilote, mémoire vidéo (omise si WMI la sature au-delà de 4 Gio) |
| disk | `Win32_DiskDrive`, `MSFT_PhysicalDisk` | Modèle, micrologiciel, numéro de série, capacité ; type (SSD/HDD), bus, état de santé déclaré par Windows (pas une lecture SMART détaillée) |
| volume | Volumes fixes | Capacité, système de fichiers, nom de volume |
| network | `GetIfTable2` et .NET | Interfaces matérielles et virtuelles présentes : adresse matérielle, adresses IP, passerelles, DNS, état, nature virtuelle |
| software | Registre `Uninstall` (machine) | Nom, éditeur, version, architecture ; composants système, mises à jour et correctifs exclus ; doublons 32/64 bits fusionnés |

## 2. Inventaire réel du poste de développement

Relevé **complet** en 0,2 s, 68 éléments, poste `DESKTOP-8BTDKIB` :

| Élément | Valeur relevée |
|---|---|
| Poste | LENOVO 20QD00L1MX, 15,8 Gio, domaine `dywants.local`, numéro de série lu |
| Système | Windows 11 Professionnel 10.0.26100.9711 (24H2), 64 bits, installé le 24/08/2026 |
| Processeur | Intel Core i7-8565U, 4 cœurs, 8 processeurs logiques, 1 992 MHz |
| Mémoire | 2 barrettes Samsung de 8 Gio, 2 133 MHz |
| Carte mère et BIOS | LENOVO 20QD00L1MX ; BIOS N2HET76W (1.59) du 08/11/2023 |
| Carte graphique | Intel UHD Graphics 620, pilote 30.0.101.1338 |
| Disque | TOSHIBA KSG60ZMV256G, SSD SATA, 238,5 Gio, état normal |
| Volume | C:, NTFS, 237,5 Gio |
| Réseau | Wi-Fi (actif), Ethernet, Ethernet 2, Cellulaire (déconnectés) ; 13 interfaces virtuelles signalées comme telles |
| Logiciels | 41 logiciels installés pour la machine |

## 3. Constats sur le poste réel

| Constat | Décision |
|---|---|
| 16 interfaces « Cellulaire » apparaissaient : traces d’anciens modems USB débranchés, à l’état « non présent » | Les interfaces non présentes sont exclues de l’inventaire (règle testée). La carte cellulaire présente mais déconnectée reste inventoriée |
| Les sections WMI échouent dans un programme .NET 10 lancé en mode fichier | Ce mode active par défaut les réglages de compilation native AOT, qui désactivent COM, dont dépend WMI. **Contrainte retenue : l’agent ne doit pas être publié en compilation native AOT ni avec suppression du code inutilisé**, sauf remplacement de WMI. À vérifier lors de la création de l’installateur |
| Numéros de série des barrettes absents | Valeurs génériques renvoyées par WMI, écartées comme prévu : aucune valeur inventée |

## 4. Écart avec le contrat 0.2.0 : proposition C1 et C2

Le contrat ne permet pas de transmettre plusieurs informations exigées par le cahier des charges : **nom du PC, nombre de cœurs et de threads, fréquence du processeur, passerelle et DNS, type de disque**. L’agent les collecte déjà ; elles restent dans son modèle interne et ne sont pas envoyées.

| Réf. | Proposition | Effet |
|---|---|---|
| C1 | Ajouter au relevé d’inventaire un champ facultatif `hostName` (1 à 63 caractères) | Nom du poste transmis au serveur local |
| C2 | Ajouter à chaque élément un objet facultatif `attributes` : au plus 20 entrées, clés au format `categorie.nom` (exemple : `cpu.cores`), valeurs textuelles de 1 à 120 caractères | Cœurs, threads, fréquence, passerelles, DNS, type de disque, système de fichiers, etc., sans multiplier les champs du contrat |

Conséquences : contrat porté en version **0.3.0** (les schémas fermés refuseraient les nouveaux champs ; aucun serveur n’existe encore, donc aucune incompatibilité réelle) ; exemples C#, tests Ajv et types TypeScript régénérés ; dictionnaire de données : ajout d’une colonne pour le nom d’hôte du relevé (la table des composants possède déjà un champ d’attributs). Aucune modification n’est faite sans accord.

## 5. Tests

Domaine : valeurs génériques écartées, libellé obligatoire, normalisation, adresses, attributs, empreinte indépendante de l’ordre et de la date, sensible aux changements. Application : relevé complet, section en échec, section trop lente, limite de 2 000 éléments, nom de poste illisible. Infrastructure : sélection des logiciels, traduction des codes de stockage, sélection des interfaces, conversion vers le contrat (attributs et nom de poste non transmis), inventaire réel complet et cohérent (mémoire totale ≈ somme des barrettes).

Solution complète : **227 tests réussis**, compilation sans avertissement.

## 6. Limites

Logiciels installés par utilisateur et certaines applications du Microsoft Store non couverts depuis le service ; mémoire vidéo au-delà de 4 Gio non fiable dans WMI ; santé des disques limitée à l’état déclaré par Windows ; services, pilotes et programmes au démarrage (P1) non collectés ; droits sous le compte de service virtuel à vérifier en tâche 4.9.
