using Stopwatch = System.Diagnostics.Stopwatch;
using System.Reflection;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Demo;
using PageCurl.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

// Plan item D3: the Benchmark scene (the plan's Benchmark scene) owns one renderer, created on first
// open, whose pickers change only that renderer; the other scenes and
// their overlay switches keep their own settings.
internal static class BenchmarkSceneTests
{
    private static readonly FieldInfo RunningField = typeof(MainPage)
        .GetField("_scriptedTurnsRunning", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly string[] LaunchVariables =
    {
        "PAGECURL_DEMO_SCENE", "PAGECURL_DEMO_MESH", "PAGECURL_DEMO_BACKEND", "PAGECURL_DEMO_GPU_API", "PAGECURL_DEMO_LIGHTING",
        "PAGECURL_DEMO_HIGH_REFRESH",
    };

    public static async Task RunAsync(Window window, List<string> results)
    {
        Launch_environment_opens_the_scene_with_its_settings(results);
        await Scene_renderer_is_created_on_first_open_and_owns_its_settings(window, results);
    }

    private static async Task Scene_renderer_is_created_on_first_open_and_owns_its_settings(Window window, List<string> results)
    {
        var watch = Stopwatch.StartNew();
        var page = new MainPage();
        window.Width = 1728;
        window.Height = 1000;
        window.Page = page;
        var single = page.FindByName<PageTurnView>("SinglePageView");
        var stage = page.FindByName<Grid>("StageHost");
        var overlay = page.FindByName<Border>("PerformanceOverlay");
        var metrics = page.FindByName<Label>("PerformanceMetricsLabel");
        var counter = page.FindByName<Label>("PageCounterLabel");
        var renderers = SceneRenderers(page, "Single");
        await WaitUntilAsync(() => single.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        Require(page.BenchmarkPageView is null && stage.Children.Count(child => child is PageTurnView) == 1,
            "The Benchmark scene created its renderer before it was opened.");

        var sceneButton = page.FindByName<Button>("BenchmarkSceneButton");
        var desired = ((IView)sceneButton).Measure(double.PositiveInfinity, sceneButton.Height).Width;
        Require(desired <= sceneButton.Width + 0.5, $"\"{sceneButton.Text}\" needs {desired:F0} of {sceneButton.Width:F0} points in the scene rail.");
        Click(page, "BenchmarkSceneButton");
        var view = page.BenchmarkPageView;
        Require(view is not null && view.IsVisible && ReferenceEquals(view.Parent, stage)
                && new[] { "SinglePageView", "SpreadPageView", "ContentPageView" }.All(name => !page.FindByName<View>(name).IsVisible),
            "Opening the Benchmark scene did not show its own renderer alone.");
        Require(overlay.IsVisible && !page.FindByName<Switch>("PerformanceSwitch").IsToggled && view!.PerformanceDiagnosticsEnabled && !single.PerformanceDiagnosticsEnabled,
            "The Benchmark scene did not show the overlay for its renderer.");
        Require(page.FindByName<VerticalStackLayout>("BenchmarkOptions").IsVisible && !page.FindByName<VerticalStackLayout>("PerformanceSwitchGroup").IsVisible,
            "The Benchmark scene did not show its own options.");
        await WaitUntilAsync(() => view!.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);

        page.FindByName<Picker>("BenchmarkBackendPicker").SelectedIndex = 1;
        page.FindByName<Picker>("BenchmarkGpuApiPicker").SelectedIndex = 2;
        page.FindByName<Picker>("BenchmarkLightingPicker").SelectedIndex = 2;
        Require(view!.RenderBackend == PageRenderBackend.Gpu && view.GpuApi == PageGpuApi.Metal && view.LightingQuality == PageLightingQuality.Shader,
            $"The pickers requested {view.RenderBackend}, {view.GpuApi}, {view.LightingQuality}.");
        Require(Settings(renderers) == "Auto/Auto/Auto,Auto/Auto/Auto,Auto/Auto/Auto",
            $"The Benchmark pickers changed the other scenes: {Settings(renderers)}.");

        // Plan item R2: the 120 Hz switch sits with the pickers, is labelled, starts
        // off (the library's 60 fps default) and sets the public opt-in on this renderer only.
        var highRefresh = page.FindByName<Switch>("BenchmarkHighRefreshSwitch");
        var highRefreshRow = highRefresh.Parent as Grid;
        Require(highRefreshRow is not null && ReferenceEquals(highRefreshRow.Parent, page.FindByName<VerticalStackLayout>("BenchmarkOptions"))
                && highRefreshRow.Children.OfType<VerticalStackLayout>().SelectMany(stack => stack.Children.OfType<Label>()).Any(label => label.Text == "120 Hz")
                && !string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(highRefresh))
                && SemanticProperties.GetDescription(highRefresh)!.Contains("120", StringComparison.Ordinal),
            "The Benchmark options have no labelled 120 Hz switch.");
        Require(!highRefresh.IsToggled && !view.PreferHighRefreshRate
                && metrics.Text?.Contains("Frame cap: 60 fps requested", StringComparison.Ordinal) == true,
            $"The Benchmark renderer did not start at the 60 fps default: {metrics.Text}");
        highRefresh.IsToggled = true;
        Require(view.PreferHighRefreshRate && view.Handler is not null && ReferenceEquals(page.BenchmarkPageView, view)
                && metrics.Text?.Contains("Frame cap: 120 fps requested", StringComparison.Ordinal) == true,
            $"The 120 Hz switch did not opt the same renderer in: {metrics.Text}");
        Require(renderers.All(renderer => !renderer.PreferHighRefreshRate),
            "The 120 Hz switch changed the other scenes.");

        var front = view.FrontImage;
        // Under UsePageCurl() the replaced renderer is disconnected through the
        // PageCurl handler, after MAUI has cleared its PlatformView.
        var replacedHandler = view.Handler as PageTurnViewHandler;
        var replacedContainer = replacedHandler?.PlatformView;
        page.FindByName<Picker>("BenchmarkMeshPicker").SelectedIndex = 2;
        var adaptive = page.BenchmarkPageView;
        Require(adaptive is not null && !ReferenceEquals(adaptive, view) && adaptive.Options.Tessellation == PageMeshTessellation.Adaptive
                && adaptive.ActiveTessellation == PageMeshTessellation.Adaptive,
            "Choosing the adaptive mesh did not replace the renderer with an adaptive one.");
        Require(adaptive!.RenderBackend == PageRenderBackend.Gpu && adaptive.GpuApi == PageGpuApi.Metal && adaptive.LightingQuality == PageLightingQuality.Shader
                && adaptive.PreferHighRefreshRate
                && adaptive.IsVisible && ReferenceEquals(adaptive.Parent, stage) && ReferenceEquals(adaptive.FrontImage, front),
            "The replacement renderer lost the scene's settings or page.");
        Require(view.Parent is null && view.Handler is null && view.FrontImage is null && !view.PerformanceDiagnosticsEnabled
                && front is not null && front.Handle != IntPtr.Zero && stage.Children.Count(child => child is PageTurnView) == 2,
            "The replaced renderer was not released, or a caller image was disposed.");
        Require(replacedHandler is null || (replacedHandler.Surface is null && replacedContainer!.Subviews.Length == 0),
            "The PageCurl handler of the replaced renderer kept its surface.");
        Require(adaptive.PerformanceDiagnosticsEnabled
                && metrics.Text?.Contains("Mesh: adaptive (strips and wedges)", StringComparison.Ordinal) == true
                && metrics.Text.Contains("Lighting: shader (GPU)", StringComparison.Ordinal),
            $"The overlay does not describe the Benchmark renderer: {metrics.Text}");
        results.Add($"PASS D3 Benchmark scene creates its renderer on first open; mesh, drawing, graphics view, lighting and 120 Hz apply to it alone ({watch.ElapsedMilliseconds} ms)");

        await WaitUntilAsync(() => adaptive.LastContentViewport.IsValid && page.FindByName<Button>("NextButton").IsEnabled);
        var motion = page.FindByName<Switch>("ReduceMotionSwitch");
        motion.IsToggled = true;
        try
        {
            // Reduced-motion turns can complete synchronously, so the pickers
            // are checked from the renderer's completion event.
            var pickerEnabledDuringRun = new List<bool>();
            void OnCompleted(object? sender, PageTurnCompletedEventArgs args) =>
                pickerEnabledDuringRun.Add(page.FindByName<Picker>("BenchmarkMeshPicker").IsEnabled || highRefresh.IsEnabled);
            adaptive.PageTurnCompleted += OnCompleted;
            var runWatch = Stopwatch.StartNew();
            Click(page, "BenchmarkRunButton");
            while ((bool)RunningField.GetValue(page)! && runWatch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(10);
            adaptive.PageTurnCompleted -= OnCompleted;
            var report = page.FindByName<Label>("PerformanceRunLabel").Text ?? string.Empty;
            Require(pickerEnabledDuringRun.Count == 20 && !pickerEnabledDuringRun.Any(enabled => enabled),
                $"The mesh picker or 120 Hz switch was enabled during {pickerEnabledDuringRun.Count(enabled => enabled)} of {pickerEnabledDuringRun.Count} turns.");
            Require(report.StartsWith("Run: 20/20 turns", StringComparison.Ordinal) && counter.Text == "07 / 08"
                    && page.FindByName<Picker>("BenchmarkMeshPicker").IsEnabled && highRefresh.IsEnabled && page.FindByName<Button>("BenchmarkRunButton").IsEnabled,
                $"The Benchmark run reported \"{report}\" and ended on {counter.Text}.");
            results.Add($"PASS D3 Benchmark scene runs 20 turns through the command path on its renderer ({runWatch.ElapsedMilliseconds} ms, reduced motion)");
        }
        finally
        {
            motion.IsToggled = false;
        }

        Click(page, "SingleSceneButton");
        Require(!adaptive.IsVisible && !overlay.IsVisible && !adaptive.PerformanceDiagnosticsEnabled && single.IsVisible,
            "Leaving the Benchmark scene left its renderer or the overlay shown.");
        Require(Settings(renderers) == "Auto/Auto/Auto,Auto/Auto/Auto,Auto/Auto/Auto" && single.Options.Tessellation == PageMeshTessellation.Auto,
            $"The other scenes changed: {Settings(renderers)}.");
        results.Add("PASS D3 leaving the Benchmark scene hides its renderer and the overlay and keeps the other scenes' settings");
        window.Page = new ContentPage();
    }

    // PAGECURL_DEMO_SCENE=Benchmark applies the launch variables to the
    // scene's pickers, not to the other scenes.
    private static void Launch_environment_opens_the_scene_with_its_settings(List<string> results)
    {
        var saved = LaunchVariables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("PAGECURL_DEMO_SCENE", "benchmark");
            Environment.SetEnvironmentVariable("PAGECURL_DEMO_MESH", "Adaptive");
            Environment.SetEnvironmentVariable("PAGECURL_DEMO_BACKEND", "Software");
            Environment.SetEnvironmentVariable("PAGECURL_DEMO_GPU_API", "Metal");
            Environment.SetEnvironmentVariable("PAGECURL_DEMO_LIGHTING", "Shader");
            Environment.SetEnvironmentVariable("PAGECURL_DEMO_HIGH_REFRESH", "true");
            var page = new MainPage();
            var view = page.BenchmarkPageView;
            Require(view is not null && view.IsVisible && page.FindByName<Label>("SceneTitleLabel").Text == "Benchmark",
                "PAGECURL_DEMO_SCENE=Benchmark did not open the Benchmark scene.");
            Require(view!.Options.Tessellation == PageMeshTessellation.Adaptive && view.RenderBackend == PageRenderBackend.Software
                    && view.GpuApi == PageGpuApi.Metal && view.LightingQuality == PageLightingQuality.Shader
                    && view.PreferHighRefreshRate && page.FindByName<Switch>("BenchmarkHighRefreshSwitch").IsToggled,
                $"The launch variables requested {view.Options.Tessellation}, {view.RenderBackend}, {view.GpuApi}, {view.LightingQuality}, high refresh {view.PreferHighRefreshRate}.");
            var renderers = SceneRenderers(page, "Benchmark");
            Require(!page.FindByName<Switch>("PerformanceSwitch").IsToggled
                    && Settings(renderers) == "Auto/Auto/Auto,Auto/Auto/Auto,Auto/Auto/Auto"
                    && renderers.All(renderer => !renderer.PreferHighRefreshRate),
                $"The launch variables changed the other scenes: {Settings(renderers)}.");
            results.Add("PASS D3 PAGECURL_DEMO_SCENE=Benchmark applies the mesh, drawing, graphics view, lighting and 120 Hz variables to the scene");
        }
        finally
        {
            foreach (var (name, value) in saved) Environment.SetEnvironmentVariable(name, value);
        }
    }

    // D1: scene views are created on first open; open them before the
    // lookups, then return to the current scene.
    private static PageTurnView[] SceneRenderers(MainPage page, string current)
    {
        foreach (var scene in new[] { "Spread", "Content", current }) Click(page, scene + "SceneButton");
        return Renderers(page);
    }

    private static PageTurnView[] Renderers(MainPage page) => new[]
    {
        page.FindByName<PageTurnView>("SinglePageView"),
        page.FindByName<PageSpreadView>("SpreadPageView").Overlay,
        page.FindByName<PageCurlView>("ContentPageView").Renderer,
    };

    private static string Settings(IEnumerable<PageTurnView> renderers) =>
        string.Join(",", renderers.Select(renderer => $"{renderer.RenderBackend}/{renderer.GpuApi}/{renderer.LightingQuality}"));
}
