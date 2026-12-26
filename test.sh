#!/usr/bin/env bash
# The backend's and the web app's tests. CI (cloudbuild/ci.yaml) also checks the chart, the images and the whole stack.
set -euo pipefail

cd "$(dirname "$0")"
(
  cd backend
  dotnet build --configuration Release
  ./scripts/check-migrations.sh
  dotnet test --configuration Release --no-build
)
(
  cd spa/xygnal
  npm ci
  npm run lint
  npm run format:check
  npm run typecheck
  npm test -- --watch=false
  npm run build
)
