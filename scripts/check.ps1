# Builds the solution and runs the tests. Prints CHECK OK when everything passes.
#   powershell scripts/check.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

dotnet build Tobira.slnx -p:Platform=x64
if ($LASTEXITCODE -ne 0) { Write-Host 'CHECK FAILED: build'; exit 1 }

dotnet test tests/Tobira.Core.Tests/Tobira.Core.Tests.csproj --no-build
if ($LASTEXITCODE -ne 0) { Write-Host 'CHECK FAILED: tests'; exit 1 }

Write-Host 'CHECK OK'
