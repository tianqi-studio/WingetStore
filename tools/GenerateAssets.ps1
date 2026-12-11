<#
.SYNOPSIS
    Generates the MSIX image assets used by WingetStore
    (a rounded solid tile with a white letter W).

.DESCRIPTION
    Uses System.Drawing to render every PNG referenced by Package.appxmanifest.
    Run once after cloning; re-running overwrites existing files.

.PARAMETER OutputDirectory
    Target folder. Defaults to src\WingetStore\Assets next to this script.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\tools\GenerateAssets.ps1
#>
param(
    [string]$OutputDirectory
)

Add-Type -AssemblyName System.Drawing

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\WingetStore\Assets'))
}

if (-not (Test-Path -LiteralPath $OutputDirectory)) {
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
}

function New-LogoImage {
    param(
        [int]$Width,
        [int]$Height,
        [string]$Path
    )

    $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $graphics.Clear([System.Drawing.Color]::Transparent)

    $side = [Math]::Min($Width, $Height)
    $diameter = [float]([Math]::Max(4, $side * 0.18) * 2)
    $w = [float]$Width
    $h = [float]$Height

    $graphicsPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $graphicsPath.AddArc(0.0, 0.0, $diameter, $diameter, 180, 90)
    $graphicsPath.AddArc($w - $diameter, 0.0, $diameter, $diameter, 270, 90)
    $graphicsPath.AddArc($w - $diameter, $h - $diameter, $diameter, $diameter, 0, 90)
    $graphicsPath.AddArc(0.0, $h - $diameter, $diameter, $diameter, 90, 90)
    $graphicsPath.CloseFigure()

    $rect = [System.Drawing.RectangleF]::new(0.0, 0.0, $w, $h)
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 0, 120, 212),
        [System.Drawing.Color]::FromArgb(255, 0, 88, 156),
        45.0)

    $graphics.FillPath($brush, $graphicsPath)

    $fontSize = [float]($side * 0.52)
    $font = [System.Drawing.Font]::new(
        'Segoe UI',
        $fontSize,
        [System.Drawing.FontStyle]::Bold,
        [System.Drawing.GraphicsUnit]::Pixel)
    $format = [System.Drawing.StringFormat]::new()
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
    $graphics.DrawString('W', $font, [System.Drawing.Brushes]::White, $rect, $format)

    $graphics.Dispose()
    $brush.Dispose()
    $graphicsPath.Dispose()
    $font.Dispose()
    $format.Dispose()

    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}

$targets = @(
    @{ Name = 'Square44x44Logo.png'; Width = 44; Height = 44 },
    @{ Name = 'Square150x150Logo.png'; Width = 150; Height = 150 },
    @{ Name = 'Wide310x150Logo.png'; Width = 310; Height = 150 },
    @{ Name = 'StoreLogo.png'; Width = 50; Height = 50 },
    @{ Name = 'SplashScreen.png'; Width = 620; Height = 300 }
)

foreach ($target in $targets) {
    $file = [System.IO.Path]::Combine($OutputDirectory, $target.Name)
    New-LogoImage -Width $target.Width -Height $target.Height -Path $file
    Write-Host ("generated {0} ({1}x{2})" -f $target.Name, $target.Width, $target.Height)
}

Write-Host ("assets written to {0}" -f $OutputDirectory)
