# Crea l'eseguibile autonomo di DockPassword (include .NET: nessuna installazione richiesta).
#   .\scripts\publish-dockpassword.ps1          -> dist\dockpassword\win-x64\DockPassword.exe
#   .\scripts\publish-dockpassword.ps1 -Arm64   -> anche dist\dockpassword\win-arm64\DockPassword.exe
param([switch]$Arm64)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."

# dotnet dal PATH, altrimenti l'installazione per utente
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw "SDK .NET 10 non trovato: installalo da https://dotnet.microsoft.com/download/dotnet/10.0" }

$profiles = @('win-x64')
if ($Arm64) { $profiles += 'win-arm64' }
foreach ($p in $profiles) {
    & $dotnet publish "$root\src\DockPassword\DockPassword.csproj" "-p:PublishProfile=$p" -nologo
    if ($LASTEXITCODE -ne 0) { throw "Pubblicazione $p non riuscita" }
    $exe = Get-Item "$root\dist\dockpassword\$p\DockPassword.exe"
    Write-Host ("   {0}  ({1:N1} MB)" -f $exe.FullName, ($exe.Length / 1MB))
}
