#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/src"
if [[ -n "${DOTNET:-}" ]]; then
  export PATH="$(dirname "$DOTNET"):$PATH"
fi
exec "${DOTNET:-dotnet}" run --project AvPurplePen/AvPurplePen.csproj -c Debug "$@"
