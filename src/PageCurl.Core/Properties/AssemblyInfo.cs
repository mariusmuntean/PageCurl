using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("PageCurl.Core.Tests")]

// Test-only: golden images and benchmarks reach the internal spread strip
// builder (G2) until the public BuildAdaptive accepts spreads.
[assembly: InternalsVisibleTo("PageCurl.Maui.Tests")]
[assembly: InternalsVisibleTo("PageCurl.Benchmarks")]
