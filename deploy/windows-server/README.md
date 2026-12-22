# windows-server

Installateur MSI du serveur local PC Sentinel (WiX Toolset 5, ADR 0012).

Construction (Node 26 et npm accessibles) :
`dotnet build deploy/windows-server/PcSentinel.Server.Installer.wixproj -c Release`
Résultat : `deploy/windows-server/bin/x64/Release/fr-FR/PcSentinel-Server-<version>-x64.msi`

Le paquet installe dans `Program Files\PcSentinel\Server` le service hôte (`Host`, compte virtuel
`NT SERVICE\PcSentinelEdge`, démarrage automatique différé), le gestionnaire (`Manager`, exécuté en administrateur),
Node 26.15.1 vérifié (`node`) et le serveur (`app`). Il crée le dossier de données protégé
`%ProgramData%\PcSentinel\Edge`, la règle du pare-feu (TCP 8443, sous-réseau local) et le raccourci
« PC Sentinel - Serveur ». Le service n'est démarré qu'après l'assistant du gestionnaire.
