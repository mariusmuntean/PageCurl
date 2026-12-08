Run: 2026-12-07 11:15 UTC, macOS 27.2.1, Arm64, .NET 10.0.15, 10 logical CPUs
Mode: full, interleaved samples; load average before: 6.60 5.87 11.95; after: 3.79 4.75 10.18

| Scenario | Median µs | p95 µs | Allocated B/op | Detail |
| --- | ---: | ---: | ---: | --- |
| build edge 64x64 | 871.34 | 933.30 | 0 | vertices=25344 capacity=26112 |
| build spread 64x64 | 967.97 | 1017.73 | 0 | vertices=25344 capacity=26112 |
| build cone 64x64 | 778.45 | 843.32 | 0 | vertices=24576 capacity=26112 |
| build edge 24x32 | 127.90 | 135.51 | 0 | vertices=4992 capacity=5280 |
| build spread 24x32 | 141.23 | 152.82 | 0 | vertices=4992 capacity=5280 |
| build cone 24x32 | 101.19 | 113.55 | 0 | vertices=4608 capacity=5280 |
| render edge 64x64 | 11682.28 | 14556.10 | 160 | vertices=25344 |
| render spread 64x64 | 11798.00 | 15479.81 | 160 | vertices=25344 |
| render cone 64x64 | 8259.43 | 9532.96 | 80 | vertices=24576 |
| render edge 24x32 | 7599.30 | 10596.41 | 160 | vertices=4992 |
| render idle | 1333.65 | 1468.51 | 0 | idle |
| skvertices copy 64x64 | 42.46 | 46.60 | 80 | capacity=26112 |
| skvertices copy 24x32 | 8.77 | 9.30 | 80 | capacity=5280 |
| controller drag sample | 0.03 | 0.03 | 0 | UpdateDrag + GetCurlPose |
| controller settle turn | 0.66 | 0.69 | 0 | drag, release, 28 ticks at 60 Hz to idle |
| build adaptive edge | 48.11 | 50.62 | 0 | vertices=1164 capacity=2376 |
| build adaptive edge straight | 42.58 | 44.53 | 0 | vertices=1122 capacity=2376 |
| render adaptive edge | 11286.13 | 13793.49 | 160 | vertices=1164 (adaptive) |
| build adaptive spread | 56.22 | 60.92 | 0 | vertices=1116 capacity=2376 reordered=True |
| build adaptive spread early | 47.73 | 51.49 | 0 | vertices=1032 capacity=2376 reordered=True |
| render adaptive spread | 12439.54 | 16482.94 | 160 | vertices=1116 (adaptive) |
| build adaptive cone | 17.37 | 18.37 | 0 | vertices=1719 capacity=2376 |
| build adaptive cone min sine | 18.20 | 20.00 | 0 | vertices=1719 capacity=2376 |
| build cone min sine 64x64 | 801.31 | 832.20 | 0 | vertices=24576 capacity=26112 |
| render adaptive cone | 8400.48 | 10932.01 | 80 | vertices=1719 (adaptive) |
| render adaptive mode edge | 11036.62 | 13871.56 | 160 | vertices=1164 (adaptive) arrays=2376 |
| render adaptive mode spread | 11498.14 | 14292.09 | 160 | vertices=1116 (adaptive) arrays=2376 |
| render adaptive mode cone | 8001.17 | 10397.78 | 80 | vertices=1719 (adaptive) arrays=2376 |
| cpu frame grid edge | 1126.23 | 1195.46 | 160 | vertices=25344 arrays=26112 |
| cpu frame grid spread | 1278.04 | 1333.08 | 160 | vertices=25344 arrays=26112 |
| cpu frame grid cone | 1006.44 | 1047.43 | 80 | vertices=24576 arrays=26112 |
| cpu frame adaptive edge | 66.78 | 69.80 | 160 | vertices=1164 (adaptive) arrays=2376 |
| cpu frame adaptive spread | 74.39 | 77.10 | 160 | vertices=1116 (adaptive) arrays=2376 |
| cpu frame adaptive cone | 33.34 | 34.55 | 80 | vertices=1719 (adaptive) arrays=2376 |
| cpu frame lit grid edge | 1136.74 | 1192.34 | 160 | vertices=25344 arrays=26112 lit |
| cpu frame lit grid spread | 1271.30 | 1334.64 | 160 | vertices=25344 arrays=26112 lit |
| cpu frame lit grid cone | 988.30 | 1038.02 | 80 | vertices=24576 arrays=26112 lit |
| cpu frame lit adaptive edge | 66.69 | 70.57 | 160 | vertices=1164 (adaptive) arrays=2376 lit |
| cpu frame lit adaptive spread | 73.76 | 77.80 | 160 | vertices=1116 (adaptive) arrays=2376 lit |
| cpu frame lit adaptive cone | 33.37 | 35.40 | 80 | vertices=1719 (adaptive) arrays=2376 lit |
| software frame idle | 1327.64 | 1405.61 | 0 | idle scale=1 arrays=2376 |
| software frame edge | 8733.16 | 10297.09 | 160 | vertices=1164 (adaptive) scale=0.5 arrays=2376 |
| software frame spread | 11500.01 | 13166.66 | 160 | vertices=1116 (adaptive) scale=0.5 arrays=2376 |
| software frame cone | 7831.66 | 9797.23 | 80 | vertices=1719 (adaptive) scale=0.5 arrays=2376 |
| software frame cone grid | 8822.53 | 9657.02 | 80 | vertices=24576 (grid) scale=0.5 arrays=26112 |
| software frame cone min sine | 4979.88 | 5427.81 | 80 | vertices=1719 (adaptive) scale=0.5 arrays=2376 |
| software frame cone min sine grid | 7232.99 | 7876.26 | 160 | vertices=24576 (grid) scale=0.5 arrays=26112 |
| software full edge | 10985.35 | 13125.08 | 160 | vertices=1164 (adaptive) scale=1 arrays=2376 |
| software full spread | 11116.81 | 13655.13 | 160 | vertices=1116 (adaptive) scale=1 arrays=2376 |
| software full cone | 7734.93 | 9901.61 | 80 | vertices=1719 (adaptive) scale=1 arrays=2376 |
| software full cone grid | 8309.38 | 9085.65 | 80 | vertices=24576 (grid) scale=1 arrays=26112 |
| software full cone min sine | 1293.82 | 1448.50 | 80 | vertices=1719 (adaptive) scale=1 arrays=2376 |
| software full cone min sine grid | 3617.23 | 3893.04 | 160 | vertices=24576 (grid) scale=1 arrays=26112 |
| software frame edge linear upscale | 14487.45 | 15826.41 | 160 | vertices=1164 (adaptive) scale=0.5 arrays=2376 |
