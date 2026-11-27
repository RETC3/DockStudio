# Crea l'eseguibile autonomo di DockPost (include .NET: nessuna installazione richiesta).
#   .\scripts\publish-dockpost.ps1                 -> dist\dockpost\win-x64\DockPost.exe
#   .\scripts\publish-dockpost.ps1 -Arm64          -> anche dist\dockpost\win-arm64\DockPost.exe
#   .\scripts\publish-dockpost.ps1 -Zip            -> crea anche dist\DockPost-<versione>-<rid>.zip (versione portatile)
#   .\scripts\publish-dockpost.ps1 -Installer      -> crea anche dist\DockPost-Setup-<versione>.exe (x64 + ARM64, serve Inno Setup 6)
#   .\scripts\publish-dockpost.ps1 -Version 0.2.0  -> usa questa versione invece di quella del .csproj
#
# Aggiornamenti di prova, senza pubblicare nulla:
#   .\scripts\publish-dockpost.ps1 -LocalFeed      -> installer della versione successiva in dist\dockpost-feed\,
#                                                     con il suo latest.json (link file:///)
# La prima volta parte da 0.9.0, poi 0.9.1, 0.9.2... (la 1.0 pubblicata sarà comunque più nuova).
# Le copie installate lo leggono al posto del sito se la variabile DOCKPOST_UPDATE_FEED punta a quel latest.json:
#   [Environment]::SetEnvironmentVariable('DOCKPOST_UPDATE_FEED', 'C:\dev\ScreenLove\dist\dockpost-feed\latest.json', 'User')
param(
    [switch]$Arm64,
    [switch]$Zip,
    [switch]$Installer,
    [switch]$LocalFeed,
    [string]$Version,
    [string]$Notes
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
$project = "$root\src\DockPost\DockPost.csproj"
$feedDir = "$root\dist\dockpost-feed"

# dotnet dal PATH, altrimenti l'installazione per utente
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw "SDK .NET 10 non trovato: installalo da https://dotnet.microsoft.com/download/dotnet/10.0" }

if ($LocalFeed) {
    $Installer = $true
    if (-not $Version) {
        # versione successiva a quella del feed di prova
        $Version = '0.9.0'
        $feed = "$feedDir\latest.json"
        if (Test-Path $feed) {
            $last = [version]((Get-Content $feed -Raw | ConvertFrom-Json).tag_name.TrimStart('v'))
            $Version = "$($last.Major).$($last.Minor).$($last.Build + 1)"
        }
    }
}

if (-not $Version) {
    $Version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versione non valida: '$Version' (formato atteso: 1.2.3)" }

$iscc = $null
if ($Installer) {
    $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
    if (-not $iscc) {
        $iscc = @(
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
        ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if (-not $iscc) { throw "Inno Setup 6 non trovato: installalo da https://jrsoftware.org/isdl.php" }
}

# L'installer contiene entrambi gli exe.
$profiles = @('win-x64')
if ($Arm64 -or $Installer) { $profiles += 'win-arm64' }

foreach ($p in $profiles) {
    Write-Host "== Pubblicazione $p ($Version) ==" -ForegroundColor Cyan
    & $dotnet publish $project "-p:PublishProfile=$p" "-p:Version=$Version" -nologo
    if ($LASTEXITCODE -ne 0) { throw "Pubblicazione $p non riuscita" }

    $exe = Get-Item "$root\dist\dockpost\$p\DockPost.exe"
    Write-Host ("   {0}  ({1:N1} MB)" -f $exe.FullName, ($exe.Length / 1MB))

    if ($Zip) {
        $zipPath = "$root\dist\DockPost-$Version-$p.zip"
        Compress-Archive -Path $exe.FullName -DestinationPath $zipPath -Force
        Write-Host "   $zipPath"
    }
}

if ($Installer) {
    Write-Host "== Installer ==" -ForegroundColor Cyan
    & $iscc /Q "/DAppVersion=$Version" "$root\installer\DockPost.iss"
    if ($LASTEXITCODE -ne 0) { throw "Creazione dell'installer non riuscita" }
    $setup = Get-Item "$root\dist\DockPost-Setup-$Version.exe"
    Write-Host ("   {0}  ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB))
}

if ($LocalFeed) {
    Write-Host "== Feed di prova ==" -ForegroundColor Cyan
    New-Item -ItemType Directory -Force $feedDir | Out-Null
    # restano solo l'ultimo installer e il suo latest.json
    Get-ChildItem $feedDir -Filter 'DockPost-Setup-*.exe' | Remove-Item -Force
    $target = Join-Path $feedDir $setup.Name
    Copy-Item $setup.FullName $target
    $item = Get-Item $target
    $latest = [ordered]@{
        tag_name     = "v$Version"
        name         = "DockPost $Version"
        published_at = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        html_url     = 'https://getdockstudio.it/dockpost/'
        body         = $(if ($Notes) { $Notes } else { "Versione di prova $Version" })
        assets       = @([ordered]@{
            name                 = $item.Name
            size                 = $item.Length
            browser_download_url = ([Uri]$item.FullName).AbsoluteUri
            sha256               = (Get-FileHash $target -Algorithm SHA256).Hash.ToLowerInvariant()
        })
    }
    $utf8 = New-Object Text.UTF8Encoding $false
    [IO.File]::WriteAllText("$feedDir\latest.json", ($latest | ConvertTo-Json -Depth 5), $utf8)
    Write-Host "   $feedDir\latest.json  (DockPost $Version)"
}
