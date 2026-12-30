<#
.SYNOPSIS
    Crée ou met à jour la base de développement DTS Monitor sur le PostgreSQL installé localement.
.DESCRIPTION
    Demande le mot de passe d'un compte administrateur PostgreSQL de façon masquée, sans l'enregistrer.
    Les mots de passe des comptes DTS Monitor sont lus dans le fichier .env (non versionné).
#>
[CmdletBinding()]
param(
    [string] $AdminUser = 'postgres',
    [string] $HostName = '127.0.0.1',
    [int] $Port = 5432
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$envFile = Join-Path $repositoryRoot '.env'
$sqlFile = Join-Path $PSScriptRoot 'sql\create-dev-database.sql'
$statusFile = Join-Path $env:TEMP 'dts-monitor-init-local-db.status'
Remove-Item -LiteralPath $statusFile -ErrorAction SilentlyContinue

function Read-DotEnv([string] $Path) {
    $values = @{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ($line -match '^\s*([A-Z0-9_]+)\s*=\s*(.*)\s*$') { $values[$Matches[1]] = $Matches[2] }
    }
    return $values
}

$psql = Get-Command psql.exe -ErrorAction SilentlyContinue
if (-not $psql) { throw 'psql.exe introuvable.' }
if (-not (Test-Path -LiteralPath $envFile)) { throw "Fichier .env introuvable : $envFile" }
$settings = Read-DotEnv $envFile

Write-Host ''
Write-Host 'DTS Monitor - création de la base de développement locale' -ForegroundColor Cyan
Write-Host "Serveur : ${HostName}:$Port   Compte administrateur : $AdminUser"
Write-Host 'Le mot de passe saisi n''est ni affiché ni enregistré.'
$securePassword = Read-Host -Prompt "Mot de passe PostgreSQL de '$AdminUser'" -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    $env:DTS_MONITOR_DB_OWNER_PASSWORD = $settings['DTS_MONITOR_DB_OWNER_PASSWORD']
    $env:DTS_MONITOR_DB_APP_PASSWORD = $settings['DTS_MONITOR_DB_APP_PASSWORD']
    & $psql.Source --no-psqlrc --host $HostName --port $Port --username $AdminUser --dbname postgres --file $sqlFile
    $code = $LASTEXITCODE
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    Remove-Item Env:PGPASSWORD, Env:DTS_MONITOR_DB_OWNER_PASSWORD, Env:DTS_MONITOR_DB_APP_PASSWORD -ErrorAction SilentlyContinue
}

Set-Content -LiteralPath $statusFile -Value $code
if ($code -eq 0) {
    Write-Host 'Terminé : la base dts_monitor_dev est prête. Vous pouvez fermer cette fenêtre.' -ForegroundColor Green
} else {
    Write-Host "Échec (code $code). Vérifiez le mot de passe puis relancez ce script." -ForegroundColor Red
}
