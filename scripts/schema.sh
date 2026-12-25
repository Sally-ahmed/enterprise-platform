#!/usr/bin/env bash
# Writes CREATE scripts for every database to deploy/database, for DBA review. No database connection is made.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
export ASPNETCORE_ENVIRONMENT=Development Files__Root="${TMPDIR:-/tmp}"
dotnet build dotnet/Platform.slnx -v quiet --nologo
for provider in Oracle SqlServer; do
  mkdir -p "deploy/database/$provider"
  for project in dotnet/services/*Service templates/portal/api; do
    [[ $project != *MonitorService ]] || continue # has no database
    case $project in */api) name=sample-portal ;; *) name=$(basename "$project" Service | tr '[:upper:]' '[:lower:]') ;; esac
    (cd "$project" && Database__Provider=$provider Database__ConnectionString="Data Source=unused" \
      dotnet run --no-build --no-launch-profile -- --schema-script "$root/deploy/database/$provider/$name.sql") > /dev/null
  done
done
