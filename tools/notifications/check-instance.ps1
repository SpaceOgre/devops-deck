<#
.SYNOPSIS
    The real check of the single instance on this machine, with a test identity, never the app's.

.DESCRIPTION
    Runs the published exe's hidden `--instance-check` steps, which always use the identity "DevOpsDeck.InstanceCheck"
    (its own named mutex Local\DevOpsDeck.InstanceCheck and its own named pipe, per session and user), so a running
    DevOpsDeck is never reached and never reaches it. It creates nothing that outlives the processes: the mutex and the
    pipe go when the serving process exits, and the temporary output file is deleted at the end.

    What it checks, and what it prints for each:
      1. serve    a first process claims the identity and listens
      2. claim    a second claim finds it taken
      3. send     "show" and a click's "open kind=…&item=…" arrive intact; a message the app does not accept is refused
                  (the serving process prints nothing for it)
      4. free     once the first process has exited, the identity can be claimed again

.PARAMETER Exe
    The published DevOpsDeck.exe (dotnet publish src/DevOpsDeck.App -c Release -r win-x64).
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
$out = Join-Path ([System.IO.Path]::GetTempPath()) "DevOpsDeckInstanceCheck-$PID.txt"
$failures = 0

function Step([string]$name, [string]$expected, [string[]]$arguments) {
    $text = (& $Exe --instance-check @arguments | Out-String).Trim()
    $ok = $text -eq $expected
    Write-Host ("{0,-8} {1,-12} {2}" -f $name, $text, $(if ($ok) { 'ok' } else { "FAILED (expected $expected)" }))
    if (-not $ok) { $script:failures++ }
}

Write-Host '1. serve'
$server = Start-Process -FilePath $Exe -ArgumentList '--instance-check', 'serve', '6' -RedirectStandardOutput $out -NoNewWindow -PassThru
for ($i = 0; $i -lt 50 -and -not ((Test-Path $out) -and (Get-Content $out -Raw) -match 'serving'); $i++) { Start-Sleep -Milliseconds 100 }

Write-Host '2. claim'
Step 'claim' 'taken' @('claim')

Write-Host '3. send'
Step 'show' 'sent' @('send', 'show')
Step 'open' 'sent' @('send', 'open', 'kind=review-requested&item=pullrequest:4821')
Step 'refused' 'sent' @('send', 'raw', 'DevOpsDeck/1 run calc.exe')

$server.WaitForExit()
$received = @(Get-Content $out | Where-Object { $_ -like 'received*' })
$expected = @('received show', 'received open kind=review-requested&item=pullrequest:4821')
Write-Host ("server   received: {0}" -f ($received -join '; '))
if (($received -join '|') -ne ($expected -join '|')) {
    Write-Host "FAILED: expected $($expected -join '; ')"
    $failures++
}

Write-Host '4. free'
Step 'claim' 'free' @('claim')

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host $(if (Test-Path $out) { "Left behind: $out" } else { 'Nothing is left (the mutex and the pipe went with the processes; the output file is deleted).' })
if ($failures -gt 0) { Write-Host "$failures step(s) failed."; exit 1 }
Write-Host 'All steps passed.'
