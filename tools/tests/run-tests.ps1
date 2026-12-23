<#
.SYNOPSIS
The full test suite: the fast set, then the window tests (DevOpsDeck.App.UiTests) as several processes side by side. In one
process the window tests all wait for one UI thread, whatever the machine has; each process has its own. Builds the solution
first (not with -NoBuild). See "Which tests to run, and when" in AGENTS.md.

.DESCRIPTION
The parts are the lists of classes in window-test-parts.json; WindowTestPartsTests checks that every class is in exactly one.
The run fails when a test fails, when a process leaves no readable report, and when the window tests' parts together did
not run as many tests as the project has. The counts and the failed tests come from TUnit's JSON report, never from the
console output: that has colour codes in it on GitHub (with CI=true), but not in an agent's session. The last lines of a
failed process's output are printed, since its files on a runner are gone afterwards.

.PARAMETER Part
Only this part of the window tests, as one job of ci.yml runs it.

.EXAMPLE
tools/tests/run-tests.ps1

.EXAMPLE
tools/tests/run-tests.ps1 -Part 2 -NoBuild
#>
param([switch]$FastOnly, [switch]$WindowOnly, [int]$Part, [switch]$NoBuild, [string]$Configuration = 'Debug', [string]$Results)

$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '../..' | Resolve-Path
$parts = Get-Content (Join-Path $PSScriptRoot 'window-test-parts.json') -Raw | ConvertFrom-Json -NoEnumerate
$onePart = $PSBoundParameters.ContainsKey('Part')
if ($FastOnly -and ($WindowOnly -or $onePart)) { throw '-FastOnly runs no window tests: leave out -WindowOnly and -Part.' }
if ($onePart -and ($Part -lt 1 -or $Part -gt $parts.Count)) { throw "There is no part ${Part}: the parts are 1 to $($parts.Count)." }
if (-not $Results) { $Results = Join-Path $root 'artifacts/tests' }

if (-not $NoBuild) {
    dotnet build (Join-Path $root 'DevOpsDeck.slnx') -c $Configuration -nologo -v q
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

function Get-TestApp([string]$Name) {
    $exe = Join-Path $root "tests/$Name/bin/$Configuration/net11.0/$Name$($IsWindows ? '.exe' : '')"
    if (-not (Test-Path $exe)) { throw "Build the solution first: $exe is not there." }
    $exe
}

function Start-Tests([string]$Exe, [string]$Folder, [string]$Filter) {
    $null = New-Item -ItemType Directory -Force $Folder
    Remove-Item (Join-Path $Folder '*.tunit-report.json') # an earlier run's report is never read as this one's
    $log = Join-Path $Folder 'output.log'
    $arguments = @('--no-ansi', '--results-directory', "`"$Folder`"") + ($Filter ? @('--treenode-filter', "`"$Filter`"") : @())
    $process = Start-Process $Exe -PassThru -NoNewWindow -RedirectStandardOutput $log -ArgumentList $arguments
    $null = $process.Handle # kept, or the exit code is lost
    @{ Process = $process; Log = $log; Folder = $Folder }
}

# Waits for a run and says how it went; its number of tests is counted in $script:total.
function Complete-Tests($Run, [string]$Name) {
    $Run.Process.WaitForExit()
    $report = $null
    try {
        $files = @(Get-ChildItem $Run.Folder -Filter '*.tunit-report.json')
        if ($files.Count -ne 1) { throw "there are $($files.Count) reports" }
        $report = Get-Content $files[0] -Raw | ConvertFrom-Json
        if ($report.summary.total -isnot [long]) { throw 'the report has no total' }
        $ran = [int]$report.summary.total
    }
    catch {
        "${Name}: the number of tests could not be read: $_"
        $report = $null
        $ran = 0
    }

    $script:total += $ran
    $broken = $report ? @($report.groups.tests | Where-Object { $_ -and $_.status -notin 'passed', 'skipped' }) : @()
    foreach ($test in $broken) {
        "failed $($test.className).$($test.displayName) ($("$($test.filePath)" -replace '.*[\\/]'):$($test.lineNumber))"
        "$($test.exception.message)" -split '\r?\n' | Select-Object -First 15 | ForEach-Object { "    $_" }
    }

    if ($Run.Process.ExitCode -ne 0 -or -not $report -or $report.summary.failed -gt 0) {
        $script:failed = $true
        "--- the last lines of $Name"
        Get-Content $Run.Log -Tail 40
        '---'
    }

    "${Name}: $ran tests in $([int]($Run.Process.ExitTime - $Run.Process.StartTime).TotalSeconds) s, exit code $($Run.Process.ExitCode) ($($Run.Log))"
}

$total = 0
$failed = $false
$watch = [Diagnostics.Stopwatch]::StartNew()
if (-not $WindowOnly -and -not $onePart) {
    foreach ($project in Get-ChildItem (Join-Path $root 'tests') -Directory -Filter '*.Tests' | Sort-Object Name) {
        Complete-Tests (Start-Tests (Get-TestApp $project.Name) (Join-Path $Results $project.Name)) $project.Name
    }
}

$expected = $null
$runs = @()
if (-not $FastOnly) {
    $window = Get-TestApp 'DevOpsDeck.App.UiTests'
    if (-not $onePart) {
        $listed = (& $window --list-tests json --no-ansi | Out-String | ConvertFrom-Json).tests.Count
        if (-not $listed) { throw 'The window tests could not be listed.' }
        $expected = $total + $listed
    }

    $runs = foreach ($number in $onePart ? $Part : 1..$parts.Count) {
        $filter = "/*/*/($($parts[$number - 1] -join '|'))/*"
        @{ Name = "DevOpsDeck.App.UiTests, part $number"; Run = Start-Tests $window (Join-Path $Results "DevOpsDeck.App.UiTests-$number") $filter }
    }
}

foreach ($run in $runs) { Complete-Tests $run.Run $run.Name }

if ($null -ne $expected -and $total -ne $expected) {
    "$total tests ran, the projects have $expected."
    $failed = $true
}

"$total tests in $([int]$watch.Elapsed.TotalSeconds) s$($failed ? ', FAILED' : ', 0 failed')"
exit ($failed ? 1 : 0)
