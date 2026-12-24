<#
.SYNOPSIS
    Zips a published Windows version as its download, with its .sha256 file beside it.

.DESCRIPTION
    Takes what `dotnet publish` made, as it is: DevOpsDeck.exe, and one folder named after the version with all else
    (DevOpsDeck.App.csproj). An app out there refuses to install any other form (Shared/Updates/UpdateUnpacker), so this does
    too, which also keeps 100+ MB of debug symbols out of the download. UpdateUnpackerTests unpacks what it makes.

.EXAMPLE
    pwsh tools/release/make-zip.ps1 -Version 1.2.0 -Published publish/win-x64 -Out dist
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Published,
    [Parameter(Mandatory)] [string] $Out
)

$ErrorActionPreference = 'Stop'
$name = "DevOpsDeck-$Version-win-x64"
$own = "DevOpsDeck-$Version/"
$names = @(Get-ChildItem $Published -Recurse -File -Force -Name | ForEach-Object { $_.Replace('\', '/') })
$names | ForEach-Object { "  $_" }
# Names that SwapState.IsFileName accepts.
$pattern = "^$([regex]::Escape($own))[A-Za-z0-9_-][A-Za-z0-9._-]*\.(dll|md)$"
$other = @($names | Where-Object { $_ -cne 'DevOpsDeck.exe' -and $_ -cnotmatch $pattern -and $_ -cne "${own}LICENSE" })
if ($other) { throw "The published version holds something else than its exe and its folder: $other" }
foreach ($needed in 'DevOpsDeck.exe', "${own}LICENSE", "${own}THIRD-PARTY-NOTICES.md") { if ($names -cnotcontains $needed) { throw "$needed is missing." } }

$stage = Join-Path $Out $name
New-Item -ItemType Directory $stage -Force | Out-Null
Copy-Item (Join-Path $Published '*') -Destination $stage -Recurse
$zip = Join-Path $Out "$name.zip"
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
# sha256sum format, so `sha256sum -c` checks it; on Windows compare with Get-FileHash.
Set-Content -Path "$zip.sha256" -Value "$hash  $name.zip" -NoNewline -Encoding ascii
Remove-Item -Recurse $stage
Get-ChildItem $Out | Format-Table Name, Length
