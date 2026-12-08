Run: 2026-11-15 01:57 UTC, macOS 27.0.1, Arm64, .NET 10.0.14, 10 logical CPUs
Mode: full, interleaved samples; load average before: 10.98 9.78 19.13; after: 11.13 10.14 18.58

| Scenario | Median µs | p95 µs | Allocated B/op | Detail |
| --- | ---: | ---: | ---: | --- |
| build edge 64x64 | 905.71 | 1081.63 | 0 | vertices=25344 capacity=26112 |
| build spread 64x64 | 991.71 | 1212.34 | 0 | vertices=25344 capacity=26112 |
| build cone 64x64 | 757.67 | 926.04 | 0 | vertices=24576 capacity=26112 |
| build edge 24x32 | 125.76 | 188.02 | 0 | vertices=4992 capacity=5280 |
| build spread 24x32 | 141.46 | 189.85 | 0 | vertices=4992 capacity=5280 |
| build cone 24x32 | 89.45 | 118.49 | 0 | vertices=4608 capacity=5280 |
| render edge 64x64 | 14778.95 | 19715.69 | 160 | vertices=25344 |
| render spread 64x64 | 14581.84 | 18412.55 | 160 | vertices=25344 |
| render cone 64x64 | 9296.84 | 11776.43 | 80 | vertices=24576 |
| render edge 24x32 | 9884.74 | 13962.25 | 160 | vertices=4992 |
| render idle | 1478.91 | 1721.26 | 0 | idle |
| skvertices copy 64x64 | 46.31 | 48.43 | 80 | capacity=26112 |
| skvertices copy 24x32 | 9.22 | 9.65 | 80 | capacity=5280 |
| controller drag sample | 0.03 | 0.03 | 0 | UpdateDrag + GetCurlPose |
| controller settle turn | 0.68 | 0.73 | 0 | drag, release, 28 ticks at 60 Hz to idle |
