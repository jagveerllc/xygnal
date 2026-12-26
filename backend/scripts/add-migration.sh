#!/usr/bin/env bash
# Adds an EF Core migration to every context whose model has changes: backend/scripts/add-migration.sh <PascalCaseName>
# One migration per change. If main gained migrations meanwhile, delete yours (both files), take main's model snapshot, and
# run this again, so that yours comes last. A migration only adds: check-migrations.sh says how to take something away.
set -euo pipefail
if [[ $# -ne 1 || ! $1 =~ ^[A-Z][A-Za-z0-9]+$ ]]; then
  echo "usage: $0 <PascalCaseName>, such as ProfilePictures" >&2
  exit 2
fi
# shellcheck source=ef.sh
source "$(dirname "$0")/ef.sh"

dotnet build "$startup" --nologo -v quiet >/dev/null
for context in $contexts; do
  if ef has-pending-model-changes --context "$context" --no-build >/dev/null 2>&1; then
    echo "$context: no changes"
  else
    ef add "$1" --context "$context" --no-build
  fi
done
