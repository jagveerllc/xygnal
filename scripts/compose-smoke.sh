#!/usr/bin/env bash
# Smoke test of a running compose stack: health, /api/config, the web app's index, a large bearer token through nginx and
# Kestrel, and what the logs leave out. Needs curl, jq and Docker. CI runs it (cloudbuild/ci.yaml) against the stack it
# starts; the signed-in checks are in test/e2e.
#
#   export COMPOSE_FILE=compose.yaml:test/e2e/compose.e2e.yaml
#   docker compose up --build --wait
#   scripts/compose-smoke.sh [http://localhost:8080]
set -euo pipefail

base=${1:-http://localhost:8080}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

check() {
  local what=$1 file=$2 filter=$3
  if jq -e "$filter" "$file" >/dev/null; then
    echo "ok    $what"
  else
    echo "FAIL  $what: $filter" >&2
    jq . "$file" >&2 || cat "$file" >&2
    exit 1
  fi
}

status=$(curl -s -o /dev/null -w '%{http_code}' "$base/health/ready")
[[ $status == 404 ]] || { echo "FAIL  /health/ready answered $status, not 404: it is for whoever runs the app" >&2; exit 1; }
echo "ok    the API's own checks aren't public"

curl -fsS "$base/api/config" >"$work/config.json"
check "sign-in through Accounts" "$work/config.json" '(.signIn.authority | length > 0) and .signIn.clientId == "xygnal"'
check "research is off" "$work/config.json" '.settings.ai.models == []'

curl -fsS "$base/" >"$work/index.html"
grep -q '<app-root' "$work/index.html"
echo "ok    the web app's index"

curl -fsS "$base/3rdpartylicenses.txt" >"$work/licenses.txt"
grep -q '^License: ' "$work/licenses.txt" || { echo "FAIL  /3rdpartylicenses.txt has no licenses" >&2; exit 1; }
echo "ok    the licenses of the web app's npm dependencies"

# The large header must reach auth (401), not be rejected by the proxy (400/431).
big=$(head -c 15000 /dev/zero | tr '\0' 'a')
status=$(curl -sS -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $big" "$base/api/workspaces")
if [[ $status != 401 ]]; then
  echo "FAIL  expected 401 for a 15 KB invalid bearer token, got $status" >&2
  exit 1
fi
echo "ok    a 15 KB invalid bearer token reaches authentication and is refused"

# Whoever reads the logs must not get what opens a calendar, an unsubscribe link or a picture. The API reads a path in any
# case, so every spelling counts.
secret="smoke-$$-$RANDOM$RANDOM"
for path in api/calendar api/Calendar api/unsubscribe api/UNSUBSCRIBE api/delivery/media api/Delivery/Media; do
  curl -sS -o /dev/null "$base/$path/$secret"
done
curl -sS -o /dev/null "$base/api/config?code=$secret"
docker compose logs --no-color --no-log-prefix >"$work/logs"
grep -q 'GET /api/config?\.\.\. ' "$work/logs" || { echo "FAIL  the web server's log has no line for /api/config" >&2; exit 1; }
if grep "$secret" "$work/logs" >&2; then
  echo "FAIL  a log has what a secret address ends with" >&2
  exit 1
fi
echo "ok    no log has a secret address, however it is spelled"
