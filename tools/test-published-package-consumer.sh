#!/usr/bin/env bash
# Verify a fresh PackageReference consumer using only the public NuGet.org feed.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${PAGECURL_DOTNET:-dotnet}"
if [[ $# -lt 1 || $# -gt 2 ]]; then
  printf 'Usage: %s <version> [validated-distribution-directory]\n' "$0" >&2
  exit 2
fi
VERSION="$1"
DISTRIBUTION="${2:-}"
SCRATCH="$(mktemp -d "${TMPDIR:-/tmp}/pagecurl-published-consumer.XXXXXX")"
trap 'rm -rf "$SCRATCH"' EXIT
mkdir -p "$SCRATCH/consumer"
cp "$ROOT/tests/PageCurl.Package.Tests/Consumer.csproj" "$ROOT/tests/PageCurl.Package.Tests/Program.cs" "$SCRATCH/consumer/"
cp "$ROOT/global.json" "$SCRATCH/global.json"
python3 - "$SCRATCH/consumer/Consumer.csproj" "$VERSION" <<'PY'
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

project = Path(sys.argv[1])
version = sys.argv[2]
tree = ET.parse(project)
reference = tree.find('.//PackageReference[@Include="PageCurl.Maui"]')
if reference is None:
    sys.exit('Consumer is missing the PageCurl.Maui PackageReference')
reference.set('Version', version)
tree.write(project, encoding='utf-8', xml_declaration=True)
PY
cat > "$SCRATCH/NuGet.Config" <<'EOF'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF
export MSBuildEnableWorkloadResolver=false
attempt=1
while true; do
  /bin/rm -rf "$SCRATCH/packages" "$SCRATCH/consumer/obj"
  printf 'Restore attempt %d from NuGet.org only\n' "$attempt"
  if "$DOTNET" restore "$SCRATCH/consumer/Consumer.csproj" \
    --configfile "$SCRATCH/NuGet.Config" \
    --packages "$SCRATCH/packages" \
    --no-cache \
    -p:TargetFrameworks=net10.0; then
    break
  fi
  if [[ "$attempt" -ge 10 ]]; then
    printf 'Package %s did not become restorable after %d attempts.\n' "$VERSION" "$attempt" >&2
    exit 1
  fi
  sleep 60
  attempt=$((attempt + 1))
done
"$DOTNET" build "$SCRATCH/consumer/Consumer.csproj" -c Release --no-restore -p:TargetFrameworks=net10.0
"$DOTNET" "$SCRATCH/consumer/bin/Release/net10.0/Consumer.dll"
python3 - "$SCRATCH/consumer/obj/project.assets.json" "$VERSION" <<'PY'
import json
from pathlib import Path
import sys

assets = json.loads(Path(sys.argv[1]).read_text())
version = sys.argv[2].lower()
expected = {f'pagecurl.core/{version}', f'pagecurl.maui/{version}'}
actual = {name.lower() for name in assets.get('libraries', {})}
missing = expected - actual
if missing:
    sys.exit(f'Missing published identities: {sorted(missing)}')
print('PASS published identities: PageCurl.Core and PageCurl.Maui ' + sys.argv[2])
PY
if [[ -n "$DISTRIBUTION" ]]; then
  python3 - "$SCRATCH/packages" "$DISTRIBUTION" "$VERSION" <<'PY'
from pathlib import Path
import sys
import zipfile

cache = Path(sys.argv[1])
distribution = Path(sys.argv[2])
version = sys.argv[3]
for package in ('PageCurl.Core', 'PageCurl.Maui'):
    original = distribution / f'{package}.{version}.nupkg'
    package_dir = cache / package.lower() / version.lower()
    downloaded = list(package_dir.glob('*.nupkg'))
    if len(downloaded) != 1:
        sys.exit(f'Expected one downloaded package in {package_dir}, found {len(downloaded)}')
    with zipfile.ZipFile(original) as expected, zipfile.ZipFile(downloaded[0]) as actual:
        expected_names = set(expected.namelist())
        actual_names = set(actual.namelist())
        missing = expected_names - actual_names
        extra = actual_names - expected_names - {'.signature.p7s'}
        changed = [name for name in expected_names & actual_names if expected.read(name) != actual.read(name)]
        if missing or extra or changed:
            sys.exit(f'{package} payload differs: missing={sorted(missing)}, extra={sorted(extra)}, changed={changed}')
    print(f'PASS published payload {package}: original entries match; only the NuGet repository signature was added')
PY
fi
