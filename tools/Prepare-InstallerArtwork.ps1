[CmdletBinding()]
param([Parameter(Mandatory)][string]$BackgroundPath, [Parameter(Mandatory)][string]$OutputPath, [string]$LogoPath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sourcePath = [IO.Path]::GetFullPath($BackgroundPath)
$targetPath = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path -Parent $targetPath) -Force | Out-Null
$sourceImage = [Drawing.Image]::FromFile($sourcePath)
$canvasImage = [Drawing.Bitmap]::new(1680,1040)
$graphics = [Drawing.Graphics]::FromImage($canvasImage)
try {
    $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
    # Fill without stretching the scene. The original screenshot is never modified.
    $ratio = [Math]::Max(1680.0 / $sourceImage.Width,1040.0 / $sourceImage.Height)
    $width = [single]($sourceImage.Width * $ratio); $height = [single]($sourceImage.Height * $ratio)
    $graphics.DrawImage($sourceImage,[single]((1680-$width)/2),[single]((1040-$height)/2),$width,$height)
    $shade = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(1680,0),[Drawing.Color]::Black,[Drawing.Color]::Transparent)
    $fade = [Drawing.Drawing2D.ColorBlend]::new(5)
    $fade.Positions = [single[]]@(0,.27,.45,.72,1)
    $fade.Colors = [Drawing.Color[]]@(244,225,159,6,24 | ForEach-Object { [Drawing.Color]::FromArgb($_,8,12,19) })
    $shade.InterpolationColors = $fade
    try { $graphics.FillRectangle($shade,0,0,1680,1040) } finally { $shade.Dispose() }
    $veil = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(0,1040),[Drawing.Color]::Black,[Drawing.Color]::Transparent)
    $fade.Positions = [single[]]@(0,.18,.45,.78,1)
    $fade.Colors = [Drawing.Color[]]@(156,20,8,103,239 | ForEach-Object { [Drawing.Color]::FromArgb($_,8,12,19) })
    $veil.InterpolationColors = $fade
    try { $graphics.FillRectangle($veil,0,0,1680,1040) } finally { $veil.Dispose() }
    $canvasImage.Save($targetPath,[Drawing.Imaging.ImageFormat]::Png)
} finally { $graphics.Dispose(); $canvasImage.Dispose(); $sourceImage.Dispose() }
if ($LogoPath) {
    $sourceLogo = [Drawing.Image]::FromFile([IO.Path]::GetFullPath($LogoPath))
    $smallLogo = [Drawing.Bitmap]::new(520,398,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $logoGraphics = [Drawing.Graphics]::FromImage($smallLogo)
    try {
        $logoGraphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $logoGraphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $logoRatio = [Math]::Min(520.0 / $sourceLogo.Width,398.0 / $sourceLogo.Height)
        $logoWidth = [single]($sourceLogo.Width * $logoRatio)
        $logoHeight = [single]($sourceLogo.Height * $logoRatio)
        $logoGraphics.DrawImage($sourceLogo,[single]((520-$logoWidth)/2),[single]((398-$logoHeight)/2),$logoWidth,$logoHeight)
        $smallLogo.Save((Join-Path (Split-Path -Parent $targetPath) 'setup-logo.png'),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $logoGraphics.Dispose(); $smallLogo.Dispose(); $sourceLogo.Dispose() }
}
# Title-bar controls are transparent glyphs, drawn at 2x for high-DPI displays.
foreach ($controlName in @('close','minimize','close-hot','minimize-hot')) {
    $controlImage = [Drawing.Bitmap]::new(88,76,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $controlGraphics = [Drawing.Graphics]::FromImage($controlImage)
    $controlPen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(255,249,244,235),2.5)
    try {
        $controlGraphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $controlPen.StartCap = [Drawing.Drawing2D.LineCap]::Round
        $controlPen.EndCap = [Drawing.Drawing2D.LineCap]::Round
        if ($controlName.EndsWith('-hot')) {
            $color = if ($controlName -eq 'close-hot') { [Drawing.Color]::FromArgb(216,150,54,50) } else { [Drawing.Color]::FromArgb(190,58,64,76) }
            $fill = [Drawing.SolidBrush]::new($color)
            $outline = [Drawing.Drawing2D.GraphicsPath]::new()
            try {
                $outline.AddArc(8,6,20,20,180,90)
                $outline.AddArc(60,6,20,20,270,90)
                $outline.AddArc(60,50,20,20,0,90)
                $outline.AddArc(8,50,20,20,90,90)
                $outline.CloseFigure()
                $controlGraphics.FillPath($fill,$outline)
            } finally { $outline.Dispose(); $fill.Dispose() }
        }
        if ($controlName.StartsWith('close')) {
            $controlGraphics.DrawLine($controlPen,28,22,60,54)
            $controlGraphics.DrawLine($controlPen,60,22,28,54)
        } else {
            $controlGraphics.DrawLine($controlPen,32,38,56,38)
        }
        $controlImage.Save((Join-Path (Split-Path -Parent $targetPath) "setup-$controlName.png"),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $controlPen.Dispose(); $controlGraphics.Dispose(); $controlImage.Dispose() }
}
Write-Output $targetPath
