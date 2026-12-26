<#
.SYNOPSIS
Signs the phone app with the project's own key, for a release. release.yml runs it; it uses only what PowerShell 7 and the
runner's Android SDK and Java bring, so that nothing else runs beside the key. See docs/agents/android-release.md.

.DESCRIPTION
It takes DevOpsDeck-<version>-android-unsigned.apk in the folder, checks that it is the app (check-apk.ps1), aligns and signs
it, and leaves DevOpsDeck-<version>-android.apk with its .sha256 file in its place.

The key is a PKCS12 file as base64 in the environment variable ANDROID_SIGNING_KEY, its password is in
ANDROID_SIGNING_PASSWORD. Neither is ever an argument or printed. The key is a file only while it signs, in RUNNER_TEMP (or
the system's temporary folder). Afterwards the certificate is compared with the one Android knows the app by: a file signed
by another key is not left behind, since no phone would take it over the app it has.

.PARAMETER Version
The version without the v, as release.yml has checked it.

.PARAMETER Folder
Where the unsigned file is, and where the signed one is written.

.PARAMETER Certificate
The file with the certificate's SHA-256. The app's own, unless the key is made for one try and thrown away.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Folder,
    [string]$Certificate = (Join-Path $PSScriptRoot 'android-certificate.txt')
)

$ErrorActionPreference = 'Stop'
$secret = $env:ANDROID_SIGNING_KEY
$password = $env:ANDROID_SIGNING_PASSWORD
$env:ANDROID_SIGNING_KEY = $env:ANDROID_SIGNING_PASSWORD = $null
if (-not $secret) { throw 'ANDROID_SIGNING_KEY is empty: there is no key to sign with.' }
if (-not $password) { throw 'ANDROID_SIGNING_PASSWORD is empty: the key cannot be opened.' }

$expected = @((Get-Content $Certificate).Trim() -replace ':' -match '^[0-9A-Fa-f]{64}$')
if ($expected.Count -ne 1) { throw "$Certificate holds no certificate's SHA-256: see docs/agents/android-release.md." }

$zipalign = & (Join-Path $PSScriptRoot 'find-android-tool.ps1') zipalign
$apksigner = & (Join-Path $PSScriptRoot 'find-android-tool.ps1') apksigner
$folderPath = (Resolve-Path $Folder).Path
$name = "DevOpsDeck-$Version-android.apk"
$unsigned = Join-Path $folderPath "DevOpsDeck-$Version-android-unsigned.apk"
$signed = Join-Path $folderPath $name
& (Join-Path $PSScriptRoot 'check-apk.ps1') -Apk $unsigned -Version $Version

$temp = $env:RUNNER_TEMP ? $env:RUNNER_TEMP : [IO.Path]::GetTempPath()
$keyFile = Join-Path $temp 'android-signing.p12'
$aligned = Join-Path $temp 'android-aligned.apk'
$done = $false
try {
    & $zipalign -f -P 16 4 $unsigned $aligned
    if ($LASTEXITCODE -ne 0) { throw 'zipalign failed.' }

    try { $bytes = [Convert]::FromBase64String($secret) } catch { throw 'ANDROID_SIGNING_KEY is not base64.' }
    [IO.File]::WriteAllBytes($keyFile, $bytes)
    # apksigner takes the password from the environment by this name; only it is started with it.
    $env:ANDROID_SIGNING_PASSWORD = $password
    try { & $apksigner sign --ks $keyFile --ks-type PKCS12 --ks-pass env:ANDROID_SIGNING_PASSWORD --v4-signing-enabled false --out $signed $aligned }
    finally {
        $env:ANDROID_SIGNING_PASSWORD = $null
        Remove-Item $keyFile -Force
    }
    if ($LASTEXITCODE -ne 0) { throw 'apksigner could not sign with this key and password.' }

    $report = @(& $apksigner verify --verbose --print-certs $signed)
    if ($LASTEXITCODE -ne 0) { throw 'Android would refuse the signature.' }
    $found = @($report | Select-String 'certificate SHA-256 digest: ([0-9a-f]{64})$' | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)
    if ($found.Count -ne 1 -or $found[0] -ne $expected[0]) { throw "It was signed by another key than the app's: its certificate is $($found -join ', ')." }
    & $zipalign -c -P 16 4 $signed
    if ($LASTEXITCODE -ne 0) { throw 'The signed file is not aligned.' }
    $done = $true
}
finally {
    Remove-Item $keyFile, $aligned -Force -ErrorAction Ignore
    if (-not $done) { Remove-Item $signed -Force -ErrorAction Ignore }
}

$hash = (Get-FileHash $signed -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$signed.sha256", "$hash  $name`n")
Remove-Item $unsigned
Write-Host "Signed $name, $((Get-Item $signed).Length) bytes, SHA-256 $hash, certificate $($found[0])."
