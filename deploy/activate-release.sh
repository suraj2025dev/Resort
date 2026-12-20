#!/usr/bin/env bash
# Runs on the server as the godvalley user: points /opt/godvalley/current at a release,
# restarts the site, checks it answers, and rolls back if it doesn't. Keeps the last 5 releases.
set -euo pipefail
RELEASE="${1:?release name}"
BASE=/opt/godvalley
NEW="$BASE/releases/$RELEASE"
[[ -f "$NEW/GodValley.Web.dll" ]] || { echo "Release $NEW is missing GodValley.Web.dll" >&2; exit 1; }

PREVIOUS="$(readlink -f "$BASE/current" 2>/dev/null || true)"
ln -sfn "$NEW" "$BASE/current.tmp" && mv -Tf "$BASE/current.tmp" "$BASE/current"
sudo /usr/bin/systemctl restart godvalley

echo "Waiting for the site to answer..."
for _ in $(seq 1 30); do
  if curl -fsS -o /dev/null http://127.0.0.1:5000/; then
    echo "Release $RELEASE is live."
    ls -1dt "$BASE"/releases/*/ | tail -n +6 | xargs -r rm -rf
    exit 0
  fi
  sleep 3
done

echo "!! The site did not come up. Recent log:" >&2
journalctl -u godvalley -n 40 --no-pager 2>/dev/null || sudo /usr/bin/systemctl status godvalley --no-pager || true
if [[ -n "$PREVIOUS" && -d "$PREVIOUS" && "$PREVIOUS" != "$NEW" ]]; then
  echo "Rolling back to $PREVIOUS" >&2
  ln -sfn "$PREVIOUS" "$BASE/current.tmp" && mv -Tf "$BASE/current.tmp" "$BASE/current"
  sudo /usr/bin/systemctl restart godvalley
fi
exit 1
