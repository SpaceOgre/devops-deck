<#
.SYNOPSIS
    Measures DevOpsDeck's start-up: --startup-probe with --startup-stages, interleaved across one or more published exes.

.DESCRIPTION
    Runs each exe -Runs times, one run of each per round (so a change in the machine's load falls on all of them alike),
    after one warm-up round that is dropped, and prints per exe the median of each start-up stage (ms from process
    start) and the first frame's median, fastest, slowest and middle half. See docs/agents/platform.md, "Start-up path".

    -Fixtures runs in fixture mode (no network, a fresh temporary data folder each run). Without it the script refuses to
    run and starts nothing, unless -WithMySavedConnection says that a plain run is meant. A plain run is with the
    machine's real saved settings and connection, so it reads the cached snapshots, starts the connection check and
    home's first requests to that organisation, and, with notifications on, writes the toast registration for the exe it
    ran (the app's next ordinary start writes it back). Agents measure in fixture mode.

.EXAMPLE
    pwsh tools/startup/measure.ps1 -Exe publish/win-x64/DevOpsDeck.exe -Fixtures fixtures/default

.EXAMPLE
    pwsh tools/startup/measure.ps1 -Exe publish/main/DevOpsDeck.exe, publish/win-x64/DevOpsDeck.exe -Fixtures fixtures/default -Runs 20
#>
param(
    [Parameter(Mandatory)] [string[]] $Exe,
    [string] $Fixtures,
    [switch] $WithMySavedConnection,
    [int] $Runs = 20,
    [string] $OutDir = (Join-Path ([IO.Path]::GetTempPath()) 'DevOpsDeck-startup')
)

$ErrorActionPreference = 'Stop'

# Before anything else: a plain run sends requests to a real organisation, so leaving -Fixtures out is never enough.
if (-not $Fixtures -and -not $WithMySavedConnection) {
    throw 'Nothing was started. Give -Fixtures fixtures/default, or -WithMySavedConnection to run with the real saved connection of this machine.'
}

if ($Fixtures -and $WithMySavedConnection) {
    throw 'Nothing was started. Give -Fixtures or -WithMySavedConnection, not both.'
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$exes = @($Exe | ForEach-Object { (Resolve-Path $_).Path })
$fixtureFolder = if ($Fixtures) { (Resolve-Path $Fixtures).Path } else { $null }
for ($i = 0; $i -lt $exes.Count; $i++) {
    foreach ($suffix in 'probe', 'stages') {
        $file = Join-Path $OutDir "$i.$suffix.txt"
        if (Test-Path $file) { Remove-Item $file }
    }
}

for ($round = 0; $round -le $Runs; $round++) {
    for ($i = 0; $i -lt $exes.Count; $i++) {
        # Round 0 warms the disk cache and is dropped.
        $prefix = if ($round -eq 0) { Join-Path $OutDir "warm" } else { Join-Path $OutDir $i }
        $arguments = @('--startup-probe', "$prefix.probe.txt", '--startup-stages', "$prefix.stages.txt")
        if ($fixtureFolder) { $arguments += @('--fixtures', $fixtureFolder) }
        $process = Start-Process -FilePath $exes[$i] -ArgumentList $arguments -PassThru -RedirectStandardError (Join-Path $OutDir 'stderr.txt')
        if (-not $process.WaitForExit(30000)) {
            $process.Kill()
            Write-Warning "$($exes[$i]) did not exit within 30 s (round $round)."
        }

        Start-Sleep -Milliseconds 700
    }
}

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $n = $sorted.Count
    if ($n % 2) { $sorted[[int][math]::Floor($n / 2)] } else { ($sorted[$n / 2 - 1] + $sorted[$n / 2]) / 2 }
}

for ($i = 0; $i -lt $exes.Count; $i++) {
    Write-Output ''
    Write-Output "$($exes[$i])$(if ($fixtureFolder) { ' (fixture mode)' } else { ' (plain)' })"
    $stagesFile = Join-Path $OutDir "$i.stages.txt"
    if (Test-Path $stagesFile) {
        $stages = [ordered]@{}
        foreach ($block in ((Get-Content $stagesFile -Raw) -split "--`n" | Where-Object { $_.Trim() })) {
            foreach ($line in ($block -split "`n" | Where-Object { $_ })) {
                $name, $ms = $line -split "`t"
                if (-not $stages.Contains($name)) { $stages[$name] = [System.Collections.Generic.List[double]]::new() }
                $stages[$name].Add([double]$ms)
            }
        }

        $previous = 0
        foreach ($name in $stages.Keys) {
            $median = Get-Median $stages[$name]
            Write-Output ('  {0,-12} {1,5:F0} ms  (+{2:F0})' -f $name, $median, ($median - $previous))
            $previous = $median
        }
    }
    else {
        Write-Output '  (no stages: an exe from before --startup-stages)'
    }

    $probe = @(Get-Content (Join-Path $OutDir "$i.probe.txt") | ForEach-Object { [double](($_ -split ' ')[0]) } | Sort-Object)
    $n = $probe.Count
    Write-Output ('  probe        median {0:F0} ms, fastest {1:F0}, slowest {2:F0}, middle half {3:F0}-{4:F0} (n={5})' -f (Get-Median $probe), $probe[0], $probe[-1], $probe[[int][math]::Floor(($n - 1) * 0.25)], $probe[[int][math]::Ceiling(($n - 1) * 0.75)], $n)
}
