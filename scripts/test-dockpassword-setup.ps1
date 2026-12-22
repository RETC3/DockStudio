# Prova l'installer di DockPassword: installa, apre, reinstalla con l'app aperta, disinstalla.
# Gira nel workflow di rilascio, su un computer di GitHub. NON lanciarlo sul proprio computer: installa e
# disinstalla davvero l'app dell'utente, quindi senza la variabile CI si ferma.
param([Parameter(Mandatory)][string]$Setup)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw "Solo nel workflow di rilascio: qui installerebbe e toglierebbe DockPassword dal tuo computer." }

$setupPath = (Resolve-Path $Setup).Path
$exe = "$env:LOCALAPPDATA\Programs\DockPassword\DockPassword.exe"
$data = "$env:APPDATA\DockPassword"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Check($ok, $what) {
    if (-not $ok) { throw "NON superato: $what" }
    Write-Host "  OK  $what"
}
function Wait-Until($what, [scriptblock]$test) {
    for ($i = 0; $i -lt 60; $i++) { if (& $test) { Write-Host "  OK  $what"; return }; Start-Sleep -Milliseconds 500 }
    throw "NON superato: $what"
}
function Invoke-Setup($path, [string[]]$arguments) {
    $p = Start-Process $path -ArgumentList $arguments -PassThru
    if (-not $p.WaitForExit(180000)) { $p.Kill(); throw "$path non finisce" }
    $p.ExitCode
}
function Test-Open {
    $m = $null
    if (-not [Threading.Mutex]::TryOpenExisting('DockPassword.Running', [ref]$m)) { return $false }
    $m.Dispose(); $true
}
function Get-AutoStart { (Get-ItemProperty $run -ErrorAction SilentlyContinue).DockPassword }

$quiet = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-'
Check ((Invoke-Setup $setupPath $quiet) -eq 0) 'installazione'
Check (Test-Path $exe) 'exe al suo posto'
Check ((Get-AutoStart) -eq "`"$exe`"") 'avvio con Windows acceso, con il percorso giusto'

$first = Start-Process $exe -PassThru
Wait-Until "l'app si apre" { Test-Open }
Start-Sleep 5
Check (-not $first.HasExited) "l'app resta aperta"
New-Item -ItemType Directory -Force $data | Out-Null
Set-Content "$data\prova.txt" 'resta qui'

# Avvio con Windows spento dall'utente: l'aggiornamento non lo deve riaccendere.
Remove-ItemProperty $run -Name DockPassword
Check ((Invoke-Setup $setupPath $quiet) -eq 0) "reinstallazione con l'app aperta"
Check ($first.WaitForExit(5000)) "la copia aperta si e' chiusa da sola"
Check (-not (Get-AutoStart)) 'avvio con Windows rimasto spento'

# Come fa l'app: /UPDATE=1 riapre DockPassword alla fine.
Check ((Invoke-Setup $setupPath ('/SILENT', '/NOCANCEL', '/NORESTART', '/UPDATE=1')) -eq 0) "aggiornamento dall'app"
Wait-Until "dopo l'aggiornamento l'app si riapre" { Test-Open }

Check ((Invoke-Setup "$env:LOCALAPPDATA\Programs\DockPassword\unins000.exe" ('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')) -eq 0) "disinstallazione con l'app aperta"
Wait-Until 'exe tolto' { -not (Test-Path $exe) }
Check (-not (Test-Open)) 'app chiusa'
Check (Test-Path "$data\prova.txt") "la cartella dell'archivio resta"
Write-Host 'Installer: tutte le prove superate.'
