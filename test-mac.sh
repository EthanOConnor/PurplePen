#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/src"
if [[ -n "${DOTNET:-}" ]]; then
  export PATH="$(dirname "$DOTNET"):$PATH"
fi
exec "${DOTNET:-dotnet}" test PurplePenViewModels.Tests/PurplePenViewModels.Tests.csproj -c Debug "$@"
