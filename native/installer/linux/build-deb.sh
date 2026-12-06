#!/usr/bin/env bash
# build-deb.sh — build the native Linux .deb from the self-contained
# dotnet publish output of Mdm.Linux (GtkSharp + CEF via CefGlue).
#
# Usage (from the repo root):
#   bash native/installer/linux/build-deb.sh <publish-dir> <version> [output-deb]
#
#   publish-dir   e.g. publish-linux-native (dotnet publish -o ...)
#   version       e.g. 0.4.0 (read from the VERSION file in CI)
#   output-deb    default: MisterDownloadManager-linux.deb
#
# Layout in the package:
#   /usr/lib/misterdownloadmanager/  — the whole publish output (app + CEF + .NET runtime)
#   /usr/bin/misterdownloadmanager   — symlink to the executable
#   /usr/share/applications/misterdownloadmanager.desktop
#   /usr/share/icons/hicolor/512x512/apps/misterdownloadmanager.png
#
# Depends: GTK 3 (GtkSharp binds the system libgtk-3), the CEF system
# libraries, and libicu (the .NET runtime needs ICU for culture-sensitive
# formatting unless the app runs in invariant mode — it does not).
# libsecret / libmpv are NOT needed: the native app stores secrets in a
# local encrypted file (not the keyring) and has no media player yet
# (slice 4, parked).
set -euo pipefail

PUBLISH_DIR=${1:?publish dir required}
VER=${2:?version required}
OUT=${3:-MisterDownloadManager-linux.deb}
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

PKG=deb-pkg
rm -rf "$PKG"
mkdir -p "$PKG/DEBIAN" "$PKG/usr/lib/misterdownloadmanager" "$PKG/usr/bin" "$PKG/usr/share/applications" "$PKG/usr/share/icons/hicolor/512x512/apps"
# dpkg-deb rejects control dirs with setuid/setgid bits or modes outside
# 0755–0775; this repo's working tree is setgid 2770, and mkdir inherits
# that bit — normalize every directory in the package tree to 0755.
find "$PKG" -type d -exec chmod 755 {} +

cp -r "$PUBLISH_DIR/"* "$PKG/usr/lib/misterdownloadmanager/"
chmod 755 "$PKG/usr/lib/misterdownloadmanager/MisterDownloadManager"
ln -sf /usr/lib/misterdownloadmanager/MisterDownloadManager "$PKG/usr/bin/misterdownloadmanager"
cp "$SCRIPT_DIR/misterdownloadmanager.desktop" "$PKG/usr/share/applications/misterdownloadmanager.desktop"
cp "$SCRIPT_DIR/misterdownloadmanager.png" "$PKG/usr/share/icons/hicolor/512x512/apps/misterdownloadmanager.png"

cat > "$PKG/DEBIAN/control" <<EOF
Package: misterdownloadmanager
Version: $VER
Section: utils
Priority: optional
Architecture: amd64
Maintainer: Bang Mujer <bangmujer@users.noreply.github.com>
Depends: libgtk-3-0, libglib2.0-0, libnss3, libatk1.0-0, libatk-bridge2.0-0, libcups2, libdrm2, libxkbcommon0, libxcomposite1, libxdamage1, libxfixes3, libxrandr2, libgbm1, libasound2, libpango-1.0-0, libcairo2, libatspi2.0-0, libx11-6, libxcb1, libxext6, libxi6, libxtst6, libexpat1, libfontconfig1, libfreetype6, libuuid1, libicu74 | libicu73 | libicu72 | libicu71 | libicu70
Description: Mister Download Manager — multiplatform native apps
 Browser + downloader (YouTube, MEGA, Terabox, sosial via
 Cobalt, cloud, short-link resolver) + riwayat unduhan.
EOF

dpkg-deb --build "$PKG" "$OUT"
ls -lh "$OUT"
