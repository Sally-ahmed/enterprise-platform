#!/usr/bin/env bash
# Builds every service and the sample portal as self-contained folders: no .NET, containers or web server needed on the target.
#   scripts/publish.sh linux-x64            one platform
#   scripts/publish.sh linux-x64 win-x64    both
set -euo pipefail
cd "$(dirname "$0")/.."
[ $# -gt 0 ] || set -- linux-x64
(cd angular && npm ci && npm run build)
(cd templates/portal/web && npm install --no-audit --no-fund && npm run build)
for rid in "$@"; do
  for project in dotnet/services/*Service templates/portal/api; do
    case $project in
      */api) name=sample-portal ;;
      *) name=$(basename "$project" Service | tr '[:upper:]' '[:lower:]') ;;
    esac
    out="artifacts/$rid/$name"
    rm -rf "$out"
    dotnet publish "$project" -c Release -r "$rid" --self-contained -o "$out" -v quiet --nologo
    rm -f "$out/appsettings.Development.json"
    if [ "$name" = sample-portal ]; then mkdir -p "$out/wwwroot" && cp -r templates/portal/web/dist/. "$out/wwwroot/"; fi
    echo "$out"
  done
done
