<#
.SYNOPSIS
Gives the path of a tool of the Android SDK's newest build tools (aapt2, zipalign, apksigner) under ANDROID_HOME.
#>
param([Parameter(Mandatory)][string]$Name)

$ErrorActionPreference = 'Stop'
if (-not $env:ANDROID_HOME) { throw 'ANDROID_HOME is not set: it is the folder of the Android SDK.' }
$newest = Get-ChildItem (Join-Path $env:ANDROID_HOME 'build-tools') -Directory | Where-Object Name -Match '^\d+(\.\d+)+$' | Sort-Object { [version]$_.Name } | Select-Object -Last 1
$ending = if ($IsWindows) { $Name -eq 'apksigner' ? '.bat' : '.exe' } else { '' }
$tool = Join-Path $newest.FullName "$Name$ending"
if (-not (Test-Path $tool)) { throw "There is no $tool." }
$tool
