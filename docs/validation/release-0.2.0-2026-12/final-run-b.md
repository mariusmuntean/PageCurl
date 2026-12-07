Run: 2026-12-07 11:19 UTC, macOS 27.2.1, Arm64, .NET 10.0.15, 10 logical CPUs
Mode: full, interleaved samples; load average before: 3.79 4.75 10.18; after: 8.81 7.43 10.17

| Scenario | Median µs | p95 µs | Allocated B/op | Detail |
| --- | ---: | ---: | ---: | --- |
| build edge 64x64 | 873.12 | 950.13 | 0 | vertices=25344 capacity=26112 |
| build spread 64x64 | 977.00 | 1062.15 | 0 | vertices=25344 capacity=26112 |
| build cone 64x64 | 794.67 | 860.13 | 0 | vertices=24576 capacity=26112 |
| build edge 24x32 | 132.59 | 139.50 | 0 | vertices=4992 capacity=5280 |
| build spread 24x32 | 147.34 | 159.27 | 0 | vertices=4992 capacity=5280 |
| build cone 24x32 | 105.10 | 124.95 | 0 | vertices=4608 capacity=5280 |
| render edge 64x64 | 11931.41 | 16446.56 | 160 | vertices=25344 |
| render spread 64x64 | 12927.24 | 18450.91 | 160 | vertices=25344 |
| render cone 64x64 | 8594.31 | 10906.06 | 80 | vertices=24576 |
| render edge 24x32 | 7715.12 | 11514.25 | 160 | vertices=4992 |
| render idle | 1352.78 | 1616.68 | 0 | idle |
| skvertices copy 64x64 | 43.81 | 50.32 | 80 | capacity=26112 |
| skvertices copy 24x32 | 8.90 | 9.39 | 80 | capacity=5280 |
| controller drag sample | 0.03 | 0.03 | 0 | UpdateDrag + GetCurlPose |
| controller settle turn | 0.66 | 0.70 | 0 | drag, release, 28 ticks at 60 Hz to idle |
| build adaptive edge | 48.51 | 50.85 | 0 | vertices=1164 capacity=2376 |
| build adaptive edge straight | 42.86 | 47.59 | 0 | vertices=1122 capacity=2376 |
| render adaptive edge | 11906.99 | 15328.37 | 160 | vertices=1164 (adaptive) |
| build adaptive spread | 56.45 | 59.49 | 0 | vertices=1116 capacity=2376 reordered=True |
| build adaptive spread early | 47.82 | 50.16 | 0 | vertices=1032 capacity=2376 reordered=True |
| render adaptive spread | 12441.80 | 16861.12 | 160 | vertices=1116 (adaptive) |
| build adaptive cone | 17.36 | 18.04 | 0 | vertices=1719 capacity=2376 |
| build adaptive cone min sine | 18.38 | 19.07 | 0 | vertices=1719 capacity=2376 |
| build cone min sine 64x64 | 802.61 | 879.58 | 0 | vertices=24576 capacity=26112 |
| render adaptive cone | 8242.53 | 12902.35 | 80 | vertices=1719 (adaptive) |
| render adaptive mode edge | 11035.36 | 16062.02 | 160 | vertices=1164 (adaptive) arrays=2376 |
| render adaptive mode spread | 11468.90 | 18809.97 | 160 | vertices=1116 (adaptive) arrays=2376 |
| render adaptive mode cone | 8103.19 | 12333.54 | 80 | vertices=1719 (adaptive) arrays=2376 |
| cpu frame grid edge | 1147.82 | 1206.24 | 160 | vertices=25344 arrays=26112 |
| cpu frame grid spread | 1249.12 | 1434.06 | 160 | vertices=25344 arrays=26112 |
| cpu frame grid cone | 1033.81 | 1257.39 | 80 | vertices=24576 arrays=26112 |
| cpu frame adaptive edge | 65.86 | 69.92 | 160 | vertices=1164 (adaptive) arrays=2376 |
| cpu frame adaptive spread | 73.54 | 79.34 | 160 | vertices=1116 (adaptive) arrays=2376 |
| cpu frame adaptive cone | 35.23 | 37.60 | 80 | vertices=1719 (adaptive) arrays=2376 |
| cpu frame lit grid edge | 1155.29 | 1334.00 | 160 | vertices=25344 arrays=26112 lit |
| cpu frame lit grid spread | 1262.66 | 1581.17 | 160 | vertices=25344 arrays=26112 lit |
| cpu frame lit grid cone | 1040.14 | 1175.87 | 80 | vertices=24576 arrays=26112 lit |
| cpu frame lit adaptive edge | 67.22 | 71.09 | 160 | vertices=1164 (adaptive) arrays=2376 lit |
| cpu frame lit adaptive spread | 74.58 | 78.21 | 160 | vertices=1116 (adaptive) arrays=2376 lit |
| cpu frame lit adaptive cone | 36.04 | 37.52 | 80 | vertices=1719 (adaptive) arrays=2376 lit |
| software frame idle | 1341.05 | 1536.58 | 0 | idle scale=1 arrays=2376 |
| software frame edge | 8875.34 | 11763.28 | 160 | vertices=1164 (adaptive) scale=0.5 arrays=2376 |
| software frame spread | 11683.19 | 13995.30 | 160 | vertices=1116 (adaptive) scale=0.5 arrays=2376 |
| software frame cone | 7965.70 | 10172.72 | 80 | vertices=1719 (adaptive) scale=0.5 arrays=2376 |
| software frame cone grid | 9057.00 | 11369.45 | 80 | vertices=24576 (grid) scale=0.5 arrays=26112 |
| software frame cone min sine | 5094.14 | 5764.48 | 80 | vertices=1719 (adaptive) scale=0.5 arrays=2376 |
| software frame cone min sine grid | 7396.32 | 8611.07 | 160 | vertices=24576 (grid) scale=0.5 arrays=26112 |
| software full edge | 11381.56 | 15038.93 | 160 | vertices=1164 (adaptive) scale=1 arrays=2376 |
| software full spread | 11408.73 | 17012.57 | 160 | vertices=1116 (adaptive) scale=1 arrays=2376 |
| software full cone | 7723.90 | 11357.97 | 80 | vertices=1719 (adaptive) scale=1 arrays=2376 |
| software full cone grid | 8368.43 | 9787.87 | 80 | vertices=24576 (grid) scale=1 arrays=26112 |
| software full cone min sine | 1288.53 | 1574.30 | 80 | vertices=1719 (adaptive) scale=1 arrays=2376 |
| software full cone min sine grid | 3654.32 | 4101.17 | 160 | vertices=24576 (grid) scale=1 arrays=26112 |
| software frame edge linear upscale | 14624.19 | 17789.57 | 160 | vertices=1164 (adaptive) scale=0.5 arrays=2376 |
