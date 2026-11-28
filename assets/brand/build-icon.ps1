# Renders logo.svg / logo-small.svg with Edge headless and packs src/VnEinvoice.Desktop/app.ico
# (PNG-compressed entries 16..256). Run after editing the SVGs:  .\assets\brand\build-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$here = $PSScriptRoot
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (!$edge) { throw 'Microsoft Edge not found.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('vnicon-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $work | Out-Null

function Render-Svg([string]$svg, [int]$size, [string]$png) {
    $html = Join-Path $work ([IO.Path]::GetFileNameWithoutExtension($png) + '.html')
    $markup = (Get-Content -LiteralPath $svg -Raw) -replace 'width="256" height="256"', "width=""$size"" height=""$size"""
    "<!DOCTYPE html><html><head><style>html,body{margin:0;background:transparent;overflow:hidden}svg{display:block}</style></head><body>$markup</body></html>" | Set-Content -LiteralPath $html -Encoding utf8
    $profile = Join-Path $work 'profile'
    $p = Start-Process $edge -ArgumentList '--headless=new', '--disable-gpu', '--hide-scrollbars', "--user-data-dir=$profile", '--default-background-color=00000000', "--window-size=$size,$size", "--screenshot=$png", ([Uri]$html).AbsoluteUri -PassThru -WindowStyle Hidden
    if (!$p.WaitForExit(60000)) { $p.Kill(); throw 'Edge timed out.' }
    if (!(Test-Path $png)) { throw "Edge did not render $png." }
}

function Resize-Png([string]$source, [int]$size) {
    $src = [Drawing.Image]::FromFile($source)
    try {
        $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.DrawImage($src, 0, 0, $size, $size); $g.Dispose()
        $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        return ,$ms.ToArray()
    } finally { $src.Dispose() }
}

try {
    $full = Join-Path $work 'full-1024.png'; $small = Join-Path $work 'small-512.png'
    Render-Svg (Join-Path $here 'logo.svg') 1024 $full
    Render-Svg (Join-Path $here 'logo-small.svg') 512 $small
    [IO.File]::WriteAllBytes((Join-Path $here 'logo-1024.png'), [IO.File]::ReadAllBytes($full))
    [IO.File]::WriteAllBytes((Join-Path $here 'logo-256.png'), (Resize-Png $full 256))

    $sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
    $images = foreach ($s in $sizes) { ,(Resize-Png ($(if ($s -le 32) { $small } else { $full })) $s) }
    $ico = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ico
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $len = $images[$i].Length
        $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
        $offset += $len
    }
    foreach ($img in $images) { $w.Write($img) }
    $w.Flush()
    $target = Join-Path $here '..\..\src\VnEinvoice.Desktop\app.ico'
    [IO.File]::WriteAllBytes([IO.Path]::GetFullPath($target), $ico.ToArray())
    $sheet = New-Object Drawing.Bitmap 760, 300; $g = [Drawing.Graphics]::FromImage($sheet); $g.Clear([Drawing.Color]::FromArgb(243, 246, 249))
    $x = 16
    for ($i = 0; $i -lt $sizes.Count; $i++) { $ms = New-Object IO.MemoryStream (,$images[$i]); $im = [Drawing.Image]::FromStream($ms); $g.DrawImage($im, $x, 290 - $sizes[$i] - 10, $sizes[$i], $sizes[$i]); $x += $sizes[$i] + 14; $im.Dispose() }
    $g.Dispose(); $sheet.Save((Join-Path $here 'icon-sizes-preview.png'), [Drawing.Imaging.ImageFormat]::Png); $sheet.Dispose()
    Write-Host "Wrote $([IO.Path]::GetFullPath($target)) ($($sizes -join ', ') px)"
} finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
