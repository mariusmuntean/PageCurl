# Rapid scene switching — 6 October 2026

The later [queued-input review](../queued-scene-switching-2026-10-06/README.md)
found additional delays this run did not measure: waiting before the scene
handler begins and waiting for a freshly visible GL view to paint. This record
retains the original measurements and their scope.

The reported lag reproduces with automated native input timing. The previous
single Single-to-Spread check missed the worst case: switching away from
Backside 80 ms into a turn delayed the next UI dispatch by 319.4 ms, including
four unnecessary captures taking 276.6 ms.

## Changes and regression evidence

- A live-page refresh now records its content revision before waiting for an
  interaction. Hiding, replacing or reconnecting the content invalidates that
  request before it can capture the outgoing page. The
  [neutral regression failed before the fix](neutral-red.log); it now covers
  hiding and immediate hide/re-entry.
- Idle cancellation no longer invalidates the surface. A native test observed
  a redundant paint before the fix and requires zero afterwards.
- Backside reuses its two page views while the navigation index is unchanged,
  including scene re-entry and presentation settings. Navigation and resource
  recreation still replace them. The native reference-identity regression
  [failed before this change](native-before.log).
- Automatic refreshes coalesce invalidations for 16 ms after yielding, allowing
  scene presentation and input before synchronous native rasterization. The
  [ordering regression failed in 12 of 16 cases](scheduling-red.log) before
  this change. Explicit refresh has no added scheduling delay.

