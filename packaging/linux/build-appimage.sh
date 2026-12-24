#!/usr/bin/env bash
# Builds VaultTube-<version>-x86_64.AppImage from a published linux-x64 folder, bundling libmpv.
# Usage: build-appimage.sh <version> <publish-dir> <out-dir>   (needs libmpv2 installed, plus curl)
set -euo pipefail
VERSION="$1"; PUBLISH="$(realpath "$2")"; OUT="$(realpath -m "$3")"
HERE="$(cd "$(dirname "$0")" && pwd)"
WORK="$(mktemp -d)"; trap 'rm -rf "$WORK"' EXIT
export APPIMAGE_EXTRACT_AND_RUN=1   # CI machines have no FUSE
cd "$WORK"

APPDIR="$WORK/AppDir"
mkdir -p "$APPDIR/usr/lib/vaulttube" "$APPDIR/usr/lib" "$APPDIR/usr/share/icons/hicolor/256x256/apps"
cp -a "$PUBLISH"/. "$APPDIR/usr/lib/vaulttube/"
chmod 755 "$APPDIR/usr/lib/vaulttube/VaultTube"
# Optional .NET tracing helper: it needs liblttng-ust, which isn't installed anywhere by default, and linuxdeploy
# would stop on it. Nothing in VaultTube uses it.
rm -f "$APPDIR/usr/lib/vaulttube/libcoreclrtraceptprovider.so"
cp "$HERE/vaulttube.png" "$APPDIR/vaulttube.png"
cp "$HERE/vaulttube.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/vaulttube.png"
cp "$HERE/vaulttube.desktop" "$APPDIR/vaulttube.desktop"

cat > "$APPDIR/AppRun" <<'RUN'
#!/bin/sh
HERE="$(dirname "$(readlink -f "$0")")"
export LD_LIBRARY_PATH="$HERE/usr/lib:${LD_LIBRARY_PATH:-}"
exec "$HERE/usr/lib/vaulttube/VaultTube" "$@"
RUN
chmod 755 "$APPDIR/AppRun"

# Pull libmpv and everything it needs into the AppDir (linuxdeploy skips libraries every system has).
curl -fsSL -o linuxdeploy "https://github.com/linuxdeploy/linuxdeploy/releases/download/continuous/linuxdeploy-x86_64.AppImage"
chmod +x linuxdeploy
MPV_LIB="$(ldconfig -p | awk '/libmpv\.so\.2 /{print $NF; exit}')"
[ -n "$MPV_LIB" ] || { echo "libmpv.so.2 not found: install libmpv2" >&2; exit 1; }
./linuxdeploy --appdir "$APPDIR" --library "$MPV_LIB"

curl -fsSL -o appimagetool "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage"
chmod +x appimagetool
mkdir -p "$OUT"
ARCH=x86_64 ./appimagetool "$APPDIR" "$OUT/VaultTube-${VERSION}-x86_64.AppImage"
