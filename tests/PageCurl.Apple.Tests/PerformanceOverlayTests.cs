using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

internal static class PerformanceOverlayTests
{
    private static readonly FieldInfo RunningField = typeof(MainPage)
        .GetField("_scriptedTurnsRunning", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public static async Task RunAsync(Window window, List<string> results)
    {
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var overlay = page.FindByName<Border>("PerformanceOverlay");
        var toggle = page.FindByName<Switch>("PerformanceSwitch");
        var run = page.FindByName<Button>("ScriptedTurnsButton");
        var metrics = page.FindByName<Label>("PerformanceMetricsLabel");
        var runLabel = page.FindByName<Label>("PerformanceRunLabel");
        var counter = page.FindByName<Label>("PageCounterLabel");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);

        Require(!overlay.IsVisible && !run.IsVisible && !single.PerformanceDiagnosticsEnabled,
            "The performance overlay must be off by default.");
        results.Add("PASS performance overlay is off by default and leaves diagnostics disabled");

        toggle.IsToggled = true;
        Require(overlay.IsVisible && overlay.InputTransparent && run.IsVisible && single.PerformanceDiagnosticsEnabled,
            "Enabling the overlay did not attach to the visible renderer.");
        await WaitUntilAsync(() => metrics.Text?.Contains("Backend: GL", StringComparison.Ordinal) == true);
        Require(single.ActiveTessellation == PageMeshTessellation.Grid
                && metrics.Text?.Contains("Mesh: grid 64×64, auto", StringComparison.Ordinal) == true,
            $"The overlay did not report the shipped grid mesh: {metrics.Text}");
        Require(PerformanceMonitor.DescribeMesh(PageMeshTessellation.Adaptive, new PageCurlOptions { Tessellation = PageMeshTessellation.Adaptive })
                == "Mesh: adaptive (strips and wedges)",
            "The overlay does not label adaptive meshes.");
        results.Add("PASS performance overlay reports the active mesh (grid by default)");
        Click(page, "SpreadSceneButton");
        // D1: the Spread view is created on first open; look it up after opening.
        var spread = page.FindByName<PageSpreadView>("SpreadPageView");
        Require(!single.PerformanceDiagnosticsEnabled && spread.Overlay.PerformanceDiagnosticsEnabled,
            "The overlay did not follow the visible scene.");
        Click(page, "SingleSceneButton");
        Require(single.PerformanceDiagnosticsEnabled && !spread.Overlay.PerformanceDiagnosticsEnabled,
            "The overlay did not return to the single page.");
        results.Add("PASS performance overlay follows the visible renderer");

        await WaitUntilAsync(() => page.FindByName<Button>("NextButton").IsEnabled);
        Click(page, "ScriptedTurnsButton");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while ((bool)RunningField.GetValue(page)! && watch.Elapsed < TimeSpan.FromSeconds(60)) await Task.Delay(50);
        Require(!(bool)RunningField.GetValue(page)!, "Scripted turns did not finish within 60 s.");
        var report = runLabel.Text ?? string.Empty;
        var snapshot = single.PerformanceSnapshot;
        results.Add($"PERF_SCRIPTED_RUN elapsed_ms={watch.Elapsed.TotalMilliseconds:F0} frames={snapshot.FrameCount} " +
            $"avg_ms={snapshot.AverageFrameMilliseconds:F2} max_alloc={snapshot.MaxFrameAllocatedBytes} report=\"{report.Replace(Environment.NewLine, " | ", StringComparison.Ordinal)}\"");
        // Eight pages: seven turns forward, seven back, six forward again.
        Require(report.StartsWith("Run: 20/20 turns", StringComparison.Ordinal), $"Scripted run report: {report}");
        Require(counter.Text == "07 / 08", $"Scripted turns ended on {counter.Text}, expected 07 / 08.");
        Require(snapshot.FrameCount > 20 && snapshot.AverageFrameMilliseconds > 0, "Scripted run recorded no frames.");
        Require(run.IsEnabled, "The run button stayed disabled.");
        results.Add("PASS scripted run completes 20 turns through the command path and reports frame times");

        toggle.IsToggled = false;
        Require(!overlay.IsVisible && !run.IsVisible && !single.PerformanceDiagnosticsEnabled,
            "Disabling the overlay left diagnostics attached.");
        results.Add("PASS disabling the overlay restores diagnostics");
    }
}
