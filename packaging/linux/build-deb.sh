#!/usr/bin/env bash
# Builds vaulttube_<version>_amd64.deb from a published linux-x64 folder.
# Usage: build-deb.sh <version> <publish-dir> <out-dir>
set -euo pipefail
VERSION="$1"; PUBLISH="$(realpath "$2")"; OUT="$(realpath -m "$3")"
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(mktemp -d)"; chmod 755 "$ROOT"; trap 'rm -rf "$ROOT"' EXIT

install -d "$ROOT/usr/lib/vaulttube" "$ROOT/usr/bin" "$ROOT/usr/share/applications" \
           "$ROOT/usr/share/icons/hicolor/256x256/apps" "$ROOT/usr/share/icons/hicolor/scalable/apps" "$ROOT/DEBIAN"
cp -a "$PUBLISH"/. "$ROOT/usr/lib/vaulttube/"
chmod 755 "$ROOT/usr/lib/vaulttube/VaultTube"
touch "$ROOT/usr/lib/vaulttube/.package-deb"
ln -s ../lib/vaulttube/VaultTube "$ROOT/usr/bin/vaulttube"
install -m 644 "$HERE/vaulttube.desktop" "$ROOT/usr/share/applications/vaulttube.desktop"
install -m 644 "$HERE/vaulttube.png" "$ROOT/usr/share/icons/hicolor/256x256/apps/vaulttube.png"
install -m 644 "$HERE/vaulttube.svg" "$ROOT/usr/share/icons/hicolor/scalable/apps/vaulttube.svg"

SIZE_KB=$(du -sk "$ROOT/usr" | cut -f1)
cat > "$ROOT/DEBIAN/control" <<CTL
Package: vaulttube
Version: $VERSION
Section: video
Priority: optional
Architecture: amd64
Installed-Size: $SIZE_KB
Maintainer: or8it-dev <noreply@users.noreply.github.com>
Depends: libc6, libssl3 | libssl1.1 | libssl3t64, libmpv2 | libmpv1 | libmpv2t64, mpv, zlib1g
Recommends: pkexec | policykit-1, libnotify-bin
Homepage: https://github.com/or8it-dev/VaultTube
Description: Private YouTube desktop client
 VaultTube plays YouTube in an embedded mpv player (4K, 60fps), downloads
 videos with yt-dlp, follows channels and sends desktop notifications.
CTL
cat > "$ROOT/DEBIAN/postinst" <<'POST'
#!/bin/sh
set -e
if command -v update-desktop-database >/dev/null 2>&1; then update-desktop-database -q || true; fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true; fi
exit 0
POST
chmod 755 "$ROOT/DEBIAN/postinst"

mkdir -p "$OUT"
dpkg-deb --root-owner-group --build "$ROOT" "$OUT/vaulttube_${VERSION}_amd64.deb"
