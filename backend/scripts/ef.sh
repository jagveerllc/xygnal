# shellcheck shell=bash disable=SC2034 # read by the scripts that source this
# The start of add-migration.sh and check-migrations.sh: goes to backend/ and finds what EF Core works on. Every context has
# its migrations, with the snapshot of its model, under <App>.Infrastructure/Migrations. EF Core starts the program and ends it
# as soon as its services are known, so nothing connects to the database.
cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit
app=$(basename ./*.Infrastructure .Infrastructure)
startup=$(dirname "$(grep -l 'EntityFrameworkCore\.Design"' "$app".Api/*.csproj "$app".Infrastructure/*.csproj | head -1)")
export Database__Migrate=only Database__Host=none
contexts=$(find "$app.Infrastructure/Migrations" -name '*ModelSnapshot.cs' -exec basename {} ModelSnapshot.cs \; | sort)

ef() { dotnet ef migrations "$@" --project "$app.Infrastructure" --startup-project "$startup"; }

dotnet tool restore >/dev/null
