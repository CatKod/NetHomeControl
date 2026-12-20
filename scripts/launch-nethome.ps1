param(
    [string]$Password = "nethome_secret"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$serverExe = Join-Path $root "src\NetHomeControl.Server\bin\Debug\net8.0\NetHomeControl.Server.exe"
$clientExe = Join-Path $root "src\NetHomeControl.Client\bin\Debug\net8.0-windows\NetHomeControl.Client.exe"

if (-not (Test-Path $serverExe) -or -not (Test-Path $clientExe)) {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
    dotnet build "$root\NetHomeControl.sln" -c Debug | Out-Null
}

$serverRunning = Get-Process -Name "NetHomeControl.Server" -ErrorAction SilentlyContinue
if (-not $serverRunning) {
    Start-Process -FilePath $serverExe -ArgumentList "--password", $Password -WorkingDirectory (Split-Path -Parent $serverExe) -WindowStyle Minimized
    Start-Sleep -Milliseconds 900
}

Start-Process -FilePath $clientExe -WorkingDirectory (Split-Path -Parent $clientExe)
