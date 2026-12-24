#!/usr/bin/env bash
set -euo pipefail
ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
VERSION=${1:-0.2.1}
OUT=${LINKORA_ARTIFACTS_DIR:-"$ROOT/artifacts"}
BUILD=${LINKORA_BUILD_DIR:-"$OUT/work/linux-$VERSION"}
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo 'Version must be major.minor.patch.' >&2; exit 1; }
mkdir -p "$OUT" "$BUILD/publish" "$BUILD/deb/DEBIAN" "$BUILD/deb/opt/linkora-connect" "$BUILD/deb/usr/bin" "$BUILD/deb/usr/share/applications" "$BUILD/deb/usr/share/icons/hicolor/128x128/apps"
dotnet publish "$ROOT/src/Linkora.Local/Linkora.Local.csproj" -c Release -r linux-x64 --self-contained true -p:Version="$VERSION" -o "$BUILD/publish" --artifacts-path "$BUILD/dotnet"
pwsh -NoProfile -File "$ROOT/scripts/Get-Connector.ps1" -Runtime linux-x64 -OutputPath "$BUILD/publish/cloudflared"
cp "$ROOT/LICENSE" "$ROOT/PRIVACY.md" "$ROOT/THIRD_PARTY_NOTICES.md" "$BUILD/publish/"
cp -R "$ROOT/samples" "$ROOT/licenses" "$BUILD/publish/"
cp "$ROOT/src/Linkora.Local/Assets/linkora.png" "$BUILD/publish/linkora.png"
cp "$ROOT/packaging/top.linkora.Connect.desktop" "$BUILD/publish/"
chmod +x "$BUILD/publish/Linkora.Local" "$BUILD/publish/cloudflared"
tar -czf "$OUT/Linkora-Connect-Linux-x64-$VERSION.tar.gz" -C "$BUILD/publish" .
cp -a "$BUILD/publish/." "$BUILD/deb/opt/linkora-connect/"
ln -sfn /opt/linkora-connect/Linkora.Local "$BUILD/deb/usr/bin/linkora-connect"
cp "$ROOT/packaging/top.linkora.Connect.desktop" "$BUILD/deb/usr/share/applications/"
cp "$ROOT/src/Linkora.Local/Assets/linkora.png" "$BUILD/deb/usr/share/icons/hicolor/128x128/apps/top.linkora.Connect.png"
cat > "$BUILD/deb/DEBIAN/control" <<CONTROL
Package: linkora-connect
Version: $VERSION
Section: net
Priority: optional
Architecture: amd64
Maintainer: Linkora <support@linkora.top>
Depends: libc6 (>= 2.35), libgcc-s1, libstdc++6, libicu70 | libicu72 | libicu74 | libicu76 | libicu77 | libicu78, libssl3 | libssl3t64, libx11-6, libice6, libsm6, libfontconfig1, libfreetype6, libsecret-1-0
Description: Run local projects and publish through Linkora managed tunnels
 Linkora Connect supports Windows and Linux with project launch controls,
 browser device authorization, and a managed Cloudflare connector.
CONTROL
dpkg-deb --root-owner-group --build "$BUILD/deb" "$OUT/Linkora-Connect-Linux-x64-$VERSION.deb"
(cd "$OUT" && sha256sum "Linkora-Connect-Linux-x64-$VERSION.tar.gz" "Linkora-Connect-Linux-x64-$VERSION.deb" > "Linkora-Connect-Linux-x64-$VERSION.sha256")
printf 'Linux packages created in %s\n' "$OUT"
