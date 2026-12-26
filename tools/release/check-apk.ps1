<#
.SYNOPSIS
Checks that an APK is DevOpsDeck's phone app of one version, as it is given to people. It says what is wrong and fails.

.DESCRIPTION
It asks the Android SDK's aapt2 for what Android itself will read: the id, the version and its number, the permissions, the
least Android, the processor, and that nobody can debug it. It needs ANDROID_HOME.

.PARAMETER Apk
The file, signed or not.

.PARAMETER Version
The version without the v.
#>
param(
    [Parameter(Mandatory)][string]$Apk,
    [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'
$id = 'io.github.spaceogre.devopsdeck'
# The last one is AndroidX's own, for this app alone. A new one is a decision (docs/agents/android.md, "The lock and Settings").
$permissions = 'android.permission.INTERNET', 'android.permission.USE_BIOMETRIC', "$id.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION"

$aapt2 = & (Join-Path $PSScriptRoot 'find-android-tool.ps1') aapt2
$badging = @(& $aapt2 dump badging $Apk)
if ($LASTEXITCODE -ne 0) { throw "aapt2 cannot read $Apk." }

$parts = [int[]](($Version -split '-')[0] -split '\.')
$code = [Math]::Max(1, $parts[0] * 1000000 + $parts[1] * 1000 + $parts[2]) # as PhoneVersion.targets has it
$wrong = [Collections.Generic.List[string]]::new()
function Assert-Line([string]$Start, [string]$Expected, [switch]$GoesOn) {
    $found = @($badging.Where({ $_ -clike "$Start*" }))
    $line = $GoesOn ? "$Expected *" : $Expected
    if ($found.Count -ne 1 -or $found[0] -cnotlike $line) { $wrong.Add("expected `"$Expected`", found `"$($found -join '; ')`"") }
}

Assert-Line 'package:' "package: name='$id' versionCode='$code' versionName='$Version'" -GoesOn
Assert-Line 'minSdkVersion:' "minSdkVersion:'35'"
# The whole line: a second processor would stand behind the first, or on a line of its own.
Assert-Line '*native-code:' "native-code: 'arm64-v8a'"
if ($badging -clike 'application-debuggable*') { $wrong.Add('it can be debugged') }
$asked = @($badging.Where({ $_ -cmatch '^uses-permission' }).ForEach({ $_ -creplace "^uses-permission[^:]*: name='([^']*)'.*", '$1' }) | Sort-Object -Unique)
if (Compare-Object $asked $permissions) { $wrong.Add("its permissions are $($asked -join ', ')") }

if ($wrong.Count) { throw "$(Split-Path $Apk -Leaf) is not the app of version ${Version}: $($wrong -join '; ')." }
Write-Host "$(Split-Path $Apk -Leaf): $id, version $Version ($code), $((Get-Item $Apk).Length) bytes, permissions $($asked -join ', ')."
