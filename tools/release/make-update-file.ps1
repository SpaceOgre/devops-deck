<#
.SYNOPSIS
Writes and signs DevOpsDeck.update, the file by which the app learns of a new version. release.yml runs it; it uses only
what PowerShell 7 brings, so that nothing else runs beside the signing key. See docs/agents/updates.md.

.DESCRIPTION
The file is one line, "DevOpsDeck update <signature>", then the signed JSON: the version, each platform's zip with its size
and SHA-256, the phone app's file with the same, and what is new. What is new is the list under "## New in <version>" in the
version's file in docs/releases; without that heading it is left out.

The private key is read from the environment variable UPDATE_SIGNING_KEY (PEM), never from an argument, and is never
printed. Afterwards the signature is checked with the public key the app has: a file the app would refuse is not left behind.

.PARAMETER Version
The version without the v, as release.yml has checked it.

.PARAMETER Folder
Where the zips, the signed APK and their .sha256 files are, and where the update file is written.

.PARAMETER PublicKey
The public half to check with. The app's own, unless the key is made for one try and thrown away.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Folder,
    [string]$PublicKey = (Join-Path $PSScriptRoot '../../src/DevOpsDeck.Core/Shared/Updates/update-key.pem'),
    [string]$Releases = (Join-Path $PSScriptRoot '../../docs/releases')
)

$ErrorActionPreference = 'Stop'
$sha256 = [Security.Cryptography.HashAlgorithmName]::SHA256
$der = [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence
$utf8 = [Text.UTF8Encoding]::new($false)

$secret = $env:UPDATE_SIGNING_KEY
$env:UPDATE_SIGNING_KEY = $null
if (-not $secret) { throw 'UPDATE_SIGNING_KEY is empty: there is no key to sign with.' }
$public = Get-Content $PublicKey -Raw
if ($public -notmatch '-----BEGIN PUBLIC KEY-----') { throw "$PublicKey holds no public key: the app would refuse every update." }

function Get-New {
    $file = Join-Path $Releases "$(($Version -split '-')[0] -replace '\.\d+$').md"
    $lines = [Collections.Generic.List[string]]::new()
    $inside = $false
    foreach ($line in (Test-Path $file) ? (Get-Content $file) : @()) {
        if ($line -match '^## ') { $inside = $line.Trim() -ceq "## New in $Version" }
        elseif ($inside -and $line -match '^- (.+)$') { $lines.Add($Matches[1].Trim()) }
        elseif ($inside -and $lines.Count -and $line -match '^\s+(\S.*)$') { $lines[-1] += " $($Matches[1].Trim())" }
    }
    if ($lines.Count -gt 10) { throw "What is new in $Version has $($lines.Count) lines, at most 10: it is a summary." }
    foreach ($line in $lines) {
        if ($line.Length -gt 200) { throw "A line of what is new in $Version has $($line.Length) characters, at most 200: $line" }
        # The app leaves such a line out without a word (UpdateReader), so it is stopped here.
        if ($line.ToCharArray().Where({ [char]::IsControl($_) })) { throw "A line of what is new in $Version has a control character, such as a tab: $($line -replace '\p{Cc}', '?')" }
    }
    if (-not $lines.Count) { Write-Host "::notice::No '## New in $Version' with a list in ${file}: the app will not say what is new." }
    , $lines.ToArray()
}

# The file's size and hash, once it is the one its .sha256 was made for. That catches a file damaged on its way here. It is no
# proof of where the file is from: both came in the same artifact.
function Get-Checked([IO.FileInfo]$File) {
    $hash = (Get-FileHash $File.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    if (((Get-Content "$($File.FullName).sha256" -Raw) -split '\s+')[0] -cne $hash) { throw "$($File.Name) is not the file its .sha256 was made for." }
    if ($File.Length -gt 300MB) { throw "$($File.Name) has $($File.Length) bytes; the app downloads at most 300 MB." }
    [ordered]@{ name = $File.Name; size = $File.Length; sha256 = $hash }
}

$files = @(foreach ($zip in Get-ChildItem $Folder -Filter *.zip | Sort-Object Name) {
    if ($zip.Name -cnotmatch "^DevOpsDeck-$([regex]::Escape($Version))-(win-x64|osx-arm64|osx-x64)\.zip$") { throw "$($zip.Name) is not a download of version $Version." }
    $platform = $Matches[1]
    $checked = Get-Checked $zip
    [ordered]@{ platform = $platform; name = $checked.name; size = $checked.size; sha256 = $checked.sha256 }
})
if (-not $files) { throw "There is no zip in $Folder." }

$manifest = [ordered]@{ app = 'DevOpsDeck'; format = 1; version = $Version; files = $files; new = (Get-New) }
# A field of its own, never one of the files: an app that knows only zips refuses the whole update for another name there
# (UpdateReader), and every installed copy would stop updating.
$apks = @(Get-ChildItem $Folder -Filter *.apk)
if ($apks) {
    if ($apks.Count -ne 1 -or $apks[0].Name -cne "DevOpsDeck-$Version-android.apk") { throw "$($apks.Name -join ', ') is not the phone app of version $Version." }
    $manifest.phone = Get-Checked $apks[0]
}
else { Write-Host '::notice::There is no APK: the update file says nothing of the phone app.' }

$json = $utf8.GetBytes((ConvertTo-Json $manifest -Depth 5).ReplaceLineEndings("`n") + "`n")

$key = [Security.Cryptography.ECDsa]::Create()
$check = [Security.Cryptography.ECDsa]::Create()
try {
    $key.ImportFromPem($secret)
    $check.ImportFromPem($public)
    $signature = $key.SignData($json, $sha256, $der)
    if (-not $check.VerifyData($json, $signature, $sha256, $der)) { throw 'The signing key is not the other half of the public key: the app would refuse this update.' }
}
finally {
    $key.Dispose()
    $check.Dispose()
}

$bytes = $utf8.GetBytes("DevOpsDeck update $([Convert]::ToBase64String($signature))`n") + $json
if ($bytes.Length -gt 64KB) { throw "The update file has $($bytes.Length) bytes; the app reads at most 64 KB." }
$out = Join-Path (Resolve-Path $Folder) 'DevOpsDeck.update'
[IO.File]::WriteAllBytes($out, $bytes)
Write-Host "Signed DevOpsDeck.update for version ${Version}:"
Write-Host $utf8.GetString($json)
