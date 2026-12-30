<#
.SYNOPSIS
    Désinstalle le service DTS Monitor Agent de développement.

.DESCRIPTION
    À lancer en tant qu'administrateur. Arrête et supprime le service et ses fichiers programme.
    Les données (%ProgramData%\DtsMonitor\Agent) sont conservées, sauf avec -RemoveData.
    Les clés de l'agent restent dans le profil du compte du service ; elles ne sont utilisables que par lui.
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string] $InstallDirectory = (Join-Path $env:ProgramFiles 'DtsMonitor\Agent'),
    [string] $DataDirectory = (Join-Path $env:ProgramData 'DtsMonitor\Agent'),
    [switch] $RemoveData
)

$ErrorActionPreference = 'Stop'
$serviceName = 'DtsMonitorAgent'

$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Stopped') {
        Stop-Service -Name $serviceName -Force
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }

    & sc.exe delete $serviceName | Out-Null
    Write-Host "Service $serviceName supprimé."
} else {
    Write-Host "Service $serviceName absent."
}

if (Test-Path -LiteralPath $InstallDirectory) {
    Remove-Item -LiteralPath $InstallDirectory -Recurse -Force
    Write-Host "Fichiers programme supprimés : $InstallDirectory"
}

if ($RemoveData -and (Test-Path -LiteralPath $DataDirectory)) {
    Remove-Item -LiteralPath $DataDirectory -Recurse -Force
    Write-Host "Données supprimées : $DataDirectory"
} elseif (Test-Path -LiteralPath $DataDirectory) {
    Write-Host "Données conservées : $DataDirectory (option -RemoveData pour les supprimer)."
}
