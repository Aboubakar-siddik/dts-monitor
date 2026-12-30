# DTS Monitor · Installateur MSI de l’agent

**Réalisé le 21/12/2026, installation réelle vérifiée le 22/12/2026.** Décision : `docs/decisions/0010-feuille-de-route-test-lan.md` (R2 : WiX Toolset 5).

## 1. Contenu du paquet

| Élément | Détail |
|---|---|
| Fichier | `deploy/windows-agent/bin/Release/DtsMonitor-Agent-0.4.11-x64.msi` (77,5 Mio), construit par `dotnet build deploy/windows-agent/DtsMonitor.Agent.Installer.wixproj -c Release` |
| Programmes | `%ProgramFiles%\DtsMonitor\Agent\Service` et `…\Interface`, publiés de façon **autonome** (aucun runtime .NET à installer) dans deux dossiers distincts |
| Service | `DtsMonitorAgent`, compte virtuel `NT SERVICE\DtsMonitorAgent`, démarrage automatique différé, SID de service « unrestricted », redémarrage automatique après incident (60 s, remise à zéro quotidienne), démarré à la fin de l’installation |
| Données | `%ProgramData%\DtsMonitor\Agent` : SYSTEM, Administrateurs et compte du service uniquement, héritage coupé (SDDL vérifié dans le paquet) |
| Journal | Source d’événements « DtsMonitor Agent » (journal Application) |
| Interface | Raccourci « DTS Monitor Agent » dans le menu Démarrer ; lancement réduit près de l’horloge à chaque ouverture de session ; case « Ouvrir DTS Monitor Agent pour enrôler ce poste » en fin d’installation (ouverture sans droits élevés) |
| Assistant | Français, licence de développement et information sur les données collectées ; Windows 11 64 bits exigé ; mise à jour par versions successives (MajorUpgrade) |
| Désinstallation | « Applications installées » : service et programmes supprimés, données locales conservées |

## 2. Vérifications effectuées

- Construction sans avertissement. Validation Windows Installer : quatre faux positifs connus des paquets « par machine » neutralisés et justifiés (ICE38, ICE43, ICE57, ICE60).
- Lecture des tables du MSI : service et compte virtuel, droits du dossier, ordre d’exécution (`sc.exe` après la création du service, avant son démarrage), raccourci, registre.
- **Défaut évité** : publiés dans un même dossier, le service et l’interface se partageaient trois bibliothèques du runtime de versions différentes. Ils sont désormais séparés ; les fichiers du service sont identiques à une publication isolée.
- Les deux programmes du paquet démarrent sans runtime .NET externe ; autodiagnostic complet (TPM, DPAPI, mesures, inventaire).

## 3. Installation réelle sur le poste de développement (22/12/2026)

| Contrôle | Résultat |
|---|---|
| Installation par double-clic | Réussie après correction de la condition « Windows 11 » (Windows Installer annonce les valeurs de Windows 8.1 ; version réelle lue dans le registre) |
| Service | En cours d’exécution sous `NT SERVICE\DtsMonitorAgent`, démarrage automatique **différé**, SID de service `UNRESTRICTED`, redémarrage après incident (60 s, remise à zéro quotidienne), 65 Mio de mémoire |
| Autodiagnostic **sous le compte du service** | Compte, base locale, chiffrement DPAPI, **puce TPM utilisable**, 6 mesures, inventaire complet (70 éléments, dont les disques) |
| Dossier de données | Accès refusé à un utilisateur standard (attendu) |
| Interface | Ouverte en fin d’installation, « Poste non enrôlé » affiché ; raccourci du menu Démarrer et lancement à l’ouverture de session présents |
| Journal Windows | Événements de la source « DtsMonitor Agent » lisibles par un utilisateur standard |

Réserve levée : le fonctionnement sous le compte virtuel (DPAPI, puce TPM, WMI, registre) était à vérifier depuis la tâche 4.6 ; il est confirmé.

## 4. Limites

- Paquet **non signé** : Windows affiche « Éditeur inconnu » lors de la confirmation ; une signature de code est prévue avant diffusion (phase 10).
- Taille liée à la publication autonome (runtime .NET embarqué deux fois).
