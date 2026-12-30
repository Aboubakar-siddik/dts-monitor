# windows-agent

Installateur MSI de DTS Monitor Agent (WiX Toolset 5, ADR 0010).

Construction : `dotnet build deploy/windows-agent/DtsMonitor.Agent.Installer.wixproj -c Release`
Résultat : `deploy/windows-agent/bin/x64/Release/fr-FR/DtsMonitor-Agent-<version>-x64.msi`

Le paquet installe le service (compte virtuel `NT SERVICE\DtsMonitorAgent`), l'interface, le raccourci du menu Démarrer,
le lancement de l'interface à l'ouverture de session et le dossier de données protégé. Aucun runtime .NET n'est requis.
