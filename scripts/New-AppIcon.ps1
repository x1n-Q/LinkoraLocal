param(
  [Parameter(Mandatory = $true)]
  [string]$OutputPath
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$resolvedPath = [System.IO.Path]::GetFullPath($OutputPath)
$directory = Split-Path -Parent $resolvedPath
New-Item -ItemType Directory -Force -Path $directory | Out-Null

$size = 256
$bitmap = [System.Drawing.Bitmap]::new(
  $size,
  $size,
  [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$bitmap.SetResolution(96, 96)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([System.Drawing.Color]::Transparent)

$oxblood = [System.Drawing.ColorTranslator]::FromHtml("#813C42")
$paper = [System.Drawing.ColorTranslator]::FromHtml("#F3F0E7")
$backgroundBrush = [System.Drawing.SolidBrush]::new($oxblood)
$markBrush = [System.Drawing.SolidBrush]::new($paper)

$cardPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
$cardPath.AddArc(0, 0, 96, 96, 180, 90)
$cardPath.AddArc(160, 0, 96, 96, 270, 90)
$cardPath.AddArc(160, 160, 96, 96, 0, 90)
$cardPath.AddArc(0, 160, 96, 96, 90, 90)
$cardPath.CloseFigure()
$graphics.FillPath($backgroundBrush, $cardPath)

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

$state = $graphics.Save()
$graphics.TranslateTransform(54, 36)
$graphics.ScaleTransform(2.52, 2.52)
$graphics.FillPolygon($markBrush, $stem)
$graphics.FillPolygon($markBrush, $arm)
$graphics.Restore($state)

$handle = $bitmap.GetHicon()
try {
  $icon = [System.Drawing.Icon]::FromHandle($handle)
  $stream = [System.IO.File]::Create($resolvedPath)
  try {
    $icon.Save($stream)
  }
  finally {
    $stream.Dispose()
    $icon.Dispose()
  }
}
finally {
  Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class LinkoraIconNative {
  [DllImport("user32.dll")]
  public static extern bool DestroyIcon(IntPtr handle);
}
"@ -ErrorAction SilentlyContinue
  [LinkoraIconNative]::DestroyIcon($handle) | Out-Null
  $cardPath.Dispose()
  $markBrush.Dispose()
  $backgroundBrush.Dispose()
  $graphics.Dispose()
  $bitmap.Dispose()
}

Write-Host "Created $resolvedPath"
