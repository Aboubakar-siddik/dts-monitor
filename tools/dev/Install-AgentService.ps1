<#
.SYNOPSIS
    Installe (ou met à jour) le service PC Sentinel Agent sur ce poste, pour le développement.

.DESCRIPTION
    À lancer dans une fenêtre PowerShell ouverte « en tant qu'administrateur », depuis la racine du dépôt.
    1. Publie le service (Release, dépendant du runtime .NET 10 déjà installé).
    2. Copie les fichiers dans %ProgramFiles%\PcSentinel\Agent.
    3. Crée ou met à jour le service « PcSentinelAgent » sous le compte virtuel NT SERVICE\PcSentinelAgent,
       démarrage automatique différé, redémarrage automatique après incident.
    4. Crée le dossier de données %ProgramData%\PcSentinel\Agent, réservé à SYSTEM, aux Administrateurs
       et au compte du service (héritage coupé).
    5. Déclare la source du journal d'événements « PcSentinel Agent » et démarre le service.
    Aucune donnée n'est transmise : tant que le poste n'est pas enrôlé, le service ne collecte ni n'envoie rien.
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string] $InstallDirectory = (Join-Path $env:ProgramFiles 'PcSentinel\Agent'),
    [string] $DataDirectory = (Join-Path $env:ProgramData 'PcSentinel\Agent')
)

$ErrorActionPreference = 'Stop'
$serviceName = 'PcSentinelAgent'
$serviceAccount = "NT SERVICE\$serviceName"
$eventSource = 'PcSentinel Agent'
$repositoryRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$project = Join-Path $repositoryRoot 'src\windows\PcSentinel.Agent.Service\PcSentinel.Agent.Service.csproj'
$publishDirectory = Join-Path $repositoryRoot 'artifacts\agent-service'

function Write-Step([string] $Message) { Write-Host "==> $Message" -ForegroundColor Cyan }

Write-Host 'PC Sentinel - installation du service de développement' -ForegroundColor Green

Write-Step 'Vérification du runtime .NET 10'
if (-not (& dotnet --list-runtimes | Select-String '^Microsoft\.NETCore\.App 10\.')) {
    throw 'Le runtime .NET 10 (Microsoft.NETCore.App 10.x) est introuvable.'
}

Write-Step 'Publication du service (Release)'
& dotnet publish $project --configuration Release --runtime win-x64 --self-contained false --output $publishDirectory --nologo
if ($LASTEXITCODE -ne 0) { throw "Échec de la publication (code $LASTEXITCODE)." }

$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') {
    Write-Step 'Arrêt du service en place'
    Stop-Service -Name $serviceName -Force
    (Get-Service -Name $serviceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
}

Write-Step "Copie des fichiers dans $InstallDirectory"
New-Item -ItemType Directory -Force -Path $InstallDirectory | Out-Null
& robocopy.exe $publishDirectory $InstallDirectory /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Échec de la copie (robocopy, code $LASTEXITCODE)." }

$binaryPath = '"' + (Join-Path $InstallDirectory 'PcSentinel.Agent.Service.exe') + '"'
if ($existing) {
    Write-Step 'Mise à jour de la configuration du service'
    & sc.exe config $serviceName binPath= $binaryPath start= delayed-auto obj= $serviceAccount DisplayName= 'PC Sentinel Agent' | Out-Null
} else {
    Write-Step "Création du service sous le compte $serviceAccount"
    & sc.exe create $serviceName binPath= $binaryPath start= delayed-auto obj= $serviceAccount DisplayName= 'PC Sentinel Agent' | Out-Null
}
if ($LASTEXITCODE -ne 0) { throw "Échec de la configuration du service (sc.exe, code $LASTEXITCODE)." }
& sc.exe description $serviceName 'Supervision PC Sentinel : collecte, file durable et envoi au serveur local.' | Out-Null
& sc.exe sidtype $serviceName unrestricted | Out-Null
& sc.exe failure $serviceName reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null

Write-Step "Dossier de données protégé : $DataDirectory"
New-Item -ItemType Directory -Force -Path $DataDirectory | Out-Null
$security = New-Object System.Security.AccessControl.DirectorySecurity
$security.SetAccessRuleProtection($true, $false)
$inheritance = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
foreach ($principal in @(
        (New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')),
        (New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')),
        (New-Object System.Security.Principal.NTAccount($serviceAccount)))) {
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($principal, 'FullControl', $inheritance, 'None', 'Allow')
    $security.AddAccessRule($rule)
}
Set-Acl -LiteralPath $DataDirectory -AclObject $security

Write-Step "Source du journal d'événements : $eventSource"
if (-not [System.Diagnostics.EventLog]::SourceExists($eventSource)) {
    [System.Diagnostics.EventLog]::CreateEventSource($eventSource, 'Application')
}

Write-Step 'Démarrage du service'
Start-Service -Name $serviceName
(Get-Service -Name $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
Start-Sleep -Seconds 20

$service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$serviceName'"
Write-Host ''
Write-Host "Service : $($service.State), compte $($service.StartName), démarrage $($service.StartMode)" -ForegroundColor Green
Write-Host "Derniers événements ($eventSource) :"
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = $eventSource } -MaxEvents 12 -ErrorAction SilentlyContinue |
    Sort-Object TimeCreated |
    ForEach-Object { '{0:HH:mm:ss} [{1}] {2}' -f $_.TimeCreated, $_.LevelDisplayName, ($_.Message -split "`r?`n" | Where-Object { $_ } | Select-Object -Last 1) }
Write-Host ''
Write-Host 'Terminé. Vous pouvez fermer cette fenêtre.' -ForegroundColor Green
