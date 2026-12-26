#!/usr/bin/env bash
# Fails when a model has changes that no migration captures, or when a migration takes away what the version before still
# uses. Run it before committing a model change, as CI does. Arguments go to dotnet: CI passes `--configuration Release
# --no-build` after its own build.
set -euo pipefail
# shellcheck source=ef.sh
source "$(dirname "$0")/ef.sh"

[[ $# -gt 0 ]] || { dotnet build "$startup" --nologo -v quiet >/dev/null; set -- --no-build; }
status=0
for context in $contexts; do
  if answer=$(ef has-pending-model-changes --context "$context" "$@" 2>&1); then
    echo "ok       $context"
  else
    printf 'FAILED   %s: backend/scripts/add-migration.sh <Name> adds a missing migration\n%s\n' "$context" "$answer"
    status=1
  fi
done

# The migrations run while the version before still serves, for some minutes, and that version comes back when the new one
# doesn't start. So one release stops using a column or a table, and a later one takes it away, with this line above the
# statement: `// Safe since 1.2.0`, the earlier release that no longer needs it. Migrations from before this rule are left out.
earlier=$(grep '^## ' ../CHANGELOG.md | tail -n +2 | sed -n 's/^## \([0-9][0-9.]*\).*/\1/p' | tr '\n' ' ')
migrations=$(find "$app.Infrastructure/Migrations" -name '2*.cs' ! -name '*.Designer.cs' | awk -F/ '$NF > "20261223070000"' | sort)
# shellcheck disable=SC2086 # one word per file
[[ -z "$migrations" ]] || awk -v earlier=" $earlier" '
  function type(name) { return match($0, "[ (]" name ": \"[^\"]*\"") ? substr($0, RSTART + length(name) + 4, RLENGTH - length(name) - 5) : "" }
  BEGIN { RS = ";" }                  # a statement at a time, with the comment above it
  FNR == 1 { up = 0 }
  /void Up\(/ { up = 1 }
  /void Down\(/ { up = 0 }
  !up { next }
  {
    since = match($0, /\/\/ Safe since [0-9.]*[0-9]/) ? substr($0, RSTART + 14, RLENGTH - 14) : ""
    gsub(/\/\/[^\n]*/, ""); gsub(/[ \t\r\n]+/, " "); sub(/^[ {}]+/, "")
    sql = toupper($0); was = type("oldType"); is = type("type")
    if (!($0 ~ /\.(DropTable|DropColumn|RenameTable|RenameColumn)\(/ ||
          $0 ~ /\.AlterColumn/ && $0 ~ /[ (]nullable: false/ && $0 ~ /oldNullable: true/ ||
          $0 ~ /\.AlterColumn/ && was != "" && was != is && !(was ~ /^character varying/ && is ~ /^(character varying|text)/) ||
          sql ~ /DROP (TABLE|COLUMN) / || sql ~ /SET NOT NULL/ || sql ~ /ALTER TABLE .* RENAME / && sql !~ / RENAME CONSTRAINT /)) next
    if (since != "" && index(earlier, " " since " ")) next
    found = 1
    printf "FAILED   %s: %s\n", FILENAME, substr($0, 1, 200)
    print since == "" ? "         The version before still uses this. Stop using it in one release and take it away in a later one, with the line" \
      " `// Safe since <the earlier release>` above it." : "         " since " has to be a release before the newest section of CHANGELOG.md."
  }
  END { exit found }' $migrations || status=1
exit $status
