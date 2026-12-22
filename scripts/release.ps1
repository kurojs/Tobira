# Publishes a release on GitHub: tests, installer, tag, and upload.
#   powershell scripts/release.ps1 -Notes "What changed in this version"
#   powershell scripts/release.ps1 -Notes "..." -Draft      (review it on GitHub before it goes out)
#
# The version comes from Directory.Build.props; change it first with scripts/bump-version.ps1 and commit.
# Installed apps find the release through GitHub's "latest release" and offer it to the person,
# so only the installer and its .sha256 file are attached.
param(
    [Parameter(Mandatory)][string]$Notes,
    [switch]$Draft
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'The GitHub CLI (gh) is required: winget install GitHub.cli' }

$version = ([regex]::Match((Get-Content Directory.Build.props -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
$tag = "v$version"

if (git status --porcelain) { throw 'The working tree has uncommitted changes. Commit or stash them first.' }
if ((git branch --show-current) -ne 'main') { throw 'Releases are cut from main.' }
git fetch origin main --tags --quiet
if ((git rev-parse HEAD) -ne (git rev-parse origin/main)) { throw 'main differs from origin/main. Push or pull first.' }
if (git tag --list $tag) { throw "The tag $tag already exists. Bump the version first." }

& powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check.ps1
if ($LASTEXITCODE -ne 0) { throw 'Build or tests failed; nothing was published.' }

& powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-installer.ps1
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed; nothing was published.' }

$setup = "artifacts\Tobira-Setup-$version.exe"
$arguments = @('release', 'create', $tag, $setup, "$setup.sha256", '--target', 'main', '--title', "Tobira $version", '--notes', $Notes)
if ($Draft) { $arguments += '--draft' }
& gh @arguments
if ($LASTEXITCODE -ne 0) { throw 'gh could not create the release.' }

Write-Host "RELEASE OK: $tag"
