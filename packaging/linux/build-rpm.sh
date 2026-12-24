#!/usr/bin/env bash
# Builds vaulttube-<version>-1.x86_64.rpm from a published linux-x64 folder.
# Usage: build-rpm.sh <version> <publish-dir> <out-dir>   (needs rpmbuild)
set -euo pipefail
VERSION="$1"; PUBLISH="$(realpath "$2")"; OUT="$(realpath -m "$3")"
HERE="$(cd "$(dirname "$0")" && pwd)"
TOP="$(mktemp -d)"; trap 'rm -rf "$TOP"' EXIT
mkdir -p "$TOP"/{BUILD,RPMS,SOURCES,SPECS,SRPMS} "$OUT"
rpmbuild -bb "$HERE/vaulttube.spec" \
  --define "_topdir $TOP" \
  --define "vt_version $VERSION" \
  --define "vt_publish $PUBLISH" \
  --define "vt_dir $HERE"
cp "$TOP"/RPMS/x86_64/vaulttube-"$VERSION"-1.x86_64.rpm "$OUT/"
