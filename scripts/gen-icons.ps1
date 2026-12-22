# Regenerates the Tobira icon assets (the logo PNG and AppIcon.ico) from the SVG source. Usage: powershell scripts/gen-icons.ps1
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "src/Tobira.App/Assets"
if (-not (Test-Path $assets)) { throw "Assets folder not found: $assets" }

# Source: assets/icon/tobira.svg, rasterized with headless Edge into a 1024 px master.
$svg = Join-Path $root "assets/icon/tobira.svg"
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw "Microsoft Edge was not found" }
$work = Join-Path $env:TEMP "tobira-icon"
New-Item -ItemType Directory -Force $work | Out-Null
$html = Join-Path $work "icon.html"
$master = Join-Path $work "master.png"
Remove-Item $master -ErrorAction SilentlyContinue
$uri = ([Uri]$svg).AbsoluteUri
Set-Content $html "<html><body style='margin:0'><img src='$uri' style='width:1024px;height:1024px;object-fit:contain'></body></html>" -Encoding UTF8
Start-Process $edge -Wait -ArgumentList "--headless=new", "--disable-gpu", "--user-data-dir=`"$work\profile`"", "--force-device-scale-factor=1", "--window-size=1024,1024", "--default-background-color=00000000", "--screenshot=`"$master`"", "`"$(([Uri]$html).AbsoluteUri)`""
if (-not (Test-Path $master)) { throw "Edge did not produce the PNG" }
$script:source = [System.Drawing.Image]::FromFile($master)

function New-TobiraBitmap([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.DrawImage($script:source, 0, 0, $size, $size)
  $g.Dispose()
  return $bmp
}

function Save-RoundPng([int]$size, [string]$path) {
  $bmp = New-TobiraBitmap $size
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Host "  $([System.IO.Path]::GetFileName($path)) ${size}x${size}"
}

Write-Host "Generating the logo PNG..."
Save-RoundPng 300  (Join-Path $assets "Square150x150Logo.scale-200.png")
Write-Host "Generating the multi-resolution AppIcon.ico..."
$icoSizes = @(16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256)
$payloads = @()
foreach ($s in $icoSizes) {
  $bmp = New-TobiraBitmap $s
  $ms = New-Object System.IO.MemoryStream
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  $payloads += ,@($s, $ms.ToArray())
  $ms.Dispose()
}

$icoPath = Join-Path $assets "AppIcon.ico"
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)            # reserved
$bw.Write([UInt16]1)            # type: icon
$bw.Write([UInt16]$payloads.Count)
$offset = 6 + (16 * $payloads.Count)
foreach ($p in $payloads) {
  $s = [int]$p[0]; $data = [byte[]]$p[1]
  $bw.Write([byte]$(if ($s -ge 256) { 0 } else { $s }))
  $bw.Write([byte]$(if ($s -ge 256) { 0 } else { $s }))
  $bw.Write([byte]0)            # color count
  $bw.Write([byte]0)            # reserved
  $bw.Write([UInt16]1)          # planes
  $bw.Write([UInt16]32)         # bit count
  $bw.Write([UInt32]$data.Length)
  $bw.Write([UInt32]$offset)
  $offset += $data.Length
}
foreach ($p in $payloads) { $bw.Write([byte[]]$p[1]) }
$bw.Flush(); $bw.Dispose(); $fs.Dispose()
Write-Host "  AppIcon.ico ($([math]::Round((Get-Item $icoPath).Length / 1KB)) KB, $($icoSizes -join '/'))"
Write-Host "ICONS OK"
