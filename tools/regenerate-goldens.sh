#!/usr/bin/env bash
# Rewrite the renderer golden references from the current PageCurlRenderer.
# Never run automatically: review every changed PNG before committing it.
# The runner exits nonzero after regenerating so this is never a test pass.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${PAGECURL_DOTNET:-dotnet}"
TARGET="${1:-$ROOT/tests/PageCurl.Maui.Tests/Golden}"
if [[ $# -gt 1 ]]; then
  printf 'Usage: %s [absolute-output-directory]\n' "$0" >&2
  exit 2
fi
mkdir -p "$TARGET"
TARGET="$(cd "$TARGET" && pwd -P)"
set +e
PAGECURL_REGENERATE_GOLDENS="$TARGET" "$DOTNET" run \
  --project "$ROOT/tests/PageCurl.Maui.Tests/PageCurl.Maui.Tests.csproj" \
  -c Release -f net10.0 -p:TargetFrameworks=net10.0 2>&1 | tee "$TARGET/.regenerate.log"
set -e
if ! grep -q "Regenerated [0-9]* golden references in $TARGET" "$TARGET/.regenerate.log"; then
  rm -f "$TARGET/.regenerate.log"
  printf 'Golden regeneration did not complete.\n' >&2
  exit 1
fi
rm -f "$TARGET/.regenerate.log"
printf 'Regenerated golden references in %s\n' "$TARGET"
