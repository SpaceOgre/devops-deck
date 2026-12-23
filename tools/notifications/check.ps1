<#
.SYNOPSIS
    The real check of Windows notifications on this machine, with a test identity, never the app's.

.DESCRIPTION
    Runs the published exe's hidden `--toast-check` steps, which always use the check identity
    "DevOpsDeck.NotificationCheck" (its own AppUserModelID and activator CLSID {A4E81B62-5F07-4C3E-B9D1-7E26C0F84A15}),
    so the app's own registration ("DevOpsDeck") is never touched. Toasts are sent silently: straight to the notification
    centre, no popup and no sound. At the end every key and history entry it caused is removed, and the script says
    whether anything is left.

    Run it in a real terminal, not from an agent's sandboxed shell: a sandboxed shell may write HKCU into a private copy
    that Windows' notification platform does not read (Setting then reads 0x80070490 and COM cannot start the activator).

    What it checks, and what it prints for each:
      1. register   the check identity's keys under HKCU (AppUserModelId and CLSID with LocalServer32)
      2. setting    ToastNotifier.Setting for it (expected: Enabled)
      3. show       a toast lands in the notification history with its tag, group and a day's expiry; a second with the
                    same tag replaces it (still one), another tag adds one
      4. warm       a serving instance registers the activator; COM creates it and calls Activate with the arguments
                    intact; arguments the app refuses are refused
      5. cold       with nothing serving, COM starts the exe from LocalServer32 and the click reaches it
      6. unregister history cleared, every key removed, the check's temporary folder deleted

.PARAMETER Exe
    The published DevOpsDeck.exe (dotnet publish src/DevOpsDeck.App -c Release -r win-x64).
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$icon = Join-Path $repo 'tools\app-icon\AppIcon.png'
$folder = Join-Path $env:TEMP 'DevOpsDeckNotificationCheck'
$log = Join-Path $folder 'activations.log'
$appId = 'DevOpsDeck.NotificationCheck'
$clsid = '{A4E81B62-5F07-4C3E-B9D1-7E26C0F84A15}'
$keys = @(
    "HKCU:\Software\Classes\AppUserModelId\$appId",
    "HKCU:\Software\Classes\CLSID\$clsid",
    "HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\$appId",
    "HKCU:\Software\Microsoft\Windows\CurrentVersion\PushNotifications\Backup\$appId"
)

function Step([string]$name) { Write-Output ''; Write-Output "== $name" }

# The exe is a GUI app: its output reaches the console only through a pipe.
function Check([string[]]$arguments) {
    & $Exe --toast-check @arguments 2>&1 | ForEach-Object { "   $_" }
    if ($LASTEXITCODE -ne 0) { Write-Output "   (exit code $LASTEXITCODE)" }
}

function Keys([string]$when) {
    Write-Output "Keys $($when):"
    foreach ($key in $keys) {
        Write-Output ("   {0,-7} {1}" -f $(if (Test-Path $key) { 'present' } else { 'absent' }), $key)
    }
}

function Activations {
    if (Test-Path $log) { Get-Content $log | ForEach-Object { "   $_" } } else { Write-Output '   (no activations.log)' }
}

Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
Keys 'before'

Step '1. register'
Check @('register', $icon)
Keys 'after register'

Step '2. setting'
Check @('setting')

Step '3. show (4821, 4821 again, 4833)'
Check @('show', '4821')
Check @('show', '4821')
Check @('show', '4833')
Check @('setting')
Keys 'after showing'

Step '4. warm: a serving instance receives the click'
$server = Start-Process -FilePath $Exe -ArgumentList '--toast-check', 'serve', '20' -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 3
Check @('probe', 'kind=review-requested&item=pullrequest:4821')
Check @('probe', 'kind=my-run-failed&item=pipelinerun:9117')
Check @('probe', 'kind=review-requested&item=pullrequest:4821&url=https://example.com')
$server.WaitForExit()
Write-Output "   serving instance pid $($server.Id), exit code $($server.ExitCode)"
Activations

Step '5. cold: nothing serving, COM starts the exe'
Remove-Item $log -Force -ErrorAction SilentlyContinue
$running = Get-CimInstance Win32_Process -Filter "Name = 'DevOpsDeck.exe'" | Where-Object { $_.CommandLine -like '*--toast-check serve*' }
Write-Output "   serving instances before: $(@($running).Count)"
Check @('probe', 'kind=work-item-assigned&item=workitem:4150')
Start-Sleep -Seconds 2
Get-CimInstance Win32_Process -Filter "Name = 'DevOpsDeck.exe'" | Where-Object { $_.CommandLine -like '*--toast-check serve*' } |
    ForEach-Object { "   started by COM: pid $($_.ProcessId), command line: $($_.CommandLine)" }
Activations
# The COM-started instance serves for 15 s, then revokes and exits; wait for it before removing its keys.
Get-CimInstance Win32_Process -Filter "Name = 'DevOpsDeck.exe'" | Where-Object { $_.CommandLine -like '*--toast-check serve*' } |
    ForEach-Object { Wait-Process -Id $_.ProcessId -Timeout 30 -ErrorAction SilentlyContinue }

Step '6. unregister'
Check @('unregister')
Check @('history')
Keys 'after unregister'
Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
Write-Output "   temporary folder $folder present: $(Test-Path $folder)"
$left = @($keys | Where-Object { Test-Path $_ })
if ($left.Count -eq 0) { Write-Output ''; Write-Output 'Nothing is left.' } else { Write-Output ''; Write-Output "LEFT: $($left -join ', ')"; exit 1 }
