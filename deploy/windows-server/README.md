# windows-server

Installateur MSI du serveur local DTS Monitor (WiX Toolset 5, ADR 0012).

Construction (Node 26 et npm accessibles) :
`dotnet build deploy/windows-server/DtsMonitor.Server.Installer.wixproj -c Release`
Résultat : `deploy/windows-server/bin/x64/Release/fr-FR/DtsMonitor-Server-<version>-x64.msi`

Le paquet installe dans `Program Files\DtsMonitor\Server` le service hôte (`Host`, compte virtuel
`NT SERVICE\DtsMonitorEdge`, démarrage automatique différé), le gestionnaire (`Manager`, exécuté en administrateur),
Node 26.15.1 vérifié (`node`) et le serveur (`app`). Il crée le dossier de données protégé
`%ProgramData%\DtsMonitor\Edge`, la règle du pare-feu (TCP 8443, sous-réseau local) et le raccourci
« DTS Monitor - Serveur ». Le service n'est démarré qu'après l'assistant du gestionnaire.
