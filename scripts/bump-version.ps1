# Sets the version in Directory.Build.props, the only place it is written.
#   powershell scripts/bump-version.ps1 0.2.0
param(
    [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Use major.minor.patch, for example 0.2.0. Got '$Version'." }

$utf8 = New-Object Text.UTF8Encoding($false)

$props = Join-Path $root 'Directory.Build.props'
$text = [IO.File]::ReadAllText($props)
[IO.File]::WriteAllText($props, [regex]::Replace($text, '<Version>[^<]+</Version>', "<Version>$Version</Version>"), $utf8)

Write-Host "Version is now $Version. Next: commit it, then run scripts/release.ps1."
