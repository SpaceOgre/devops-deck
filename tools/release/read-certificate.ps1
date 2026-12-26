<#
.SYNOPSIS
Gives the certificate's SHA-256 that a file holds, in lower case without colons. The file has it on a line of its own, as
keytool or Get-FileHash writes it, and may have remarks beside it. It fails when there is none, or more than one.
#>
param([Parameter(Mandatory)][string]$Path)

$ErrorActionPreference = 'Stop'
# Line by line: Get-Content gives a file of one line as a text and not a list, and -match on a text answers True.
$found = @(Get-Content $Path | ForEach-Object { $_.Trim() -replace ':' } | Where-Object { $_ -match '^[0-9A-Fa-f]{64}$' })
if ($found.Count -ne 1) { throw "$Path holds $($found.Count) certificates' SHA-256, not one: see docs/agents/android-release.md." }
$found[0].ToLowerInvariant()
