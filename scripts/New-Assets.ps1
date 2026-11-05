param(
  [Parameter(Mandatory = $true)]
  [string]$OutputDirectory
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$assetDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $assetDirectory | Out-Null

function Draw-LinkoraMark {
  param(
    [System.Drawing.Graphics]$Graphics,
    [float]$X,
    [float]$Y,
    [float]$Height,
    [System.Drawing.Color]$Color
  )

  $stem = [System.Drawing.PointF[]]@(
    [System.Drawing.PointF]::new(6, 0),
    [System.Drawing.PointF]::new(20, 0),
    [System.Drawing.PointF]::new(20, 43),
    [System.Drawing.PointF]::new(24, 39),
    [System.Drawing.PointF]::new(53, 73),
    [System.Drawing.PointF]::new(35, 73),
    [System.Drawing.PointF]::new(20, 55),
    [System.Drawing.PointF]::new(20, 73),
    [System.Drawing.PointF]::new(6, 73)
  )
  $arm = [System.Drawing.PointF[]]@(
    [System.Drawing.PointF]::new(24, 33),
    [System.Drawing.PointF]::new(37, 19),
    [System.Drawing.PointF]::new(55, 19),
    [System.Drawing.PointF]::new(33, 43)
  )

  $brush = [System.Drawing.SolidBrush]::new($Color)
  $state = $Graphics.Save()
  $Graphics.TranslateTransform($X, $Y)
  $scale = $Height / 73
  $Graphics.ScaleTransform($scale, $scale)
  $Graphics.FillPolygon($brush, $stem)
  $Graphics.FillPolygon($brush, $arm)
  $Graphics.Restore($state)
  $brush.Dispose()
}

function New-LinkoraBitmap {
  param(
    [int]$Width,
    [int]$Height,
    [string]$Path,
    [switch]$Wordmark
  )

  $bitmap = [System.Drawing.Bitmap]::new(
    $Width,
    $Height,
    [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $bitmap.SetResolution(96, 96)
  $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
  $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit

  $paper = [System.Drawing.ColorTranslator]::FromHtml("#F3F0E7")
  $oxblood = [System.Drawing.ColorTranslator]::FromHtml("#813C42")
  $charcoal = [System.Drawing.ColorTranslator]::FromHtml("#282B26")
  $graphics.Clear($paper)

  if ($Wordmark) {
    $markHeight = [float]($Height * 0.54)
    $markWidth = $markHeight * 55 / 73
    $markX = [float]($Width * 0.10)
    $markY = [float](($Height - $markHeight) / 2)
    Draw-LinkoraMark -Graphics $graphics -X $markX -Y $markY -Height $markHeight -Color $oxblood

    $fontSize = [Math]::Max(14, [int]($Height * 0.19))
    $font = [System.Drawing.Font]::new("Segoe UI", $fontSize, [System.Drawing.FontStyle]::Bold)
    $textBrush = [System.Drawing.SolidBrush]::new($charcoal)
    $textX = [float]($markX + $markWidth + ($Width * 0.065))
    $textY = [float](($Height - $font.Height) / 2)
    $graphics.DrawString("linkora", $font, $textBrush, $textX, $textY)
    $textBrush.Dispose()
    $font.Dispose()
  }
  else {
    $scale = [Math]::Min($Width, $Height)
    $markHeight = [float]($scale * 0.66)
    $markWidth = $markHeight * 55 / 73
    $markX = [float](($Width - $markWidth) / 2)
    $markY = [float](($Height - $markHeight) / 2)
    Draw-LinkoraMark -Graphics $graphics -X $markX -Y $markY -Height $markHeight -Color $oxblood
  }

  $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
  $graphics.Dispose()
  $bitmap.Dispose()
}

New-LinkoraBitmap 44 44 (Join-Path $assetDirectory "Square44x44Logo.png")
New-LinkoraBitmap 50 50 (Join-Path $assetDirectory "StoreLogo.png")
New-LinkoraBitmap 150 150 (Join-Path $assetDirectory "Square150x150Logo.png")
New-LinkoraBitmap 310 310 (Join-Path $assetDirectory "Square310x310Logo.png")
New-LinkoraBitmap 310 150 (Join-Path $assetDirectory "Wide310x150Logo.png") -Wordmark
New-LinkoraBitmap 620 300 (Join-Path $assetDirectory "SplashScreen.png") -Wordmark

Write-Host "Generated Microsoft Store assets in $assetDirectory"
