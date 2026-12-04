# KM Portal - verwijderen van Windows. Start via "Verwijderen.bat".
$TaskName = 'KM Portal'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    exit 0
}
Write-Host "KM Portal verwijderen..."
try { Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue } catch {}
Get-Process -Name KMPortal -ErrorAction SilentlyContinue | Stop-Process -Force
try { Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue } catch {}
Get-NetFirewallRule -DisplayName $TaskName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Start-Sleep -Milliseconds 500
Remove-Item -Recurse -Force (Join-Path $env:ProgramFiles 'KMPortal') -ErrorAction SilentlyContinue
Write-Host "Klaar. (Je instellingen staan nog in %APPDATA%\KMPortal - die mag je zelf weggooien.)" -ForegroundColor Green
Read-Host "Druk op Enter om te sluiten"
