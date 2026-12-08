# Performance baseline, November 2026

Recorded for the [performance and samples plan](../../plans/2026-11-14-performance-and-samples.md)
(item S5) before any Phase 1 or 2 change. Later items compare against these
reports with `--compare`.

## Machine and toolchain

- Apple M1 Pro, 10 logical CPUs, 32 GB, macOS 27.0.1 (26A434), arm64.
- .NET SDK 10.0.403, runtime 10.0.14, Release, `net10.0`.
- Source: commit `6eb15e6` plus the S5 harness (no library changes).
- Thread QoS user-interactive; samples interleaved across scenarios.
- Not a quiet machine: other workloads (Android emulators, an iOS simulator)
  were running. Load average 10.98 to 16.74 during the recorded pair.

## Command

```bash
dotnet run --project tests/PageCurl.Benchmarks/PageCurl.Benchmarks.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0 -- --markdown run.md
dotnet tests/PageCurl.Benchmarks/bin/Release/net10.0/PageCurl.Benchmarks.dll --compare docs/validation/perf-baseline-2026-11/baseline-run-a.md run.md
```

## Recorded pair

Full reports: [run A](baseline-run-a.md) and [run B](baseline-run-b.md).
Page 1170 by 1560 px; renders draw onto a CPU raster surface of that size
(spread: twice the width). Medians in microseconds per operation.

| Scenario | Run A | Run B | Change | Allocated B/op | Detail |
| --- | ---: | ---: | ---: | ---: | --- |
| build edge 64x64 | 905.71 | 911.59 | +0.6% | 0 | 25344 of 26112 vertices |
| build spread 64x64 | 991.71 | 997.64 | +0.6% | 0 | 25344 of 26112 vertices |
| build cone 64x64 | 757.67 | 761.78 | +0.5% | 0 | 24576 of 26112 vertices |
| build edge 24x32 | 125.76 | 129.12 | +2.7% | 0 | 4992 of 5280 vertices |
| build spread 24x32 | 141.46 | 137.80 | -2.6% | 0 | 4992 of 5280 vertices |
| build cone 24x32 | 89.45 | 92.31 | +3.2% | 0 | 4608 of 5280 vertices |
| render edge 64x64 | 14778.95 | 14636.40 | -1.0% | 160 | |
| render spread 64x64 | 14581.84 | 15281.95 | +4.8% | 160 | |
| render cone 64x64 | 9296.84 | 9221.81 | -0.8% | 80 | |
| render edge 24x32 | 9884.74 | 9778.90 | -1.1% | 160 | |
| render idle | 1478.91 | 1455.97 | -1.6% | 0 | |
| skvertices copy 64x64 | 46.31 | 46.24 | -0.2% | 80 | full-capacity arrays |
| skvertices copy 24x32 | 9.22 | 9.14 | -0.9% | 80 | full-capacity arrays |
| controller drag sample | 0.03 | 0.03 | +0.0% | 0 | UpdateDrag + GetCurlPose |
| controller settle turn | 0.68 | 0.68 | +0.0% | 0 | 28 ticks at 60 Hz |

`--compare --symmetric`: PASS, no scenario differs by more than 5%.

Render frames allocate only the managed `SKVertices` wrapper per mesh draw
(80 bytes each; the cone back stream was empty in this pose). Geometry and
controller loops allocate nothing.

## Stability evidence

The harness first ran scenarios sequentially at default QoS while load
averages were 18 to 80; six consecutive pairs each had 2 to 10 scenarios
differing by more than 5% (up to 19.6%), with bimodal results on the short
24 by 32 builds. After interleaving samples and requesting user-interactive
QoS, three pairs at load 3.6 to 11: the first two had two scenarios each at
5.4% to 7.1% (24 by 32 builds and render edge 24x32), the third (recorded
above) agreed within 5% everywhere. Treat differences under about 7% on the
24 by 32 and render scenarios as noise on a loaded machine; rerun with
`--symmetric` before drawing conclusions.

## Device numbers (maintainer)

Not yet recorded. G4, R6 and X1 stay gated until this table holds completed
runs on a recent iPhone, a mid-range Android device and a Mac.
G4 also needs each device's runs with adaptive meshes; see
[the G4 record](../g4-2026-12/README.md#device-evidence-needed-maintainer).
R1's claim (a shorter first turn frame) needs the device check in
[the R1 record](../r1-2026-12/README.md#device-check-needed-maintainer).
R2's 120 Hz gate (display-synchronized settling above 60 fps) needs the
device check in [the R2 record](../r2-2026-12/README.md#device-check-needed-maintainer).
R6's gate (Metal as the Apple default) needs Metal and GL runs on an iPhone
and a Mac; see
[the R6 record](../r6-2026-12/README.md#device-checks-that-open-the-gate-maintainer).

Procedure, per device, with a Release build of the demo:

1. Open Options and enable **Performance overlay**.
2. On the Single scene at page 1, tap **Turn 20 pages** and wait for the
   run line. Repeat twice more without restarting the app.
3. Record the three runs' average and worst frame ms, frames, max
   allocation per frame and last active vertices from the overlay.
4. Repeat on the Spread scene (start at the first spread).

Recorded on 2026-12-07 and 2026-12-08; details, method and every other
device check are in the [device record](../devices-2026-12/README.md).

| Device | OS | Scene | Avg ms (3 runs) | Worst ms (3 runs) | Frames | Max alloc B | Vertices |
| --- | --- | --- | --- | --- | --- | --- | --- |
| iPhone 17 Pro (`8b40445`) | iOS 27.2.1 | Single | 3.6, 3.6, 3.6 | 12.5, 6.2, 5.7 | 751, 746, 750 | 264 | 25,344 of 26,112 |
| iPhone 17 Pro (`8b40445`) | iOS 27.2.1 | Spread | 2.5, 2.5, 2.6 | 6.1, 5.4, 5.6 | 837, 836, 843 | 648 | 24,576 of 26,112 |
| iPhone 12, A14 (`f0c60fc`) | iOS 27.2.1 | Single | 3.7, 3.8, 3.8 | 17.4, 6.8, 6.3 | 746, 747, 748 | 648 | 25,344 of 26,112 |
| iPhone 12, A14 (`f0c60fc`) | iOS 27.2.1 | Spread | 2.6, 2.6, 2.6 | 10.3, 5.6, 5.5 | 824, 833, 827 | 648 | 24,576 of 26,112 |
| Galaxy S24, flagship (`8b40445`) | Android 14 | Single | 9.7, 9.8, 9.8 | 17.4, 18.2, 35.6 | 716, 715, 717 | 888 | 25,344 of 26,112 |
| Galaxy S24, flagship (`8b40445`) | Android 14 | Spread | 9.7, 9.7, 9.6 | 38.0, 16.6, 16.8 | 738, 747, 742 | 888 | 24,576 of 26,112 |
| Mac M1 Pro, Catalyst (`f0c60fc`) | macOS 27.2.1 | Single | 4.6, 4.5, 4.5 | 5.2, 5.1, 5.1 | 682, 685, 684 | 808 | 25,344 of 26,112 |

Not recorded: Spread on the Mac (no launch variable) and a mid-range
Android phone (none available).

For reference only (not a device result): the Mac Catalyst native fixture
on the M1 Pro above logged `Run: 20/20 turns in 11.2 s, 652 frames, Frame
ms: 5.1 avg, 8.0 worst`, max allocation 264 B per frame, under load.
