# Performance and samples plan — completion report (2026-12-07, updated 2026-12-08)

Report for the [performance and samples plan](2026-11-14-performance-and-samples.md)
on branch `perf-and-samples`. Every item was worked by a single agent, one at a
time. No person reviewed the code; tests, golden images, API compatibility
against 0.1.2 and the S5 benchmarks were the safety net. The report was
written before any device numbers existed; device checks on an iPhone 17 Pro,
an iPhone 12, a Galaxy S24 and a Mac followed
([device record](../validation/devices-2026-12/README.md)), and the
maintainer's decisions on them are under
[Device Gate decisions](#device-gate-decisions-2026-12-08). Benchmark results
below are from a Mac (Apple Silicon, CPU raster or the Mac Catalyst native
fixture) or hosted CI.

Version is 0.2.0 (`b43dcd5`). Nothing was published, tagged or released.

## Status per item

| Item | Status | Implementation | Shipped default |
| --- | --- | --- | --- |
| S1–S5 | done | 8b06fa1, 5db57ac, 6b7f1e2, 698d22e, 74f9d85 | – |
| S6 | done, not device-verified | f51bc61 | demo overlay |
| G1 | done | 1d23107 | strip tessellation available (`Adaptive`) |
| G2 | done | 03e4a8b | spread strips available |
| G3 | done | 7a06e75 | cone wedges available |
| G4 | done: maintainer kept default 2026-12-08 (Gate) | 79ba9a1 | `Auto` means Grid; opt in with `Tessellation = Adaptive` |
| R1 | done, not device-verified | 3958403 | idle pre-upload on |
| R2 | done: maintainer kept default 2026-12-08 (Gate for 120 Hz) | 094d5a0 | display clock on, `HighRefreshRateByDefault = false`; opt in with `PreferHighRefreshRate` |
| R3 | done, not device-verified | 24c89e6 | single-pass Apple snapshots on, resolution cap off |
| R4 | done, not device-verified | 242f758 | opt-in `UsePageCurl()`; GPU unless it fails |
| R5 | done, not device-verified | 8bc2a7a | Metal opt-in (`GpuApi`) |
| R6 | done: maintainer kept default 2026-12-08 (Gate) | e76c3ca | Auto stays OpenGL; opt in with `GpuApi = Metal` |
| R7 | done: maintainer kept default 2026-12-08 | 5467166 | Auto lighting stays per-vertex; opt in with `LightingQuality = Shader` |
| D1 | done | 3b2d0b6 | demo: 1 GPU surface at launch (was 4) |
| D2 | done, not device-verified | 64f6afe | Video caption states a turn shows a still |
| D3 | done | 33d7cc3 | Benchmark scene with backend and mesh pickers |
| D4 | done, not device-verified | 7e62b9a | 05 Peel scene |
| D5 | done, not device-verified | 7062248 | 06 Calendar scene; compact scene row scrolls the selection into view |
| D6 | done, not device-verified | 871810a | 07 Magazine scene (pictures drawn in code) |
| D7 | done, not device-verified | 8ed3065, fix 8edb1c0 | 08 Book scene (public-domain *Alice*, chapters I–II) |
| D8 | done, not device-verified | 9a07bf1 | page 07 is a fine-detail town map |
| X1 | ready (Gate resolved 2026-12-08) | prep 8114c4b | 0.2.0 notes and record written, not published; maintainer-only checks left: lighting look, VoiceOver/TalkBack speech, haptics |

Details and evidence: `docs/validation/<item>-2026-1x/README.md` per item and
the [0.2.0 validation record](../validation/release-0.2.0-2026-12/README.md).

## Benchmarks (S5 harness, CPU raster on the Mac, medians)

Full tables: [0.2.0 validation record](../validation/release-0.2.0-2026-12/README.md#s5-benchmark-against-the-baseline).

| Scenario | Baseline (S5) µs | Final µs (run A / B) | Change |
| --- | ---: | ---: | ---: |
| render edge 64x64 | 14779 | 11682 / 11931 | −21% / −19% |
| render spread 64x64 | 14582 | 11798 / 12927 | −19% / −11% |
| render cone 64x64 | 9297 | 8259 / 8594 | −11% / −8% |
| render edge 24x32 | 9885 | 7599 / 7715 | −23% / −22% |
| render idle | 1479 | 1334 / 1353 | −10% / −9% |
| build edge 64x64 | 906 | 871 / 873 | −4% / −4% |
| build cone 24x32 | 89 | 101 / 105 | +13% / +18% (noise, see below) |
| CPU frame, adaptive vs grid edge (new) | – | 67 vs 1126 | adaptive mesh ~17x cheaper on CPU |

Allocation per frame is unchanged. `--compare` against the three-week-old
baseline **failed** on `build cone 24x32` (and `build edge 24x32` +5.4% in run
B). Eight same-session ABBA pairs of the S5 source against the final tree gave
a median change of −7.8% (cone) and −0.7% (edge); the baseline source itself
ranged 87–109 µs. Recorded as failed, judged noise, not overridden.

Native fixture (Mac Catalyst): scripted 20-turn run 5.0 ms average, 6.0 ms
worst frame, 264 B maximum allocation per frame. Native assertions: 178 PASS.
Hosted CI (run 47814798058 at `8edb1c0`): all jobs pass.

## Device Gate decisions (2026-12-08)

The maintainer kept all four gated defaults; no source default changed. The
deciding numbers, from the [device record](../validation/devices-2026-12/README.md):

- **G4, `Auto` = `Grid` kept:** adaptive meshes cut average paint about 80%
  on the Galaxy S24 (2.0 against 9.8 ms) and were no worse on the Mac (worst
  −9%), but the worst frame rose on the iPhone 12 (15.2 against 12.3 ms, +24%)
  and in the iPhone 17 Pro's pinned-corner turns (6.9 against 5.6 ms, +23%).
- **R2, 60 fps cap kept (`HighRefreshRateByDefault = false`):** 120 Hz worked
  on the iPhone 17 Pro (1,364 against 753 frames per run, worst −6%) and the
  Galaxy S24 (8.3 ms intervals, no throttling over 20 runs), but the S24's
  median worst frame rose from 18.2 to 28.1 ms over three runs.
- **R6, `GpuApi = Auto` = OpenGL kept:** on the iPhone 17 Pro Metal's average
  paint was 11% (Single) and 24% (Spread) above GL's, its worst frame 70%
  higher in Single (10.7 against 6.3 ms), with fewer frames (676 against 835
  in Spread); only the Mac was within 5%.
- **R7, `LightingQuality = Auto` = `Vertex` kept:** shader lighting passed in
  Single on both iPhones and the Mac, but in Spread its worst frame rose 18%
  (iPhone 17 Pro) and 16% (iPhone 12) with 4 to 5 fewer frames, and the
  Galaxy S24's worst frame rose 88% and 40%.

Apps opt in per view: `PageCurlOptions.Tessellation =
PageMeshTessellation.Adaptive` (passed to the `PageTurnView` constructor),
`PageTurnView.GpuApi = PageGpuApi.Metal` (with `UsePageCurl()`),
`PageTurnView.LightingQuality = PageLightingQuality.Shader` and
`PageTurnView.PreferHighRefreshRate = true`, which on an iPhone also needs
`CADisableMinimumFrameDurationOnPhone` = `true` in the app's Info.plist
([release notes](../releases/0.2.0.md#kept-defaults)).

X1 is ready from release prep `8114c4b`; the version stays 0.2.0 and nothing
is published or tagged. Left for the maintainer: the look of shader lighting,
VoiceOver and TalkBack speech, haptics, and publishing. Checks that were not
run are listed in the [validation record](../validation/release-0.2.0-2026-12/README.md#device-checks-still-needed).

## Known risks

- **Scene-switch timing checks on hosted CI.** "Queued … switch exceeded its
  response budget" failed 4 times on shared runners (load up to 45 on 3
  vCPUs) and passed on each single rerun. Book's first open measured 218 ms of
  a 250 ms budget on CI (112–119 ms locally). Since 2026-12-08, hosted
  pull-request runs judge each repeated check by its per-run median against
  the same budgets and log first-open overruns as warnings; local and
  dispatched runs stay strict ([hosted timing policy](../testing.md#hosted-timing-policy)).
- **Android**: R1 disposes texture copies on the UI thread while the GL thread
  renders; only exercised in builds.
- **Cone wedges** are 9% slower than grid on CPU raster at full resolution
  (faster at half resolution, which CPU drawing uses during a turn).
- **Flipping gated defaults needs test changes**: G4 needs
  `PageCurlRendererTests.RendersIdleAndActiveFramesOnRasterCanvas`; R6 needs
  `MetalBackendTests.cs` (lines 50–51, 77–113) and the demo overlay label.
- **Locally**, `ReaderExampleTests` "Accessibility traversal failed" fails on
  the development Mac only; it passes on CI.
- **D4/D5**: Next/Previous use the normal edge turn; only drags show the
  pinned-corner peel or the upward calendar flip (needs a library change).
- **`tools/ios-smoke.sh`** gesture stages and the `cua` real-input replay have
  not run during this plan (missing `SimulatorKit`/`cua`).

## Decisions taken by the maintainer during the plan

- G4, R2, R6 and R7 keep their shipped defaults (2026-12-08), on the
  device evidence above; each stays an opt-in.
- Hosted pull-request CI judges repeated scene-switch timing checks by their
  per-run median, with unchanged budgets (2026-12-08).

- Four placeholder assertions that the public `BuildAdaptive` throws were
  replaced (8b23d40).
- D1 retargeted the Content→Image and Backside checks to equivalent targets
  with unchanged conditions and budgets.
- CI: Spotlight indexing disabled on the hosted runner (2123b15); native
  fixture bound raised to 180 s and superseded branch runs cancelled
  (b9e7ff9); Verify runs only on pull requests to `master` and manual
  dispatch (f6ee20e).
- Per-item iOS simulator and Android demo builds were deferred to the phase
  end; both pass at X1.

## Suggested follow-up (not started)

A CI audit after this branch merges: drop the duplicate Core test run in the
mobile job, and cache workloads and packages. (Whether scene-switch timing
budgets fail hosted CI was decided on 2026-12-08: see the hosted timing
policy above.)
