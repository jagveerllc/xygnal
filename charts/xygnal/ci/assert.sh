#!/usr/bin/env bash
# This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same.
# What the checks of a chart are written with: ci/checks.sh or ci/template-assertions.sh sources it. It renders with
# `helm template` and looks at the manifests, or at the error for values that the chart must refuse. Needs only helm, awk and grep.
set -euo pipefail

ci="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
chart="${ci%/*}"
app="${chart##*/}"
failures=0

ok() { printf 'ok    %s\n' "$1"; }
not_ok() {
  printf 'FAIL  %s\n' "$1"
  failures=$((failures + 1))
}
finish() {
  if ((failures > 0)); then
    echo "$failures assertion(s) failed"
    exit 1
  fi
  echo "All assertions passed"
}

# Release "t" in namespace "ns". base.yaml has what every install says; later values add to it.
render() { helm template t "$chart" --namespace ns -f "$ci/base.yaml" "$@"; }
# The same, but a failure prints nothing, and the assertions on it fail.
rendered() { render "$@" 2>/dev/null || true; }
# What an install tells the person who ran it.
notes() { helm install t "$chart" --namespace ns --dry-run=client -f "$ci/base.yaml" "$@" 2>&1 | sed -n '/^NOTES:/,$p' || true; }

# The document of this kind and name.   doc KIND NAME <<<"$manifests"
doc() {
  awk -v kind="$1" -v name="$2" '
    function flush() { gsub(/["\047]/, "", n); if (k == kind && n == name) printf "%s", buf; buf = ""; k = ""; n = ""; meta = 0 }
    /^---/ { flush(); next }
    { buf = buf $0 "\n" }
    /^kind: / { k = $2 }
    /^metadata:/ { meta = 1; next }
    meta && /^  name: / && n == "" { n = $2 }
    /^[^ #]/ { meta = 0 }
    END { flush() }'
}
# A Deployment or a NetworkPolicy.   deployment backend HELM-ARGS...
deployment() { rendered "${@:2}" | doc Deployment "t-$app-$1"; }
policy() { rendered --set networkPolicy.enabled=true "${@:2}" | doc NetworkPolicy "t-$app-$1"; }
# A variable of a Deployment, with its value or its Secret's key.   variable backend Accounts__Url HELM-ARGS...
variable() { deployment "$1" "${@:3}" | grep -A5 -- "- name: $2$" | awk 'NR > 1 && /- name: / { exit } { print }' || true; }
setting() { variable backend "$@"; }

# expect_has DESCRIPTION TEXT NEEDLE...: every needle is in the text.
expect_has() {
  local description=$1 text=$2 needle
  for needle in "${@:3}"; do
    if ! grep -qF -- "$needle" <<<"$text"; then
      not_ok "$description (missing: $needle)"
      return
    fi
  done
  ok "$description"
}
# expect_lacks DESCRIPTION TEXT NEEDLE...: no needle is in the text, which isn't empty.
expect_lacks() {
  local description=$1 text=$2 needle
  if [[ -z "$text" ]]; then
    not_ok "$description (nothing rendered)"
    return
  fi
  for needle in "${@:3}"; do
    if grep -qF -- "$needle" <<<"$text"; then
      not_ok "$description (unexpected: $needle)"
      return
    fi
  done
  ok "$description"
}
# expect_same DESCRIPTION EXPECTED ACTUAL
expect_same() {
  if [[ "$2" == "$3" ]]; then ok "$1"; else not_ok "$1 (expected: $2; got: $3)"; fi
}
# expect_refused DESCRIPTION MESSAGE HELM-ARGS...: rendering fails with this message.
expect_refused() {
  local description=$1 message=$2 output
  if output=$(render "${@:3}" 2>&1); then
    not_ok "$description (rendered without an error)"
  elif grep -qF -- "$message" <<<"$output"; then
    ok "$description"
  else
    not_ok "$description (the error doesn't say: $message)"
    tail -5 <<<"$output" | sed 's/^/      /'
  fi
}
