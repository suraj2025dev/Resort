#!/usr/bin/env bash
# Build the site and push it to the VPS. Run from the repository root on your own computer:
#   deploy/deploy.sh godvalley@<server-ip>
# Needs the .NET 10 SDK, rsync and SSH access as the godvalley user (see deploy/README.md).
set -euo pipefail

TARGET="${1:?Usage: deploy/deploy.sh godvalley@<server>}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RELEASE="$(date -u +%Y%m%d%H%M%S)"
OUT="$ROOT/publish"

echo "==> Publishing"
rm -rf "$OUT"
dotnet publish "$ROOT/src/GodValley.Web" -c Release -o "$OUT" --nologo

echo "==> Uploading release $RELEASE"
rsync -az --delete --exclude 'wwwroot/uploads/' "$OUT/" "$TARGET:/opt/godvalley/releases/$RELEASE/"

echo "==> Switching to the new release and restarting"
ssh "$TARGET" bash -s "$RELEASE" < "$ROOT/deploy/activate-release.sh"
