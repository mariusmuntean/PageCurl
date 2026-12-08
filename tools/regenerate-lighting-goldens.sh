#!/usr/bin/env bash
# Rewrite the shader-lighting golden references (plan item R7) from the current
# PageCurlRenderer's CPU raster lit path. The unlit references in
# tests/PageCurl.Maui.Tests/Golden are never touched by this script.
# Never run automatically: review every changed PNG before committing it.
# The runner exits nonzero after regenerating so this is never a test pass.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${PAGECURL_DOTNET:-dotnet}"
TARGET="${1:-$ROOT/tests/PageCurl.Maui.Tests/GoldenLighting}"
if [[ $# -gt 1 ]]; then
  printf 'Usage: %s [absolute-output-directory]\n' "$0" >&2
  exit 2
fi
mkdir -p "$TARGET"
TARGET="$(cd "$TARGET" && pwd -P)"
set +e
PAGECURL_REGENERATE_LIGHTING_GOLDENS="$TARGET" "$DOTNET" run \
  --project "$ROOT/tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj" \
  -c Release -f net10.0 -p:TargetFrameworks=net10.0 2>&1 | tee "$TARGET/.regenerate.log"
set -e
if ! grep -q "Regenerated [0-9]* lighting golden references in $TARGET" "$TARGET/.regenerate.log"; then
  rm -f "$TARGET/.regenerate.log"
  printf 'Lighting golden regeneration did not complete.\n' >&2
  exit 1
fi
rm -f "$TARGET/.regenerate.log"
printf 'Regenerated lighting golden references in %s\n' "$TARGET"
