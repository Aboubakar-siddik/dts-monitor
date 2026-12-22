# windows-agent

Installateur MSI de PC Sentinel Agent (WiX Toolset 5, ADR 0010).

Construction : `dotnet build deploy/windows-agent/PcSentinel.Agent.Installer.wixproj -c Release`
Résultat : `deploy/windows-agent/bin/x64/Release/fr-FR/PcSentinel-Agent-<version>-x64.msi`

Le paquet installe le service (compte virtuel `NT SERVICE\PcSentinelAgent`), l'interface, le raccourci du menu Démarrer,
le lancement de l'interface à l'ouverture de session et le dossier de données protégé. Aucun runtime .NET n'est requis.
