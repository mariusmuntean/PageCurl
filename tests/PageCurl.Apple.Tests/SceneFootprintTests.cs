using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Maui.Controls;
using PageCurl.Demo;
using PageCurl.Maui;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D1 evidence: how many GPU surfaces (Metal or OpenGL views, hidden
// ones included) and how much memory the demo holds at launch, and what the
// first open of each scene costs. Diagnostic lines only; the lines are
// comparable across the scene layouts before and after D1.
internal static class SceneFootprintTests
{
    private static readonly string[] Scenes = { "Spread", "Content", "Backside", "Benchmark" };

    public static async Task RunAsync(Window window, List<string> results)
    {
        var baseline = Footprint();
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        var single = page.FindByName<PageTurnView>("SinglePageView");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        await Task.Delay(200);
        var launch = Footprint();
        results.Add(FormattableString.Invariant(
            $"SCENE_FOOTPRINT stage=launch gpu_surfaces={GpuSurfaces(page)} footprint_mb={launch / 1048576d:F1} delta_mb={(launch - baseline) / 1048576d:F1}"));

        foreach (var scene in Scenes)
        {
            if (page.FindByName<Button>(scene + "SceneButton") is null) continue;
            Click(page, "SingleSceneButton");
            await WaitUntilAsync(() => page.FindByName<Button>("NextButton").IsEnabled);
            var watch = Stopwatch.StartNew();
            Click(page, scene + "SceneButton");
            var handler = watch.Elapsed.TotalMilliseconds;
            await Task.Yield();
            var dispatch = watch.Elapsed.TotalMilliseconds;
            await WaitUntilAsync(() => page.FindByName<Button>("NextButton").IsEnabled);
            var ready = watch.Elapsed.TotalMilliseconds;
            results.Add(FormattableString.Invariant(
                $"FIRST_OPEN Single->{scene} handler_ms={handler:F1} next_dispatch_ms={dispatch:F1} navigation_ready_ms={ready:F1} gpu_surfaces={GpuSurfaces(page)}"));
        }

        await Task.Delay(200);
        var opened = Footprint();
        results.Add(FormattableString.Invariant(
            $"SCENE_FOOTPRINT stage=all-opened gpu_surfaces={GpuSurfaces(page)} footprint_mb={opened / 1048576d:F1} delta_mb={(opened - baseline) / 1048576d:F1}"));
        Click(page, "SingleSceneButton");
        window.Page = new ContentPage();
    }

    // Native Metal (MTKView) and OpenGL (GLKView) views in the page, hidden or not.
    internal static int GpuSurfaces(Page page)
    {
        var root = (UIView)page.Handler!.PlatformView!;
        var count = 0;
        var pending = new Stack<UIView>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var view = pending.Pop();
            for (var type = view.GetType(); type is not null; type = type.BaseType)
            {
                if (type.Name is "MTKView" or "GLKView")
                {
                    count++;
                    break;
                }
            }

            foreach (var child in view.Subviews) pending.Push(child);
        }

        return count;
    }

    // Physical footprint (what Xcode and Activity Monitor report) after a
    // full collection, from proc_pid_rusage (RUSAGE_INFO_V0).
    internal static long Footprint()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var buffer = new byte[256];
        Require(proc_pid_rusage(Environment.ProcessId, 0, buffer) == 0, "proc_pid_rusage failed.");
        return BitConverter.ToInt64(buffer, 72);
    }

    [DllImport("/usr/lib/libSystem.dylib")]
    private static extern int proc_pid_rusage(int pid, int flavor, byte[] buffer);
}
