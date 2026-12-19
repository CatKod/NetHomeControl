param(
    [string]$Password = "nethome_secret",
    [switch]$NoSim
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"

Write-Host "Building NetHomeControl solution..." -ForegroundColor Cyan
dotnet build "$root\NetHomeControl.sln" -c Debug

Write-Host "Starting Central Server..." -ForegroundColor Green
Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$root'; `$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'; dotnet run --no-build --project src\NetHomeControl.Server -- --password $Password"

Start-Sleep -Seconds 1

if (-not $NoSim) {
    Write-Host "Starting 4 PC Device Simulators (LIGHT, FAN, AC, OUTLET)..." -ForegroundColor Yellow
    Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$root'; `$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'; dotnet run --no-build --project src\NetHomeControl.DeviceSim -- --all --password $Password"
    Start-Sleep -Seconds 1
}

Write-Host "Starting WinForms Client GUI..." -ForegroundColor Magenta
Start-Process "$root\src\NetHomeControl.Client\bin\Debug\net8.0-windows\NetHomeControl.Client.exe"
