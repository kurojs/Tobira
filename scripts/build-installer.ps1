# Builds the Tobira installer: artifacts\Tobira-Setup-<version>.exe and its .sha256 file.
#   powershell scripts/build-installer.ps1 [-CopyToDownloads]
#
# The version comes from Directory.Build.props.
param(
    [switch]$CopyToDownloads
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$version = ([regex]::Match((Get-Content Directory.Build.props -Raw), '<Version>([^<]+)</Version>')).Groups[1].Value
if (-not $version) { throw 'Directory.Build.props has no <Version>.' }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is required: winget install JRSoftware.InnoSetup --scope user' }

$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
New-Item -ItemType Directory -Force $artifacts | Out-Null
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish src\Tobira.App\Tobira.App.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained -o $publish
if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $publish 'Tobira.exe'))) { throw 'Publish failed.' }

$setup = Join-Path $artifacts "Tobira-Setup-$version.exe"
if (Test-Path $setup) { Remove-Item -Force $setup }
& $iscc /Q "/DAppVersion=$version" "/DPublishDir=$publish" "/DIconFile=$root\src\Tobira.App\Assets\AppIcon.ico" "/DOutputDir=$artifacts" scripts\installer\Tobira.iss
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $setup)) { throw 'Installer build failed.' }

# The app checks this file before it runs a downloaded installer: "<hash>  <file name>", as sha256sum writes it.
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$setup.sha256", "$hash  $(Split-Path -Leaf $setup)`n", (New-Object Text.UTF8Encoding($false)))

if ($CopyToDownloads) { Copy-Item $setup (Join-Path $env:USERPROFILE 'Downloads') -Force }
Write-Host ("INSTALLER OK: $setup ({0:N1} MB)" -f ((Get-Item $setup).Length / 1MB))
Write-Host "SHA-256: $hash"
