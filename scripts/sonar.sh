#!/usr/bin/env bash
# Pipeline step: builds, tests with coverage and sends C# and Angular results to SonarQube in one analysis.
# Needs SONAR_HOST_URL and SONAR_TOKEN. Optional: SONAR_PROJECT_KEY, and SONAR_WAIT=true to fail the step when the quality gate fails.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${SONAR_HOST_URL:?}" "${SONAR_TOKEN:?}"
root=$PWD
export PATH="$PATH:$HOME/.dotnet/tools"
command -v dotnet-sonarscanner >/dev/null || dotnet tool install --global dotnet-sonarscanner

(cd angular && npm ci && npm run lint && npm test && npm run build)
(cd templates/portal/web && npm install --no-audit --no-fund && npm run lint && npm test)

dotnet-sonarscanner begin /k:"${SONAR_PROJECT_KEY:-enterprise-platform}" /d:sonar.host.url="$SONAR_HOST_URL" /d:sonar.token="$SONAR_TOKEN" \
  /d:sonar.projectBaseDir="$root" \
  /d:sonar.qualitygate.wait="${SONAR_WAIT:-false}" \
  /d:sonar.cs.opencover.reportsPaths="$root/dotnet/TestResults/**/coverage.opencover.xml" \
  /d:sonar.javascript.lcov.reportPaths="$root/angular/coverage/ui-kit/lcov.info,$root/templates/portal/web/coverage/sample-portal/lcov.info" \
  /d:sonar.exclusions="**/node_modules/**,**/dist/**,**/coverage/**,**/artifacts/**,**/bin/**,**/obj/**" \
  /d:sonar.test.inclusions="**/*.spec.ts" \
  /d:sonar.coverage.exclusions="**/*.spec.ts,**/eslint.config.mjs,scripts/**,deploy/**"
rm -rf dotnet/TestResults
dotnet build dotnet/Platform.slnx --no-incremental -v quiet --nologo
dotnet test dotnet/tests/Platform.Tests --no-build --results-directory dotnet/TestResults \
  --collect "XPlat Code Coverage;Format=opencover"
dotnet-sonarscanner end /d:sonar.token="$SONAR_TOKEN"
