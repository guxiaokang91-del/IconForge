$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
$Dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $Dotnet)) {
    $Dotnet = 'dotnet'
}

Write-Host '=== Building IconForge Shell Extension ===' -ForegroundColor Cyan
& $Dotnet build (Join-Path $Root 'src\IconForge.ShellExt\IconForge.ShellExt.csproj') -c Release

Write-Host '=== Building IconForge HUD App ===' -ForegroundColor Cyan
& $Dotnet build (Join-Path $Root 'src\IconForge.App\IconForge.App.csproj') -c Release

$ExePath = Join-Path $Root 'src\IconForge.App\bin\Release\net10.0-windows\IconForge.exe'
Write-Host "Build succeeded: $ExePath" -ForegroundColor Green

if ($args -notcontains '--no-run') {
    Start-Process $ExePath
}
