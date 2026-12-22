# PC Sentinel · Installateur MSI de l’agent

**Réalisé le 21/12/2026, à valider.** Décision : `docs/decisions/0010-feuille-de-route-test-lan.md` (R2 : WiX Toolset 5).

## 1. Contenu du paquet

| Élément | Détail |
|---|---|
| Fichier | `deploy/windows-agent/bin/Release/PcSentinel-Agent-0.4.11-x64.msi` (77,5 Mio), construit par `dotnet build deploy/windows-agent/PcSentinel.Agent.Installer.wixproj -c Release` |
| Programmes | `%ProgramFiles%\PcSentinel\Agent\Service` et `…\Interface`, publiés de façon **autonome** (aucun runtime .NET à installer) dans deux dossiers distincts |
| Service | `PcSentinelAgent`, compte virtuel `NT SERVICE\PcSentinelAgent`, démarrage automatique différé, SID de service « unrestricted », redémarrage automatique après incident (60 s, remise à zéro quotidienne), démarré à la fin de l’installation |
| Données | `%ProgramData%\PcSentinel\Agent` : SYSTEM, Administrateurs et compte du service uniquement, héritage coupé (SDDL vérifié dans le paquet) |
| Journal | Source d’événements « PcSentinel Agent » (journal Application) |
| Interface | Raccourci « PC Sentinel Agent » dans le menu Démarrer ; lancement réduit près de l’horloge à chaque ouverture de session ; case « Ouvrir PC Sentinel Agent pour enrôler ce poste » en fin d’installation (ouverture sans droits élevés) |
| Assistant | Français, licence de développement et information sur les données collectées ; Windows 11 64 bits exigé ; mise à jour par versions successives (MajorUpgrade) |
| Désinstallation | « Applications installées » : service et programmes supprimés, données locales conservées |

## 2. Vérifications effectuées

- Construction sans avertissement. Validation Windows Installer : quatre faux positifs connus des paquets « par machine » neutralisés et justifiés (ICE38, ICE43, ICE57, ICE60).
- Lecture des tables du MSI : service et compte virtuel, droits du dossier, ordre d’exécution (`sc.exe` après la création du service, avant son démarrage), raccourci, registre.
- **Défaut évité** : publiés dans un même dossier, le service et l’interface se partageaient trois bibliothèques du runtime de versions différentes. Ils sont désormais séparés ; les fichiers du service sont identiques à une publication isolée.
- Les deux programmes du paquet démarrent sans runtime .NET externe ; autodiagnostic complet (TPM, DPAPI, mesures, inventaire).

## 3. À vérifier par l’installation réelle (droits administrateur)

Installation par double-clic, autodiagnostic sous le compte virtuel, interface au démarrage de session, désinstallation propre. Résultats à consigner ici.

## 4. Limites

- Paquet **non signé** : Windows affiche « Éditeur inconnu » lors de la confirmation ; une signature de code est prévue avant diffusion (phase 10).
- Taille liée à la publication autonome (runtime .NET embarqué deux fois).
