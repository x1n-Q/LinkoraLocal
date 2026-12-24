param(
  [Parameter(Mandatory = $true)][ValidateSet("linux-x64", "win-x64")][string]$Runtime,
  [Parameter(Mandatory = $true)][string]$OutputPath
)
$ErrorActionPreference = "Stop"
$config = Get-Content -Raw (Join-Path $PSScriptRoot "../packaging/connectors.json") | ConvertFrom-Json
$asset = $config.$Runtime
New-Item -ItemType Directory -Force -Path (Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))) | Out-Null
$cached = (Test-Path -LiteralPath $OutputPath) -and ((Get-FileHash -Algorithm SHA256 -LiteralPath $OutputPath).Hash.ToLowerInvariant() -eq $asset.sha256)
if (-not $cached) {
  Invoke-WebRequest -Uri "https://github.com/cloudflare/cloudflared/releases/download/$($config.version)/$($asset.asset)" -OutFile $OutputPath
}
$actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $OutputPath).Hash.ToLowerInvariant()
if ($actual -ne $asset.sha256) { Remove-Item -LiteralPath $OutputPath; throw "Cloudflare connector checksum mismatch." }
if ($Runtime -eq "win-x64" -and $IsWindows) {
  $signature = Get-AuthenticodeSignature -LiteralPath $OutputPath
  if ($signature.Status -ne "Valid" -or $signature.SignerCertificate.Subject -notmatch "Cloudflare") {
    throw "The connector does not have a valid Cloudflare signature."
  }
}
if ($Runtime -eq "linux-x64" -and $IsLinux) { & chmod +x $OutputPath }
Write-Host "Verified Cloudflare connector $($config.version) for $Runtime."
