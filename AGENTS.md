# PageCurl.Maui repository guidance

## Before editing

- Read `README.md` and the relevant page under `docs/`.
- Preserve the boundary between `PageCurl.Core`, `PageCurl.Maui`, and the demo.
- For build failures, obtain completed command output and classify the first actual error before editing source.
- Use explicit target frameworks for platform builds.

## Design boundaries

- Keep geometry and interaction code free of MAUI, SkiaSharp, dispatcher, and device dependencies.
- Avoid per-frame allocations and unbounded mesh growth.
- Treat supplied `SKImage` values as caller-owned.
- Keep gesture and accessibility commands on the same page-completion path.
- Add deterministic regression coverage for behavior changes.

## Validation routing

- Use the `pagecurl-maui-validation` skill for PageCurl changes, build failures, CI changes, workload issues, rendering checks, and device validation.
- Use the `pagecurl-showcase-checks` skill for demo presentation, page copy, accessibility labels, and computer-control journeys.
- Run the dependency-free core test runner for geometry and interaction changes.
- Run the neutral MAUI build for adapter and packaging changes.
- Use explicit Android, iOS, or Mac Catalyst targets for platform changes.
- Use `tools/ios-smoke.sh` for iOS simulator evidence.

## Project documentation

- Update the relevant `docs/` page when architecture, platform notes, testing strategy, or release gates change.
- Do not duplicate the full validation command list in this file.
- Keep validation records limited to evidence from completed runs.

## Delegating to other AI agents

- Use the `ai-delegation` skill for routes, models and CLI flags.
- Keep with the lead: the `PageCurl.Core` / `PageCurl.Maui` boundary, per-frame allocation and mesh budgets, gesture and accessibility completion paths, packaging and releases, and all device or simulator validation.
- Briefs name the check from the `pagecurl-maui-validation` matrix that fits the change (usually the core test runner) and pipe its output through `2>&1 | tail -20`. Delegates don't run `tools/ios-smoke.sh` or native fixtures.
