<#
.SYNOPSIS
    Affiche l'état du service DTS Monitor Agent et ses derniers événements (droits administrateur non requis).
#>
[CmdletBinding()]
param(
    [int] $Events = 25
)

$ErrorActionPreference = 'Stop'
$serviceName = 'DtsMonitorAgent'
$eventSource = 'DtsMonitor Agent'

$service = Get-CimInstance -ClassName Win32_Service -Filter "Name='$serviceName'"
if (-not $service) {
    Write-Host "Service $serviceName non installé." -ForegroundColor Yellow
    return
}

Write-Host "Service    : $($service.State) (démarrage $($service.StartMode), compte $($service.StartName))"
if ($service.ProcessId -gt 0) {
    $process = Get-Process -Id $service.ProcessId -ErrorAction SilentlyContinue
    if ($process) {
        Write-Host ("Processus  : {0}, mémoire {1:N0} Mio, démarré à {2:HH:mm:ss}" -f $process.Id, ($process.WorkingSet64 / 1MB), $process.StartTime)
    }
}

Write-Host ''
Write-Host "Derniers événements ($eventSource) :"
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = $eventSource } -MaxEvents $Events -ErrorAction SilentlyContinue |
    Sort-Object TimeCreated |
    ForEach-Object { '{0:yyyy-MM-dd HH:mm:ss} [{1}] {2}' -f $_.TimeCreated, $_.LevelDisplayName, ($_.Message -replace "`r?`n", ' | ') }
