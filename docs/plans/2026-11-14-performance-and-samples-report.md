# Performance and samples plan — completion report (2026-12-07)

Report for the [performance and samples plan](2026-11-14-performance-and-samples.md)
on branch `perf-and-samples`. Every item was worked by a single agent, one at a
time. No person reviewed the code; tests, golden images, API compatibility
against 0.1.2 and the S5 benchmarks were the safety net. **No device numbers
exist for any item**, so every device-dependent result below is from a Mac
(Apple Silicon, CPU raster or the Mac Catalyst native fixture) or hosted CI.

Version is 0.2.0 (`b43dcd5`). Nothing was published, tagged or released.

## Status per item

| Item | Status | Implementation | Shipped default |
| --- | --- | --- | --- |
| S1–S5 | done | 8b06fa1, 5db57ac, 6b7f1e2, 698d22e, 74f9d85 | – |
| S6 | done, not device-verified | f51bc61 | demo overlay |
| G1 | done | 1d23107 | strip tessellation available (`Adaptive`) |
| G2 | done | 03e4a8b | spread strips available |
| G3 | done | 7a06e75 | cone wedges available |
| G4 | **blocked: device evidence** (Gate) | 79ba9a1 | `Auto` still means Grid |
| R1 | done, not device-verified | 3958403 | idle pre-upload on |
| R2 | **blocked: device evidence** (Gate for 120 Hz) | 094d5a0 | display clock on, `HighRefreshRateByDefault = false` |
| R3 | done, not device-verified | 24c89e6 | single-pass Apple snapshots on, resolution cap off |
| R4 | done, not device-verified | 242f758 | opt-in `UsePageCurl()`; GPU unless it fails |
| R5 | done, not device-verified | 8bc2a7a | Metal opt-in (`GpuApi`) |
| R6 | **blocked: device evidence** (Gate) | e76c3ca | Auto stays OpenGL |
| R7 | **blocked: device evidence** | 5467166 | Auto lighting stays per-vertex |
| D1 | done | 3b2d0b6 | demo: 1 GPU surface at launch (was 4) |
| D2 | done, not device-verified | 64f6afe | Video caption states a turn shows a still |
| D3 | done | 33d7cc3 | Benchmark scene with backend and mesh pickers |
| D4 | done, not device-verified | 7e62b9a | 05 Peel scene |
| D5 | done, not device-verified | 7062248 | 06 Calendar scene; compact scene row scrolls the selection into view |
| D6 | done, not device-verified | 871810a | 07 Magazine scene (pictures drawn in code) |
| D7 | done, not device-verified | 8ed3065, fix 8edb1c0 | 08 Book scene (public-domain *Alice*, chapters I–II) |
| D8 | done, not device-verified | 9a07bf1 | page 07 is a fine-detail town map |
| X1 | **blocked: device evidence** (Gate) | prep 8114c4b | 0.2.0 notes and record written, not published |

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

## Device checks needed

The complete, per-platform list with procedures is in the
[0.2.0 validation record](../validation/release-0.2.0-2026-12/README.md#device-checks-still-needed).
The checks that open Gates, in priority order:

1. **S6 baseline** on every device: Single and Spread, "Turn 20 pages" ×3.
2. **G4** (adaptive mesh default): grid vs adaptive in the Benchmark scene,
   also with Anchor "Bottom right"; adaptive must be no worse anywhere and
   better on a mid-range Android phone.
3. **R6** (Metal default on Apple): Metal vs GL on a recent and an A13-or-older
   iPhone, within 5%; no blank first frame cold, warm or backgrounded.
4. **R2** (120 Hz): ProMotion iPhone and 90/120 Hz Android with
   `HighRefreshRateByDefault = true`; 60 Hz devices stay at 60 Hz.
5. **R7** (shader lighting): on vs off within 5%; OpenGL ES (Android) and
   ANGLE (Windows) have never run it.
6. **Windows**: the demo has never run (R4 handler, R2 frame clock, R7).
7. **Demo scenes** D1–D8 on a phone, with VoiceOver/TalkBack.

## Known risks

- **Scene-switch timing checks on hosted CI.** "Queued … switch exceeded its
  response budget" failed 4 times on shared runners (load up to 45 on 3
  vCPUs) and passed on each single rerun. Book's first open measured 218 ms of
  a 250 ms budget on CI (112–119 ms locally).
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
mobile job, cache workloads and packages, and decide whether scene-switch
timing budgets should fail hosted CI or only device runs.
