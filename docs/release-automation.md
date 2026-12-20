# Release automation

## Cut a release

1. Bump `VersionPrefix` in `Directory.Build.props` and add
   `docs/releases/X.Y.Z.md` with the changes, validation evidence and known limits.
2. Commit and push `master`, then push tag `vX.Y.Z`. The tag and package version
   must match; the workflow checks both before requesting NuGet credentials.
3. The `Release` workflow (`.github/workflows/release.yml`) calls the reusable
   `Verify` workflow. After all four Verify jobs pass, the `nuget` job waits for
   approval of the GitHub `release` environment.
4. Approve the deployment in GitHub Actions. The workflow validates the
   distribution, exchanges GitHub OIDC for a short-lived NuGet API key, then
   pushes Core and MAUI `.nupkg` and `.snupkg` files in that order.
5. `tools/test-published-package-consumer.sh` retries for up to ten minutes while
   NuGet indexes the release. It uses an empty package cache and nuget.org as the
   only source, builds and runs the consumer, checks the exact restored identities,
   and compares every original package entry with the validated distribution.
6. Only after that consumer passes does the workflow create or update the GitHub
   release and attach all four files. A failed run can be re-run: NuGet pushes use
   `--skip-duplicate`, and existing GitHub release assets are replaced.

Documentation publication remains a separate maintainer step:

```bash
bash tools/publish-docs.sh
```

The source repository's token cannot push to the separate `PageCurl-docs`
repository. Check that repository's Pages run before claiming the site is live.

## Trusted publishing and protection

The NuGet policy is at <https://www.nuget.org/account/trustedpublishing> (no
hyphen in `trustedpublishing`). The `PageCurl release` policy mirrors Simple3D:

- Package owner: `marius.muntean`.
- Scope: **Push new packages and package versions** only.
- Subjects: `PageCurl.Core` and `PageCurl.Maui` (explicit package IDs).
- GitHub owner/repository: `mariusmuntean/PageCurl`.
- Workflow file: `release.yml` (file name only).
- Environment: `release`.

The GitHub `release` environment requires review by `mariusmuntean` and allows
deployments only from tags matching `v*`. Only the `nuget` job has
`id-token: write`; it requests the key after Verify, shortly before publishing.
No long-lived NuGet API key is stored in GitHub. `NuGet/login` is pinned to the
same v1 commit used by Simple3D-Maui.

## Browser automation runbook

These are the lessons from the 2026-12-20 NuGet upload and policy setup.

### Attach to the maintainer's default Edge

Do not spend time on CDP port 9222. The running Edge returned HTTP 404 for
`/json/version` and 403 for the WebSocket route. Use the Playwright extension in
the default profile instead:

1. Install the **Playwright Extension** in that Edge profile.
2. In its extension details, enable **Allow access to file URLs**. Without this,
   uploads fail with `DOM.setFileInputFiles: Not allowed`.
3. Attach with the executable path set. macOS privacy protections otherwise make
   the CLI report that the extension is missing even when it is installed:

```bash
PLAYWRIGHT_MCP_EXECUTABLE_PATH="/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge" \
  /opt/homebrew/bin/playwright-cli -s=edge-extension attach --extension=msedge
```

Changing extension settings can drop the session; re-run the same attach command.
An Edge window warning about `--disable-blink-features=AutomationControlled` and
using `~/.playwright-profiles/edge` is a separate Playwright profile, not the
maintainer's default profile.

### Drive pages and upload files

- Capture a fresh snapshot after every navigation. Snapshot refs such as `e65`
  and `f2e65` are not stable across pages.
- Some NuGet collapse/submit controls time out in Playwright's stability check.
  Inspect the element, then use one DOM click through `run-code`; do not repeat
  the same failing click.
- Knockout-bound fields may show a DOM value while their model is still empty.
  After `fill`, explicitly `dispatchEvent("change")` and inspect the model or
  validation message before submitting. This was required for the trusted-
  publishing package-subjects textarea.
- NuGet's package input is hidden (`display: none`), so direct `setInputFiles`
  times out. Click **Browse for package**, then run:

```bash
/opt/homebrew/bin/playwright-cli -s=edge-extension upload /absolute/path/package.nupkg
```

- Playwright restricts uploads to its workspace roots by default. Stage temporary
  files under `.playwright-cli/upload/` inside the checkout, then remove them.
- The NuGet input accepts one file at a time. Upload each `.nupkg`, verify its
  ID/version/owner, submit it, then upload the matching `.snupkg`.

### Interpret publication results correctly

- A live package page and a successful symbols upload do not mean restore or
  symbol-server indexing has finished. `NU1102` with the previous version as
  nearest means wait and retry; symbols can take up to an hour.
- NuGet adds `.signature.p7s` to downloaded packages, so raw SHA256 hashes differ
  from the CI files. Compare ZIP entries instead: every original entry should be
  byte-identical, with only the repository signature added.
- When finished, detach and remove local automation output:

```bash
/opt/homebrew/bin/playwright-cli -s=edge-extension detach
rm -rf .playwright-cli
```

`.playwright-cli/` is gitignored; do not commit snapshots, logs or package copies.
