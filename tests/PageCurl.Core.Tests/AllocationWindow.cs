using System.Runtime;

namespace PageCurl.Core.Tests;

/// <summary>
/// Brackets an allocation measurement so that
/// <see cref="GC.GetAllocatedBytesForCurrentThread"/> reports only what the
/// measured code allocates. Core counterpart of the MAUI runner's window; it
/// uses only the base class library.
/// </summary>
/// <remarks>
/// While a background (concurrent) gen2 collection is running, the counter can
/// jump by up to one allocation quantum (about 8 KB) across code that allocates
/// nothing. The large pose lists built by the property groups leave such
/// collections running, and a loaded CI runner stretches them across the
/// measured loop. The window therefore starts with a blocking collection,
/// which waits for any background collection, and runs the measured loop in a
/// no-GC region so none can start. It changes no thresholds: real allocations
/// are still counted, and a collection inside the window fails the test.
/// The other one-time cost, a tiered re-JIT of a method that allocates on the
/// calling thread, is excluded by running this project without tiered
/// compilation (see the project file).
/// </remarks>
internal sealed class AllocationWindow : IDisposable
{
    private const long Budget = 16 * 1024 * 1024;

    private AllocationWindow()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        TestAssert.True(GC.TryStartNoGCRegion(Budget), "Could not start a no-GC region for an allocation measurement.");
    }

    public static AllocationWindow Begin() => new();

    public void Dispose()
    {
        TestAssert.True(
            GCSettings.LatencyMode == GCLatencyMode.NoGCRegion,
            "A garbage collection ran during an allocation measurement; the measurement is invalid.");
        GC.EndNoGCRegion();
    }
}
