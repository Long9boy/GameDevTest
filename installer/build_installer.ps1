param(
    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"
$installerDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $installerDir
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $installerDir "WutheringImpact-Setup.exe"
}

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

# Build a crisp 64x64 .ico from crest.png (PNG-in-ICO format supported natively on Windows Vista/10/11)
$crestPng = Join-Path $repoRoot "server\public\assets\crest.png"
$icoPath = Join-Path $installerDir "app.ico"
if (Test-Path $crestPng) {
    Add-Type -AssemblyName System.Drawing
    $src = [System.Drawing.Image]::FromFile($crestPng)
    $bmp = New-Object System.Drawing.Bitmap(64, 64)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.Clear([System.Drawing.Color]::Transparent)
    $ratio = [Math]::Min(64.0 / $src.Width, 64.0 / $src.Height)
    $w = [int][Math]::Round($src.Width * $ratio)
    $h = [int][Math]::Round($src.Height * $ratio)
    $g.DrawImage($src, [int]((64 - $w) / 2), [int]((64 - $h) / 2), $w, $h)
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBytes = $ms.ToArray()
    $g.Dispose(); $bmp.Dispose(); $src.Dispose(); $ms.Dispose()

    $fs = [System.IO.File]::Create($icoPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([UInt16]0) # reserved
    $bw.Write([UInt16]1) # type: ICO
    $bw.Write([UInt16]1) # image count
    $bw.Write([Byte]64)  # width
    $bw.Write([Byte]64)  # height
    $bw.Write([Byte]0)   # palette
    $bw.Write([Byte]0)   # reserved
    $bw.Write([UInt16]1) # planes
    $bw.Write([UInt16]32)# bpp
    $bw.Write([UInt32]$pngBytes.Length)
    $bw.Write([UInt32]22)# offset
    $bw.Write($pngBytes)
    $bw.Close(); $fs.Close()
}

$srcFile = Join-Path $installerDir "WutheringImpactSetup.cs"
$manifestFile = Join-Path $installerDir "app.manifest"
$args = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/out:$OutputPath",
    "/win32manifest:$manifestFile",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Web.Extensions.dll"
)
if (Test-Path $icoPath) {
    $args += "/win32icon:$icoPath"
}
$args += $srcFile

Write-Host "Compiling single-file WutheringImpact-Setup.exe..." -ForegroundColor Cyan
& $csc @args
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $OutputPath
Write-Host ("Built {0} ({1:N1} KB)" -f $fi.FullName, ($fi.Length / 1KB)) -ForegroundColor Green
