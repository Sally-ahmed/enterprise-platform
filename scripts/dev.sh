#!/usr/bin/env bash
# Starts all services and the portal API on this machine with SQLite and a user switcher. Ctrl+C stops everything.
# Then, in another terminal: cd templates/portal/web && npm start   ->  http://localhost:4200
set -euo pipefail
cd "$(dirname "$0")/.."
export ASPNETCORE_ENVIRONMENT=Development
dotnet build dotnet/Platform.slnx -v quiet --nologo
trap 'kill $(jobs -p) 2>/dev/null' EXIT
for project in dotnet/services/*Service templates/portal/api; do
  mkdir -p "$project/.data"
  (cd "$project" && exec dotnet run --no-build --no-launch-profile) &
done
wait
