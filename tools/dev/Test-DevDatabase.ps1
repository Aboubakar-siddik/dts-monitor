<#
.SYNOPSIS
    Vérifie la base de développement PC Sentinel : connexion des deux comptes et séparation des droits.
#>
[CmdletBinding()]
param(
    [string] $HostName = '127.0.0.1',
    [int] $Port = 5432,
    [string] $Database = 'pc_sentinel_dev'
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$values = @{}
foreach ($line in Get-Content -LiteralPath (Join-Path $repositoryRoot '.env')) {
    if ($line -match '^\s*([A-Z0-9_]+)\s*=\s*(.*)\s*$') { $values[$Matches[1]] = $Matches[2] }
}

function Invoke-Psql([string] $User, [string] $Password, [string] $Sql) {
    # Les refus attendus sont écrits par psql sur la sortie d'erreur : ne pas interrompre le script.
    $ErrorActionPreference = 'Continue'
    $env:PGPASSWORD = $Password
    try {
        $output = & psql.exe --no-psqlrc --host $HostName --port $Port --username $User --dbname $Database --tuples-only --no-align --command $Sql 2>&1
        return [pscustomobject]@{ Code = $LASTEXITCODE; Output = ($output -join ' ').Trim() }
    } finally {
        Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    }
}

$owner = $values['PC_SENTINEL_DB_OWNER_PASSWORD']
$app = $values['PC_SENTINEL_DB_APP_PASSWORD']
$checks = [ordered]@{}

$info = Invoke-Psql 'pc_sentinel_app' $app "SELECT current_user || ' | ' || current_setting('server_version') || ' | ' || pg_encoding_to_char(encoding) || ' | ' || datlocprovider::text || ' ' || coalesce(datlocale, '') FROM pg_database WHERE datname = current_database();"
$checks['Connexion du compte applicatif'] = $info.Code -eq 0
$ownerCheck = Invoke-Psql 'pc_sentinel_owner' $owner "SELECT pg_get_userbyid(datdba) = current_user FROM pg_database WHERE datname = current_database();"
$checks['Propriété de la base par pc_sentinel_owner'] = $ownerCheck.Code -eq 0 -and $ownerCheck.Output -eq 't'
$denied = Invoke-Psql 'pc_sentinel_app' $app 'CREATE TABLE public.verification_interdite (id integer);'
$checks['Création de table refusée au compte applicatif'] = $denied.Code -ne 0 -and $denied.Output -match 'denied|refus'
$flags = Invoke-Psql 'pc_sentinel_app' $app "SELECT rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls FROM pg_roles WHERE rolname = current_user;"
$checks['Aucun privilège étendu pour le compte applicatif'] = $flags.Code -eq 0 -and $flags.Output -eq 'f'

Write-Output "Serveur ${HostName}:$Port — $($info.Output)"
$failed = 0
foreach ($entry in $checks.GetEnumerator()) {
    $state = if ($entry.Value) { 'réussi' } else { $failed++; 'ÉCHEC' }
    Write-Output ('{0,-50} {1}' -f $entry.Key, $state)
}
exit $failed
