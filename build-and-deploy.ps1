param(
    [string]$SptDir = "C:\SPT",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = "dotnet"
}

$sptRuntime = Join-Path $SptDir "SPT_Runtime"

# 1. Build & Deploy Server Mod
$serverProj = Join-Path $PSScriptRoot "KordBreach.Server"
$serverTarget = Join-Path $sptRuntime "user\mods\KordBreach"

Write-Host "Building KordBreach.Server ($Configuration)..." -ForegroundColor Cyan
& $dotnet build "$serverProj\KordBreach.Server.csproj" -c $Configuration -p:SptRuntimeDir="$sptRuntime"
if ($LASTEXITCODE -ne 0) { throw "Server build failed ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force -Path $serverTarget | Out-Null
Copy-Item -Force "$serverProj\bin\$Configuration\KordBreach.Server.dll" "$serverTarget\KordBreach.Server.dll"
if (-not (Test-Path "$serverTarget\config.json")) {
    Copy-Item -Force "$serverProj\config.json" "$serverTarget\config.json"
}
Write-Host "Deployed Server Mod -> $serverTarget" -ForegroundColor Green

# 2. Build & Deploy Client Plugin
$clientProj = Join-Path $PSScriptRoot "KordBreach.Client"
$clientTarget = Join-Path $SptDir "BepInEx\plugins\KordBreach"

Write-Host "Building KordBreach.Client ($Configuration)..." -ForegroundColor Cyan
& $dotnet build "$clientProj\KordBreach.Client.csproj" -c $Configuration -p:SptDir="$SptDir"
if ($LASTEXITCODE -ne 0) { throw "Client build failed ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force -Path $clientTarget | Out-Null
Copy-Item -Force "$clientProj\bin\$Configuration\KordBreach.Client.dll" "$clientTarget\KordBreach.Client.dll"
Write-Host "Deployed Client Plugin -> $clientTarget" -ForegroundColor Green