The Apple snapshot method still includes recent screen changes, retains native
pixel density and uses the same sRGB/premultiplied-alpha conversion. No mesh
resolution, texture sampling, material constraint, allocation assertion or
existing acceptance threshold changed. Apple documents that disabling
[afterScreenUpdates](https://developer.apple.com/documentation/uikit/uiview/drawhierarchy(in:afterscreenupdates:))
can omit recent changes; that shortcut was not used.

## Native measurement

The fixture switches Single → Spread → Content → Backside → Single with four
timings: in the same event-loop turn as starting an animated command, 16 ms
later, 80 ms later, and immediately after completion. Every outgoing controller
must be idle after selection. Capture count/time and handler/next-dispatch
latency are recorded separately. The existing five-rendered-frame gesture
release/switch check remains, with its original 150/250 ms limits.

| Run | Mean next dispatch | Range across 16 switches | Result |
| --- | ---: | ---: | --- |
| [Before fixes](native-before.log) | 164.5 ms | 37.1–319.4 ms | Targeted regressions fail |
| [Revision, cancellation and view reuse](native-first-iteration.log) | 117.7 ms | 15.4–205.6 ms | All native suites pass |
| [Automatic capture scheduling](native-second-iteration.log) | 34.8 ms | 15.1–83.4 ms | All suites and 16 ordering checks pass |
| [Final repeat](native-final.log) | 32.1 ms | 13.6–89.3 ms | All 79 native assertions pass |

These are local Mac Catalyst Debug samples at a 1728 by 1000 window, not a
hardware certification or a guarantee of frame rate. Scheduling improves the
response before capture; it does not make the underlying native rasterization
free. Cold snapshot readiness still depends on layout and capture.

## Test integrity

The faster sequence exposed a fixture snapshotter returning the same owned
image to multiple concurrent requests. One request could dispose another's
image and crash the native host. The suspended provider now suspends only its
first request and creates independently owned images for subsequent captures.
This was a test-provider defect, not evidence of a production image-lifetime
defect. Stale-result and failure assertions remain intact.

The later reduced-motion journey now waits for the requested Next button after
the benchmark advances navigation, rather than assuming capture completes
within 300 ms. The live-view probe likewise awaits attachment and layout before
explicit capture, as required by the snapshot contract. Full navigation,
endpoints, animations, layout, color/alpha, cancellation and failure checks remain.

## Follow-up: intermittent ordering failure (2026-12-05)

CI run 47539389452 (`bef6e92`, attempt 1) failed "Single->Spread automatic
capture blocked scene dispatch (0)" and run 47542793358 (`24c89e6`) failed
"Spread->Content ... (-1)", each with `captures=1` (35.6 and 32.6 ms) and a
96-107 ms next dispatch; earlier runs passed. The first failure predates R3,
so the single-pass capture did not cause it.

Finding: test timing, not a library defect. The check probes the next
dispatch with `Task.Delay(1)`, while automatic refreshes wait `Task.Yield()`
plus `Task.Delay(16)`. Both are .NET timers, delivered through the thread
pool. Locally the probe fires about 1.3 ms after the click handler and all
16 checks pass in six runs (three unmodified during heavy CPU load, three
with timestamp logging only). In an
uncommitted probe build that kept the thread pool busy for 40 ms after each
click, four of the 16 checks failed with the CI signature (`captures=1` or
`2`, about 33 ms each): the captures started 40-74 ms after the click, so the
library still waited its full delay, but the probe's 1 ms timer was serviced
after the library's 16 ms timer. A loaded CI runner can delay timer delivery
the same way. The library's capture continuation is posted to the UI thread
behind work already queued there.

Not changed: replacing the probe with a timer-free dispatch (`Task.Yield()`)
would no longer detect a capture scheduled 1-15 ms after the switch, which
loosens the check. The check and its condition stay as they are, and the
failure can recur on a slow runner. Locally, the unrelated reader
accessibility-traversal journey also failed in all seven runs on this Mac;
CI passes it.

## Follow-up: hosted timing failures at f0c60fc (2026-12-08)

Four hosted attempts on `perf-and-samples` after the merge `f0c60fc`
(disconnect fix `35ada6f` and `PreferHighRefreshRate` `cd56e50`; the later
commits change only documentation) failed the native timing checks: run
48055309559 attempt 1 "First open of Book exceeded the scene-switch budget:
handler=83.3 dispatch=277.9", attempt 2 "Queued spread switch ... (40)", run
48108233892 "Queued Single->Spread switch ... (80)" and run 48110030910
"Queued spread switch ... (0)". The number in parentheses is the injected
delay in ms before the queued click (0, 8, 16, 24, 40 or 80), not a budget.
The budgets are unchanged: queue and handler below 150 ms, next dispatch and
first paint below 250 ms; Book's first open, handler below 150 ms and dispatch
below 250 ms.

Finding: hosted runner noise, not a regression. No code or budget changed.

- **Same failures before the merge.** On 2026-12-06 and 07, 11 of 46 hosted
  attempts that reached the fixture failed a scene-switch timing or ordering
  check. On
  2026-12-07 four of seven did: `7d0dd1a` (24), `8edb1c0` attempt 1 (40), and
  the last two commits before the merge, `8b40445` (Page back, 16) and
  `92a8ab4` "First open of Book ... handler=80.4 dispatch=360.7", which were
  not rerun. After the merge, four of five attempts failed; attempt 3 of run
  48055309559 passed every native assertion with the merged code before the
  job was cancelled at the iOS build.
- **Distributions match on CI.** Across the hosted logs, the median queued
  Spread->Single first paint is 55.8 ms before (76 samples, maximum 563.2 ms)
  and 56.1 ms after (24 samples, maximum 302.2 ms); the median next dispatch is
  49.0 and 56.0 ms. The failing samples are single outliers next to medians of
  35-60 ms in the same run, for example queue 115.3 ms and first paint
  272.7 ms at delay 0 in run 48110030910.
- **The runner is the variable.** The fixture's 1 ms `Task.Delay` probe
  (`FIXTURE_TIMERS mode=start`) took a mean of 12-60 ms (maximum 24-223 ms)
  on hosted runs before and after the merge, against 1.2-1.6 ms on this Mac.
- **ABBA on this Mac, no difference.** Release fixtures of `92a8ab4` (A, same
  library, demo and fixture code as `8edb1c0`) and `f0c60fc` (B), both with
  only the snapshot-capture suite removed (display EDR headroom on this Mac;
  uncommitted), run alternately 16 times (ABBA x4, 1-minute load 3.2-4.9,
  another session using the Mac):

  | Measurement (median, ms) | A `92a8ab4` | B `f0c60fc` |
  | --- | ---: | ---: |
  | Queued Spread->Single first paint (48 each) | 28.4 | 28.1 |
  | Queued Spread->Single next dispatch | 27.9 | 28.1 |
  | Queued Single->Spread next dispatch (48 each) | 27.4 | 27.4 |
  | Queued Single->Content next dispatch (48 each) | 27.4 | 27.5 |
  | Queued capture switch first paint (8 each) | 60.1 | 61.3 |
  | Spread first open, handler / dispatch (8 each) | 29.6 / 72.0 | 29.9 / 72.5 |
  | Book first open, handler / dispatch (8 each) | 35.7 / 114.8 | 37.2 / 119.1 |
  | scene-switch-timing suite wall time (8 each) | 5847 | 5851 |

  Book's dispatch on A ranges 96.7-127.0 ms (two fast runs at 97), on B
  115.9-127.5 ms. All 16 runs passed every timing check; each failed only the
  reader accessibility traversal, which fails on this Mac at every commit.
- **The merged code is off the switch path.** The Apple `RemovePlatformChild`
  is unchanged; the frame-rate cap is read once per settle start; the
  Benchmark overlay line is built only while the performance overlay is shown
  (the Benchmark scene or the performance switch), which these checks never
  open.

The checks stay strict and can keep failing on a slow hosted runner. Options
for the maintainer: report the hosted results without failing the job (keeping
them strict locally and on dispatch), retry only the timing suites once on a
hosted failure, or judge hosted timing by the per-run median against the budget
while keeping single-sample checks locally.

Decision (maintainer, 2026-12-08): judge hosted pull-request runs by the
per-run median against the unchanged budgets, keep every sample strict
locally and on manual dispatch, log every over-budget sample, and log a
first open's over-budget sample as a hosted-only warning. See the
[hosted timing policy](../../testing.md#hosted-timing-policy).

## Completed validation

Environment: .NET SDK 10.0.401, workload set 10.0.401.1, MAUI 10.0.110,
SkiaSharp 4.150.1 and Xcode 27.0. Apple version checking stayed enabled.
Commands follow the [repository validation skill](../../../.claude/skills/pagecurl-maui-validation/SKILL.md).

- [Core Release: 12 groups passed](core-tests.log), including warmed allocation guards.
- [Neutral MAUI Release: 5 groups passed](maui-tests.log).
- Native Mac Catalyst: both implementation iterations passed the complete
  bounded fixture, including all scenes and both layouts. The final repeat
  passed all 79 assertions. The [native build passed](native-build.log), with
  the existing deprecated Xamarin Settings.plist warning and no source errors.
- [Android Release demo build passed](android-build.log), zero warnings/errors.
- [Mac Catalyst Release demo build passed](maccatalyst-build.log), no source
  errors and the same deprecated Settings.plist warning.
- [Documentation build and link/anchor/publication checks passed](docs-build.log),
  zero warnings/errors.

No computer control was needed for this investigation. The actual native demo
and linked event handlers ran in the assertion host at controlled timing.
Physical-device performance, Windows runtime and hosted CI for the current
changes remain unverified.
