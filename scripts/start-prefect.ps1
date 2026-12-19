<#
.SYNOPSIS
    Démarre le serveur Prefect local utilisé pour développer la gateway.

.DESCRIPTION
    Lance "prefect server start" depuis le dossier du projet prefect-server, avec son environnement :
    - PREFECT_HOME = ce dossier (Prefect y lit prefect.toml, profiles.toml et .env) ;
    - environnement virtuel Python .venv de ce dossier activé.
    Équivalent PowerShell de prefect_server_start.sh, dans ce même dossier.

    Le serveur tourne au premier plan : Ctrl+C pour l'arrêter.
    Adresse, port, base de données : voir prefect.toml (et .env) dans le dossier prefect-server.
    La gateway l'attend sur http://127.0.0.1:4200/api (appsettings.Development.json, workspace "local").

.PARAMETER PrefectServerPath
    Dossier du projet prefect-server. Par défaut : le dossier prefect-server voisin du dépôt PrefectGateway.

.EXAMPLE
    .\scripts\start-prefect.ps1

.EXAMPLE
    .\scripts\start-prefect.ps1 -PrefectServerPath D:\dev\prefect-server
#>
param(
    [string] $PrefectServerPath = (Join-Path $PSScriptRoot "..\..\prefect-server")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $PrefectServerPath -PathType Container)) {
    throw "Dossier prefect-server introuvable : $PrefectServerPath. Indiquez-le avec -PrefectServerPath."
}
$serverHome = (Resolve-Path $PrefectServerPath).Path

$activate = Join-Path $serverHome ".venv\Scripts\Activate.ps1"
if (-not (Test-Path $activate)) {
    throw "Environnement virtuel introuvable : $activate. Créez-le dans $serverHome."
}

Write-Host "Prefect : $serverHome" -ForegroundColor Cyan

$env:PREFECT_HOME = $serverHome
Push-Location $serverHome
try {
    . $activate
    prefect server start
}
finally {
    if (Get-Command deactivate -ErrorAction SilentlyContinue) { deactivate }
    Pop-Location
}
