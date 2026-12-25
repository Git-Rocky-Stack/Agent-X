<#
.SYNOPSIS
    Turns docs/<tag>-RELEASE-NOTES.md into the text of the GitHub release, and returns its title.
.DESCRIPTION
    A release page has no folder, so links to files of the repository become full links to the tag.
    It also shows every line end, so the lines of a paragraph are joined.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v\d+\.\d+\.\d+$')][string]$Tag,
    [Parameter(Mandatory)][string]$OutFile,
    [string]$Repository = 'Git-Rocky-Stack/Agent-X'
)

$ErrorActionPreference = 'Stop'
$notes = Join-Path (Split-Path -Parent $PSScriptRoot) "docs/$Tag-RELEASE-NOTES.md"
$heading, $lines = Get-Content -LiteralPath $notes -Encoding utf8

$match = [regex]::Match($heading, "^# (Agent-X $([regex]::Escape($Tag))) ("".+"") - Release Notes$")
if (-not $match.Success) { throw "The first line of $notes is not '# Agent-X $Tag ""Name"" - Release Notes'." }

$text = [Collections.Generic.List[string]]::new()
foreach ($line in $lines) {
    $startsItsOwn = $line -match '^\s*$|^\s*([-*]\s|\d+\.\s|[|>#])'
    if ($startsItsOwn -or $text.Count -eq 0 -or $text[-1] -match '^\s*$|^#') { $text.Add($line) }
    else { $text[-1] += ' ' + $line.Trim() }
}

$files = "https://github.com/$Repository/blob/$Tag"
$body = ($text -join "`n").Trim() + "`n"
$body = $body -replace '\]\(\.\./([^)]+)\)', "]($files/`$1)"
$body = $body -replace '\]\((?!https?:|#)([^)]+)\)', "]($files/docs/`$1)"
Set-Content -LiteralPath $OutFile -Value $body -NoNewline -Encoding utf8

"$($match.Groups[1].Value) - $($match.Groups[2].Value)"
