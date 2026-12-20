# Maintainer device checks (2026-12-20)

Evidence from a completed run on a physical iPhone 17 Pro (iPhone18,1, UDID
`00008150-001545143C82401C`, iOS 26.5), 09:05-09:07 CET. Demo built Debug,
`net10.0-ios` with `RuntimeIdentifier=ios-arm64`, from `master` `c7e8844`
(documentation edits only on top), .NET SDK 10.0.404, Xcode 27.0 through
`DEVELOPER_DIR`. Signed with `Apple Development: Marius Muntean (7TWY7D6QGD)`
and the wildcard team profile `f501474c` (team `67STBQ9WJP`, expires
2027-08-08, device list includes this iPhone); installed and launched with
`xcrun devicectl`, which replaced the previous 1.0 install.

## Status: lighting look and haptics verified; speech still open

The maintainer ran the checks on the device and accepted them:

- **Lighting look.** Shader (`Highlight and shadows`) and per vertex compared
  on Benchmark edge turns and the Peel pinned-corner curl. No banding, seams
  or wrong-direction shadows seen; the curl gradient and cast shadow read
  correctly. Accepted.
- **Haptics.** With `Enable page-turn haptic feedback` on, the threshold click
  and the completion tap were felt; with it off, neither. Accepted.
- **120 Hz.** The Benchmark `120 Hz` switch was exercised; the overlay reported
  `120 fps requested, 120 active (120 Hz screen)`, so ProMotion and the demo's
  `CADisableMinimumFrameDurationOnPhone` key work on this device.

Still open, left to a person: **VoiceOver speech** (iOS) and **TalkBack
speech** (Android). An agent pass on the iPhone 17 Pro simulator verified the
accessibility tree only (labels, switch states, page counter and status
announcements, Previous/Next on the same completion path as drags); it cannot
establish speech, and a simulator has no haptic engine.

## Scripted 20-turn runs (Benchmark scene)

One page, `Mesh: grid 64x64, auto`, `Backend: GL (SKGLView)`, 25,344 of 26,112
vertices active, max allocation per frame 360 B in all four runs. Overlay
numbers as photographed; one run per configuration, so these are observations,
not medians.

| Lighting | Frame cap | Frames | Wall time | Paint avg | Paint worst | Evidence |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| shader (GPU) | 120 fps requested, 120 active | 724 | 12.1 s | 12.6 ms | 26.9 ms | [run-shader-120hz.png](run-shader-120hz.png) |
| per vertex | 120 fps requested, 120 active | 731 | 12.1 s | 12.5 ms | 23.8 ms | [run-vertex-120hz.png](run-vertex-120hz.png) |
| shader (GPU) | 60 fps requested, 60 active | 752 | 12.6 s | 12.7 ms | 24.8 ms | [run-shader-60hz.png](run-shader-60hz.png) |
| per vertex | 60 fps requested, 60 active | 753 | 12.6 s | 12.6 ms | 29.0 ms | [run-vertex-60hz.png](run-vertex-60hz.png) |

Reading, with the limits stated:

- **120 Hz against 60 Hz.** Wall time 12.1 s against 12.6 s (about 4% shorter
  for the same 20 turns), average paint unchanged, worst frame not worse
  (23.8-26.9 ms against 24.8-29.0 ms). Consistent with the December device
  record ([devices-2026-12](../devices-2026-12/README.md)), where turns were
  5.6% shorter on this model. One run per configuration here; the December
  medians remain the basis for keeping the 60 fps cap as the default.
- **Shader against per vertex.** Average paint identical within 0.2 ms; worst
  frame mixed (shader worse at 120 Hz, 26.9 against 23.8 ms; better at 60 Hz,
  24.8 against 29.0 ms). No consistent direction in single runs, so this does
  not overturn the multi-run December evidence behind the kept `Vertex`
  default.
- **Build caveat.** These are Debug numbers. A Release build is the one to
  record for performance evidence, and the opt-in `UsePageCurl()` handler path
  was not exercised (backend stayed `GL (SKGLView)`).
