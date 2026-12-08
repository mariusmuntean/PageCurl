Run: 2026-11-15 01:58 UTC, macOS 27.0.1, Arm64, .NET 10.0.14, 10 logical CPUs
Mode: full, interleaved samples; load average before: 11.13 10.14 18.58; after: 16.74 11.35 18.37

| Scenario | Median µs | p95 µs | Allocated B/op | Detail |
| --- | ---: | ---: | ---: | --- |
| build edge 64x64 | 911.59 | 1009.15 | 0 | vertices=25344 capacity=26112 |
| build spread 64x64 | 997.64 | 1249.69 | 0 | vertices=25344 capacity=26112 |
| build cone 64x64 | 761.78 | 824.13 | 0 | vertices=24576 capacity=26112 |
| build edge 24x32 | 129.12 | 140.47 | 0 | vertices=4992 capacity=5280 |
| build spread 24x32 | 137.80 | 161.99 | 0 | vertices=4992 capacity=5280 |
| build cone 24x32 | 92.31 | 109.88 | 0 | vertices=4608 capacity=5280 |
| render edge 64x64 | 14636.40 | 18616.96 | 160 | vertices=25344 |
| render spread 64x64 | 15281.95 | 17267.57 | 160 | vertices=25344 |
| render cone 64x64 | 9221.81 | 10237.35 | 80 | vertices=24576 |
| render edge 24x32 | 9778.90 | 11850.20 | 160 | vertices=4992 |
| render idle | 1455.97 | 1610.63 | 0 | idle |
| skvertices copy 64x64 | 46.24 | 48.58 | 80 | capacity=26112 |
| skvertices copy 24x32 | 9.14 | 9.54 | 80 | capacity=5280 |
| controller drag sample | 0.03 | 0.03 | 0 | UpdateDrag + GetCurlPose |
| controller settle turn | 0.68 | 0.70 | 0 | drag, release, 28 ticks at 60 Hz to idle |
