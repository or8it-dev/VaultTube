#!/usr/bin/env bash
# Puts everything the manifest refers to next to it. Usage: prepare.sh <version> <publish-dir>
set -euo pipefail
VERSION="$1"; PUBLISH="$(realpath "$2")"
HERE="$(cd "$(dirname "$0")" && pwd)"
ID=io.github.or8it_dev.VaultTube
rm -rf "$HERE/app"; mkdir -p "$HERE/app"
cp -a "$PUBLISH"/. "$HERE/app/"
sed "s/^Icon=.*/Icon=$ID/; s/^Exec=.*/Exec=vaulttube %U/" "$HERE/../linux/vaulttube.desktop" > "$HERE/$ID.desktop"
sed -i "s#^StartupWMClass=.*#StartupWMClass=VaultTube#" "$HERE/$ID.desktop"
cp "$HERE/../linux/vaulttube.png" "$HERE/icon.png"
cp "$HERE/../linux/vaulttube.svg" "$HERE/icon.svg"
sed -i "s/@VERSION@/$VERSION/; s/@DATE@/$(date -u +%F)/" "$HERE/$ID.metainfo.xml"
