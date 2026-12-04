# KM Portal - installatie voor Windows
# Start dit via "Installeren.bat" (dubbelklik). Vraagt 1x om beheerdersrechten.
param([string]$ForUser = "")

$ErrorActionPreference = 'Stop'
$TaskName = 'KM Portal'

function Fail($msg) {
    Write-Host ""
    Write-Host "FOUT: $msg" -ForegroundColor Red
    Read-Host "Druk op Enter om te sluiten"
    exit 1
}

# --- beheerdersrechten (nodig om ook in programma's met adminrechten te werken) ---
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    try {
        Start-Process powershell.exe -Verb RunAs -ArgumentList @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-ForUser', "`"$me`"")
    } catch {
        Fail "Je moet 'Ja' kiezen bij de vraag om beheerdersrechten."
    }
    exit 0
}
if ($ForUser -eq "") { $ForUser = [Security.Principal.WindowsIdentity]::GetCurrent().Name }

Write-Host ""
Write-Host "KM Portal installeren voor gebruiker $ForUser" -ForegroundColor Cyan
Write-Host ""

$src  = Join-Path $PSScriptRoot 'KMPortal.cs'
$dest = Join-Path $env:ProgramFiles 'KMPortal'
$exe  = Join-Path $dest 'KMPortal.exe'
if (-not (Test-Path $src)) { Fail "KMPortal.cs niet gevonden naast dit script. Pak eerst de hele zip uit." }

# --- de .NET compiler die standaard in Windows zit ---
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { Fail ".NET Framework 4 compiler niet gevonden (csc.exe)." }

# --- oude versie stoppen ---
Write-Host "==> Oude versie stoppen (als die draait)..."
try { Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue } catch {}
Get-Process -Name KMPortal -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700

# --- compileren ---
Write-Host "==> KM Portal bouwen..."
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$out = & $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu "/out:$exe" `
        /reference:System.Windows.Forms.dll /reference:System.Drawing.dll $src 2>&1
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $exe)) {
    $out | ForEach-Object { Write-Host $_ }
    Fail "Bouwen mislukt."
}

# --- firewall: toestaan dat de Steam Deck antwoordt bij het automatisch zoeken ---
Write-Host "==> Firewall-regel toevoegen..."
try {
    Get-NetFirewallRule -DisplayName $TaskName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -DisplayName $TaskName -Direction Inbound -Program $exe -Action Allow -Profile Any | Out-Null
} catch { Write-Host "   (firewall-regel overgeslagen: $($_.Exception.Message))" -ForegroundColor Yellow }

# --- automatisch starten bij inloggen, met hoogste rechten, zonder UAC-melding ---
Write-Host "==> Automatisch starten bij inloggen instellen..."
$action    = New-ScheduledTaskAction -Execute $exe
$trigger   = New-ScheduledTaskTrigger -AtLogOn -User $ForUser
$taskUser  = New-ScheduledTaskPrincipal -UserId $ForUser -LogonType Interactive -RunLevel Highest
$settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
               -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) `
               -MultipleInstances IgnoreNew -StartWhenAvailable
$settings.Priority = 4
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $taskUser `
    -Settings $settings -Force | Out-Null

Write-Host "==> KM Portal starten..."
Start-ScheduledTask -TaskName $TaskName

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host "  Klaar! KM Portal draait nu en start voortaan automatisch." -ForegroundColor Green
Write-Host ""
Write-Host "  - Rechtsonder bij de klok staat een rond icoon (klik evt. op ^)."
Write-Host "  - Vul de koppelcode van je Steam Deck in als erom gevraagd wordt."
Write-Host "  - Wisselen tussen PC en Steam Deck: Scroll Lock  (of Ctrl+Alt+S)"
Write-Host "============================================================" -ForegroundColor Green
Write-Host ""
Read-Host "Druk op Enter om te sluiten"
