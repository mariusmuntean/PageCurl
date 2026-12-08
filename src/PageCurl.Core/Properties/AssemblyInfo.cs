using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("PageCurl.Core.Tests")]

// Test-only: golden images and benchmarks reach the internal adaptive builder
// with its per-kind switches (G2, G3); the public BuildAdaptive gives the same output.
[assembly: InternalsVisibleTo("PageCurl.Maui.Tests")]
[assembly: InternalsVisibleTo("PageCurl.Benchmarks")]
