using System.Diagnostics;
using System.Globalization;
using PageCurl.Core;
using Microsoft.Maui.Controls.Internals;
using PageCurl.Demo.Views;
using PageCurl.Maui;

namespace PageCurl.Demo;

public partial class MainPage : ContentPage
{
    private const double CompactBreakpoint = 720;
    private static readonly PageAnchor[] AnchorValues =
    {
        PageAnchor.Auto,
        PageAnchor.Top,
        PageAnchor.Right,
        PageAnchor.Bottom,
        PageAnchor.Left,
        PageAnchor.TopLeft,
        PageAnchor.TopRight,
        PageAnchor.BottomRight,
        PageAnchor.BottomLeft,
    };
    private static readonly float[] RatioValues = { 0f, 0.68f, 0.75f, 1f };
    private static readonly PageMeshTessellation[] MeshValues =
        { PageMeshTessellation.Auto, PageMeshTessellation.Grid, PageMeshTessellation.Adaptive };
    private static readonly PageRenderBackend[] BackendValues =
        { PageRenderBackend.Auto, PageRenderBackend.Gpu, PageRenderBackend.Software };
    private static readonly PageGpuApi[] GpuApiValues = { PageGpuApi.Auto, PageGpuApi.OpenGL, PageGpuApi.Metal };
    private static readonly PageLightingQuality[] LightingValues =
        { PageLightingQuality.Auto, PageLightingQuality.Vertex, PageLightingQuality.Shader };

    private static readonly int PageCount = DemoPageCopy.Pages.Count;

    private readonly Dictionary<ShowcaseScene, PageNavigationState> _navigation = new()
    {
        [ShowcaseScene.Single] = new(PageCount),
        [ShowcaseScene.Content] = new(PageCount),
        [ShowcaseScene.Benchmark] = new(PageCount),
        // The note, then the answer under it.
        [ShowcaseScene.Peel] = new(2),
        // January to December.
        [ShowcaseScene.Calendar] = new(CalendarCopy.Months.Count),
    };
    private readonly PageSpreadNavigationState _spreadNavigation = new(PageCount);
    private readonly PageTurnHaptics _haptics = new();
    private readonly PerformanceMonitor _performance = new();
    private bool _scriptedTurnsRunning;
    private int _launchScriptedTurns;
    private DemoPageSet? _pageSet;
    private int? _spreadContentIndex;
    private InteractivePageView? _interactivePage;
    private VideoPosterPageView? _videoPage;
    private ShowcaseScene _scene;
    private ShowcaseContentKind _contentKind = ShowcaseContentKind.Interactive;
    // Single's page back (folded in from the former Backside scene, plan
    // item D1): the front reversed by default, a plain color, or the next page.
    private PageBacksideMode _backsideMode = PageBacksideMode.MirroredFront;
    private bool _isCompact;
    private bool _pageActive;
    private int _lifecycleRevision;
    private int _sceneRevision;
    private Window? _observedWindow;
    private (int Lifecycle, int Scene)? _interactiveRefreshEpoch;
    private Task? _interactiveRefreshTask;

    // The Spread and Content scene views, created on first open so only the
    // scenes a person opens own a GPU surface (plan item D1).
    private PageSpreadView? _spreadView;
    private PageCurlView? _contentView;

    // The Benchmark scene's renderer (plan item D3), created on first open
    // so the other scenes keep their surfaces and settings. Its mesh is fixed
    // when a view is created, so a mesh change replaces the view.
    private PageTurnView? _benchmarkView;
    private PageMeshTessellation _benchmarkTessellation;
    private PageRenderBackend _benchmarkBackend;
    private PageGpuApi _benchmarkGpuApi;
    private PageLightingQuality _benchmarkLighting;
    private bool _benchmarkHighRefresh;

    // The Peel scene (plan item D4): a sticky note pinned at its top-left
    // corner, so a drag from any free edge peels it around a cone to reveal
    // the answer underneath. Created on first open; its anchor and square
    // shape are fixed, so the Anchor and Page shape options do not apply.
    // The demo owns the two images and disposes them when the page goes away.
    internal const PageAnchor PeelAnchor = PageAnchor.TopLeft;
    private PageTurnView? _peelView;
    private PeelNoteImages? _peelImages;

    // The Calendar scene (plan item D5): month pages bound along the top
    // edge, so a drag from the bottom edge flips the month up and over the
    // binding. Created on first open; its anchor and page shape are fixed, so
    // the Anchor and Page shape options do not apply. The demo owns the
    // month images (drawn when first shown) and disposes them when the page
    // goes away.
    internal const PageAnchor CalendarAnchor = PageAnchor.Top;
    private PageTurnView? _calendarView;
    private CalendarPageImages? _calendarImages;

    // The Magazine scene (plan item D6): a spread whose pictures run across
    // both pages; each page shows one half of its spread's picture, so the
    // turning sheet carries the next picture's left half on its back.
    // Created on first open; its page shape is fixed, so the Page shape
    // option does not apply. The demo owns the pictures (drawn when first
    // shown) and disposes them when the page goes away.
    private readonly PageSpreadNavigationState _magazineNavigation = new(MagazineCopy.PageCount);
    private PageSpreadView? _magazineView;
    private LazyImageSet? _magazineImages;
    private int? _magazineContentIndex;

    // The Book scene (plan item D7): two chapters of a public-domain novel,
    // set into pages once (BookPagination) and drawn as text (BookPageView).
    // Only the six pages a spread needs (the open pages, the backs of the
    // sheets that can turn and the pages under them) exist as views at any
    // time, and the spread's snapshots follow those views, so memory does not
    // grow with the page count. A slider under the book jumps to any spread.
    // Created on first open; its page shape is fixed, so the Page shape option
    // does not apply.
    private BookPageStyle? _bookStyle;
    private PageSpreadNavigationState? _bookNavigation;
    private PageSpreadView? _bookView;
    private Grid? _bookScene;
    private Slider? _bookScrubber;
    private Label? _bookScrubberLabel;
    private int? _bookContentIndex;
    private bool _bookScrubbing;
    private bool _bookScrubberSync;

    public MainPage()
    {
        InitializeComponent();
        AnchorPicker.ItemsSource = new[]
        {
            "Auto", "Top", "Right", "Bottom", "Left",
            "Top left", "Top right", "Bottom right", "Bottom left",
        };
        RatioPicker.ItemsSource = new[]
        {
            "Use content (3:4)", "Paperback (0.68)", "Classic (3:4)", "Square (1:1)",
        };
        BenchmarkMeshPicker.ItemsSource = new[] { "Automatic", "Grid", "Adaptive" };
        BenchmarkBackendPicker.ItemsSource = new[] { "Automatic", "Graphics card only", "CPU" };
        BenchmarkGpuApiPicker.ItemsSource = new[] { "Automatic", "OpenGL", "Metal" };
        BenchmarkLightingPicker.ItemsSource = new[] { "Automatic", "Per vertex", "Highlight and shadows" };
        BenchmarkGpuApiOption.IsVisible = PerformanceMonitor.MetalAvailable;
        AnchorPicker.SelectedIndex = 0;
        RatioPicker.SelectedIndex = 2;
        BenchmarkMeshPicker.SelectedIndex = 0;
        BenchmarkBackendPicker.SelectedIndex = 0;
        BenchmarkGpuApiPicker.SelectedIndex = 0;
        BenchmarkLightingPicker.SelectedIndex = 0;
        SinglePageView.BacksideColor = Color.FromArgb("#D5CBAF");
        HapticsSwitch.IsToggled = PageTurnHaptics.IsMobilePlatform;
        _haptics.Enabled = HapticsSwitch.IsToggled;
        SizeChanged += OnPageSizeChanged;
        MobileSceneScroll.SizeChanged += (_, _) => RevealSelectedSceneButton();
        MobileSceneRow.SizeChanged += (_, _) => RevealSelectedSceneButton();
        _performance.Updated += (_, _) => UpdatePerformanceOverlay();
        EnsureResources();
        SelectScene(ShowcaseScene.Single);
        ApplyLaunchEnvironment();
    }

    // Evidence runs on simulators and devices (simctl passes SIMCTL_CHILD_
    // variables): PAGECURL_DEMO_GPU_API=Metal or OpenGL starts with the
    // performance overlay and that GPU view (Auto: the library's choice);
    // PAGECURL_DEMO_SCRIPTED_TURNS=<n> also runs n scripted turns on the first
    // page and prints the report.
    // PAGECURL_DEMO_SCENE=Benchmark opens the Benchmark scene instead and
    // applies PAGECURL_DEMO_MESH, PAGECURL_DEMO_BACKEND, PAGECURL_DEMO_GPU_API
    // and PAGECURL_DEMO_LIGHTING to its pickers (plan item D3) and
    // PAGECURL_DEMO_HIGH_REFRESH=true to its 120 Hz switch (plan item R2); the scripted
    // turns then run there.
    private void ApplyLaunchEnvironment()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("PAGECURL_DEMO_SCENE"), nameof(ShowcaseScene.Benchmark), StringComparison.OrdinalIgnoreCase))
        {
            ApplyBenchmarkLaunchEnvironment();
            return;
        }

        if (Enum.TryParse<PageGpuApi>(Environment.GetEnvironmentVariable("PAGECURL_DEMO_GPU_API"), ignoreCase: true, out var api)
            && Enum.IsDefined(api))
        {
            PerformanceSwitch.IsToggled = true;
            MetalRenderingSwitch.IsToggled = api == PageGpuApi.Metal && PerformanceMonitor.MetalAvailable;
            // Explicit, so a GL run stays on SkiaSharp's view whatever Auto
            // resolves to (plan item R6 can make it Metal).
            if (api == PageGpuApi.OpenGL) ApplyGpuApi(PageGpuApi.OpenGL);
        }

        // PAGECURL_DEMO_LIGHTING=Shader starts with the overlay and shader
        // lighting on (plan item R7), for S6 comparisons.
        if (Enum.TryParse<PageLightingQuality>(Environment.GetEnvironmentVariable("PAGECURL_DEMO_LIGHTING"), ignoreCase: true, out var lighting)
            && lighting == PageLightingQuality.Shader)
        {
            PerformanceSwitch.IsToggled = true;
            ShaderLightingSwitch.IsToggled = true;
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("PAGECURL_DEMO_SCRIPTED_TURNS"), NumberStyles.None, CultureInfo.InvariantCulture, out var turns)
            && turns > 0)
        {
            PerformanceSwitch.IsToggled = true;
            _launchScriptedTurns = turns;
        }
    }

    private void ApplyBenchmarkLaunchEnvironment()
    {
        SelectLaunchValue(BenchmarkMeshPicker, MeshValues, "PAGECURL_DEMO_MESH");
        SelectLaunchValue(BenchmarkBackendPicker, BackendValues, "PAGECURL_DEMO_BACKEND");
        if (PerformanceMonitor.MetalAvailable) SelectLaunchValue(BenchmarkGpuApiPicker, GpuApiValues, "PAGECURL_DEMO_GPU_API");
        SelectLaunchValue(BenchmarkLightingPicker, LightingValues, "PAGECURL_DEMO_LIGHTING");
        if (bool.TryParse(Environment.GetEnvironmentVariable("PAGECURL_DEMO_HIGH_REFRESH"), out var highRefresh))
            BenchmarkHighRefreshSwitch.IsToggled = highRefresh;
        SelectScene(ShowcaseScene.Benchmark);
        if (int.TryParse(Environment.GetEnvironmentVariable("PAGECURL_DEMO_SCRIPTED_TURNS"), NumberStyles.None, CultureInfo.InvariantCulture, out var turns)
            && turns > 0)
        {
            _launchScriptedTurns = turns;
        }

        static void SelectLaunchValue<T>(Picker picker, T[] values, string variable) where T : struct, Enum
        {
            if (Enum.TryParse<T>(Environment.GetEnvironmentVariable(variable), ignoreCase: true, out var value) && Enum.IsDefined(value))
                picker.SelectedIndex = Array.IndexOf(values, value);
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        ObserveWindow(Window);
        _pageActive = true;
        _lifecycleRevision++;
        EnsureResources();
        UpdateResponsiveLayout(Width);
        UpdateActiveSceneContent();
        if (PerformanceOverlayShown) _performance.Start(Dispatcher, ActiveRenderer);
        if (_launchScriptedTurns > 0)
        {
            var turns = _launchScriptedTurns;
            _launchScriptedTurns = 0;
            _ = RunLaunchScriptedTurnsAsync(turns);
        }
    }

    protected override void OnDisappearing()
    {
        ObserveWindow(null);
        _performance.Stop();
        _pageActive = false;
        _lifecycleRevision++;
        CancelAllInteractions();
        ClearAllContent();
        _spreadContentIndex = null;
        _magazineContentIndex = null;
        _bookContentIndex = null;
        if (_interactivePage is not null) _interactivePage.ContentChanged -= OnInteractiveContentChanged;
        _interactivePage = null;
        _videoPage?.Dispose();
        _videoPage = null;
        _pageSet?.Dispose();
        _pageSet = null;
        _peelImages?.Dispose();
        _peelImages = null;
        _calendarImages?.Dispose();
        _calendarImages = null;
        _magazineImages?.Dispose();
        _magazineImages = null;
        base.OnDisappearing();
    }

    private void ObserveWindow(Window? window)
    {
        if (ReferenceEquals(_observedWindow, window)) return;
        if (_observedWindow is not null)
        {
            _observedWindow.Stopped -= OnWindowStopped;
            _observedWindow.Resumed -= OnWindowResumed;
        }
        _observedWindow = window;
        if (window is not null)
        {
            window.Stopped += OnWindowStopped;
            window.Resumed += OnWindowResumed;
        }
    }

    private void OnWindowStopped(object? sender, EventArgs e)
    {
        _lifecycleRevision++;
        CancelAllInteractions();
        _videoPage?.SetActive(false);
    }

    private void OnWindowResumed(object? sender, EventArgs e)
    {
        if (_pageActive)
            _videoPage?.SetActive(_scene == ShowcaseScene.Content
                && _contentKind == ShowcaseContentKind.Video);
    }

    private void OnSceneClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string value }
            && Enum.TryParse<ShowcaseScene>(value, out var scene))
        {
            SelectScene(scene);
        }
    }

    private void SelectScene(ShowcaseScene scene)
    {
        _sceneRevision++;
        CancelAllInteractions();
        _scene = scene;
        StatusLabel.Text = "Ready";
        _haptics.Reset();
        _videoPage?.SetActive(scene == ShowcaseScene.Content
            && _contentKind == ShowcaseContentKind.Video);
        SinglePageView.IsVisible = scene == ShowcaseScene.Single;
        if (scene == ShowcaseScene.Spread) EnsureSpreadView();
        if (scene == ShowcaseScene.Content) EnsureContentView();
        if (scene == ShowcaseScene.Benchmark) EnsureBenchmarkView();
        if (scene == ShowcaseScene.Peel) EnsurePeelView();
        if (scene == ShowcaseScene.Calendar) EnsureCalendarView();
        if (scene == ShowcaseScene.Magazine) EnsureMagazineView();
        if (scene == ShowcaseScene.Book) EnsureBookView();
        if (_spreadView is not null) _spreadView.IsVisible = scene == ShowcaseScene.Spread;
        if (_contentView is not null) _contentView.IsVisible = scene == ShowcaseScene.Content;
        if (_benchmarkView is not null) _benchmarkView.IsVisible = scene == ShowcaseScene.Benchmark;
        if (_peelView is not null) _peelView.IsVisible = scene == ShowcaseScene.Peel;
        if (_calendarView is not null) _calendarView.IsVisible = scene == ShowcaseScene.Calendar;
        if (_magazineView is not null) _magazineView.IsVisible = scene == ShowcaseScene.Magazine;
        if (_bookView is not null) _bookScene!.IsVisible = _bookView.IsVisible = scene == ShowcaseScene.Book;
        UpdatePerformanceOverlayVisibility();
        ContentOptions.IsVisible = scene == ShowcaseScene.Content;
        BacksideOptions.IsVisible = scene == ShowcaseScene.Single;
        BenchmarkOptions.IsVisible = scene == ShowcaseScene.Benchmark;
        PerformanceSwitchGroup.IsVisible = scene != ShowcaseScene.Benchmark;
        AnchorOptions.IsVisible = scene is not (ShowcaseScene.Spread or ShowcaseScene.Peel or ShowcaseScene.Calendar or ShowcaseScene.Magazine or ShowcaseScene.Book);
        RatioOptions.IsVisible = scene is not (ShowcaseScene.Peel or ShowcaseScene.Calendar or ShowcaseScene.Magazine or ShowcaseScene.Book);
        SceneTitleLabel.Text = scene switch
        {
            ShowcaseScene.Single => "One page",
            ShowcaseScene.Spread => "Open spread",
            ShowcaseScene.Content => "Live content",
            ShowcaseScene.Benchmark => "Benchmark",
            ShowcaseScene.Peel => "Peel to reveal",
            ShowcaseScene.Calendar => "Calendar flip",
            ShowcaseScene.Magazine => "Magazine spread",
            ShowcaseScene.Book => "Book reader",
            _ => "Page curl",
        };
        OptionsTitleLabel.Text = scene switch
        {
            ShowcaseScene.Content => "Content options",
            ShowcaseScene.Spread => "Spread options",
            ShowcaseScene.Benchmark => "Benchmark options",
            ShowcaseScene.Peel => "Note options",
            ShowcaseScene.Calendar => "Calendar options",
            ShowcaseScene.Magazine => "Magazine options",
            ShowcaseScene.Book => "Book options",
            _ => "Page options",
        };
        PageHintLabel.Text = scene switch
        {
            ShowcaseScene.Spread => "Drag the outer edge of either page.",
            ShowcaseScene.Content => "Use the live view, then curl from its edge.",
            ShowcaseScene.Benchmark => "Turn pages and watch the frame times.",
            ShowcaseScene.Peel => "Peel the note from its lower-right corner.",
            ShowcaseScene.Calendar => "Lift the bottom edge up over the top.",
            ShowcaseScene.Magazine => "Drag the outer edge of either page.",
            ShowcaseScene.Book => "Drag the outer edge of either page.",
            _ => "Drag from any free edge or corner.",
        };
        DetailLabel.Text = scene switch
        {
            ShowcaseScene.Spread => "Turn the right page forward or the left page backward.",
            ShowcaseScene.Content => "Choose View or Video in Options.",
            ShowcaseScene.Benchmark => "Choose the mesh, drawing and lighting in Options, then turn 20 pages.",
            ShowcaseScene.Peel => "Its top-left corner stays stuck. Peel past halfway, or use Next, to see the answer.",
            ShowcaseScene.Calendar => "The top edge stays bound. Lift from the right half for the next month, or the left half for the previous one.",
            ShowcaseScene.Magazine => "Each picture runs across the fold. The turning page carries half of the next one.",
            ShowcaseScene.Book => "The first two chapters of Alice’s Adventures in Wonderland. Use the slider under the book to jump to any page.",
            _ => "The page follows the pointer without stretching.",
        };

        UpdateActiveSceneContent();
        UpdateSelectionStyles();
        RevealSelectedSceneButton();
        if (_isCompact)
        {
            SetMobileOptionsOpen(false);
        }
    }

    private Button MobileSceneButton(ShowcaseScene scene) => scene switch
    {
        ShowcaseScene.Spread => MobileSpreadSceneButton,
        ShowcaseScene.Content => MobileContentSceneButton,
        ShowcaseScene.Benchmark => MobileBenchmarkSceneButton,
        ShowcaseScene.Peel => MobilePeelSceneButton,
        ShowcaseScene.Calendar => MobileCalendarSceneButton,
        ShowcaseScene.Magazine => MobileMagazineSceneButton,
        ShowcaseScene.Book => MobileBookSceneButton,
        _ => MobileSingleSceneButton,
    };

    // Compact layout: scroll the scene row so the selected button is fully
    // visible (SceneRowScroll). Runs again when the row is laid out, so a
    // scene chosen before layout (a launch variable) is revealed too.
    private void RevealSelectedSceneButton()
    {
        if (!_isCompact) return;
        var button = MobileSceneButton(_scene);
        var viewport = MobileSceneScroll.Width;
        if (viewport <= 0 || button.Width <= 0) return;
        var target = SceneRowScroll.OffsetToReveal(MobileSceneScroll.ScrollX, viewport, MobileSceneRow.Width, button.X, button.Width);
        if (Math.Abs(target - MobileSceneScroll.ScrollX) < 0.5) return;
        _ = ScrollSceneRowAsync(target);
    }

    private async Task ScrollSceneRowAsync(double x)
    {
        try
        {
            await MobileSceneScroll.ScrollToAsync(x, 0, animated: false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Scene row scroll failed: {ex.Message}");
        }
    }

    private void OnPreviousClicked(object? sender, EventArgs e) =>
        RequestTurn(PageTurnDirection.Backward);

    private void OnNextClicked(object? sender, EventArgs e) =>
        RequestTurn(PageTurnDirection.Forward);

    private bool RequestTurn(PageTurnDirection direction)
    {
        StatusLabel.Text = "Turning";
        PreviousButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        MobilePreviousButton.IsEnabled = false;
        MobileNextButton.IsEnabled = false;
        var started = _scene switch
        {
            ShowcaseScene.Single => SinglePageView.TryTurn(direction),
            ShowcaseScene.Spread when direction == PageTurnDirection.Forward => EnsureSpreadView().TryTurnForward(),
            ShowcaseScene.Spread => EnsureSpreadView().TryTurnBackward(),
            ShowcaseScene.Content => EnsureContentView().TryTurn(direction),
            ShowcaseScene.Benchmark => EnsureBenchmarkView().TryTurn(direction),
            ShowcaseScene.Peel => EnsurePeelView().TryTurn(direction),
            ShowcaseScene.Calendar => EnsureCalendarView().TryTurn(direction),
            ShowcaseScene.Magazine when direction == PageTurnDirection.Forward => EnsureMagazineView().TryTurnForward(),
            ShowcaseScene.Magazine => EnsureMagazineView().TryTurnBackward(),
            ShowcaseScene.Book when direction == PageTurnDirection.Forward => EnsureBookView().TryTurnForward(),
            ShowcaseScene.Book => EnsureBookView().TryTurnBackward(),
            _ => false,
        };
        if (!started)
        {
            StatusLabel.Text = "Not available";
            UpdateNavigationButtons();
        }

        return started;
    }

    private PageTurnView ActiveRenderer => _scene switch
    {
        ShowcaseScene.Spread => EnsureSpreadView().Overlay,
        ShowcaseScene.Content => EnsureContentView().Renderer,
        ShowcaseScene.Benchmark => EnsureBenchmarkView(),
        ShowcaseScene.Peel => EnsurePeelView(),
        ShowcaseScene.Calendar => EnsureCalendarView(),
        ShowcaseScene.Magazine => EnsureMagazineView().Overlay,
        ShowcaseScene.Book => EnsureBookView().Overlay,
        _ => SinglePageView,
    };

    /// <summary>The Benchmark scene's renderer, or null before the scene first opens.</summary>
    internal PageTurnView? BenchmarkPageView => _benchmarkView;

    // The overlay shows while its switch is on, and always in the Benchmark scene.
    private bool PerformanceOverlayShown => PerformanceSwitch.IsToggled || _scene == ShowcaseScene.Benchmark;

    private void UpdatePerformanceOverlayVisibility()
    {
        var shown = PerformanceOverlayShown;
        PerformanceOverlay.IsVisible = shown;
        if (!shown)
        {
            _performance.Stop();
            return;
        }

        if (_pageActive) _performance.Start(Dispatcher, ActiveRenderer);
        UpdatePerformanceOverlay();
    }

    private void OnPerformanceToggled(object? sender, ToggledEventArgs e)
    {
        PerformanceOverlay.IsVisible = PerformanceOverlayShown;
        ScriptedTurnsButton.IsVisible = e.Value;
        SoftwareRenderingOption.IsVisible = e.Value;
        MetalRenderingOption.IsVisible = e.Value && PerformanceMonitor.MetalAvailable;
        ShaderLightingOption.IsVisible = e.Value;
        if (!e.Value)
        {
            // A hidden switch must not keep the CPU, Metal or lighting path on,
            // and the explicit GL choice ends with the overlay: back to Auto.
            SoftwareRenderingSwitch.IsToggled = false;
            MetalRenderingSwitch.IsToggled = false;
            ShaderLightingSwitch.IsToggled = false;
            if (SinglePageView.GpuApi != PageGpuApi.Auto) ApplyGpuApi(PageGpuApi.Auto);
        }
        else
        {
            PerformanceRunLabel.IsVisible = false;
        }

        UpdatePerformanceOverlayVisibility();
    }

    // Every scene's renderer: Auto (GPU, CPU fallback) or forced CPU drawing.
    // Takes effect through UsePageCurl() in MauiProgram.
    private void OnSoftwareRenderingToggled(object? sender, ToggledEventArgs e)
    {
        var backend = e.Value ? PageRenderBackend.Software : PageRenderBackend.Auto;
        foreach (var renderer in SceneRenderers()) renderer.RenderBackend = backend;
        _performance.Reset();
    }

    // Every scene's GPU view while the overlay compares them: the Metal view
    // the PageCurl handler hosts on iOS and Mac Catalyst, or SkiaSharp's own
    // view (OpenGL). Both are explicit, so the comparison holds whatever Auto
    // resolves to (plan item R6 can make it Metal); with the overlay hidden the
    // views return to Auto. Applies while drawing on the GPU; takes effect
    // through UsePageCurl() in MauiProgram.
    private void OnMetalRenderingToggled(object? sender, ToggledEventArgs e) =>
        ApplyGpuApi(e.Value ? PageGpuApi.Metal : PerformanceOverlay.IsVisible ? PageGpuApi.OpenGL : PageGpuApi.Auto);

    // Every scene's lighting: the GPU lighting shader (plan item R7) or Auto,
    // which shades per vertex until the library default changes. The CPU
    // backend always shades per vertex. Works with or without UsePageCurl().
    private void OnShaderLightingToggled(object? sender, ToggledEventArgs e)
    {
        var quality = e.Value ? PageLightingQuality.Shader : PageLightingQuality.Auto;
        foreach (var renderer in SceneRenderers()) renderer.LightingQuality = quality;
        _performance.Reset();
    }

    private void ApplyGpuApi(PageGpuApi api)
    {
        foreach (var renderer in SceneRenderers()) renderer.GpuApi = api;
        _performance.Reset();
    }

    // The renderers of the Single, Spread, Content, Peel, Calendar, Magazine and Book scenes created so far.
    // Scenes opened later copy Single's settings (EnsureSpreadView, EnsureContentView, EnsurePeelView, EnsureCalendarView, EnsureMagazineView, EnsureBookView).
    private IEnumerable<PageTurnView> SceneRenderers()
    {
        yield return SinglePageView;
        if (_spreadView is not null) yield return _spreadView.Overlay;
        if (_contentView is not null) yield return _contentView.Renderer;
        if (_peelView is not null) yield return _peelView;
        if (_calendarView is not null) yield return _calendarView;
        if (_magazineView is not null) yield return _magazineView.Overlay;
        if (_bookView is not null) yield return _bookView.Overlay;
    }

    private PageSpreadView EnsureSpreadView()
    {
        if (_spreadView is not null) return _spreadView;
        var view = new PageSpreadView
        {
            IsVisible = _scene == ShowcaseScene.Spread,
            PageAspectRatio = SinglePageView.PageAspectRatio > 0 ? SinglePageView.PageAspectRatio : 0.75f,
            GutterWidth = 2,
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            ReduceMotion = SinglePageView.ReduceMotion,
        };
        CopyRendererSettings(view.Overlay);
        SemanticProperties.SetDescription(view, "Two-page spread. Drag the outer edge of either page.");
        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        view.SnapshotFailed += OnSnapshotFailed;
        view.PropertyChanged += (_, e) =>
        {
            if (_scene == ShowcaseScene.Spread && e.PropertyName is nameof(PageSpreadView.CanTurnForward) or nameof(PageSpreadView.CanTurnBackward))
                UpdateNavigationButtons();
        };
        AddSceneView(view, "SpreadPageView");
        return _spreadView = view;
    }

    private PageCurlView EnsureContentView()
    {
        if (_contentView is not null) return _contentView;
        var view = new PageCurlView
        {
            IsVisible = _scene == ShowcaseScene.Content,
            PageAspectRatio = SinglePageView.PageAspectRatio,
            LockedAnchor = SinglePageView.LockedAnchor,
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            ReduceMotion = SinglePageView.ReduceMotion,
        };
        CopyRendererSettings(view.Renderer);
        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        view.SnapshotFailed += OnSnapshotFailed;
        AddSceneView(view, "ContentPageView");
        return _contentView = view;
    }

    // The overlay's drawing, graphics view and lighting switches set every
    // scene renderer alike; Single always has the current values.
    private void CopyRendererSettings(PageTurnView renderer)
    {
        renderer.RenderBackend = SinglePageView.RenderBackend;
        renderer.GpuApi = SinglePageView.GpuApi;
        renderer.LightingQuality = SinglePageView.LightingQuality;
    }

    private PageTurnView EnsurePeelView()
    {
        if (_peelView is not null) return _peelView;
        var view = new PageTurnView
        {
            IsVisible = _scene == ShowcaseScene.Peel,
            ContentScale = SinglePageView.ContentScale,
            LockedAnchor = PeelAnchor,
            PageAspectRatio = 1f,
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            ReduceMotion = SinglePageView.ReduceMotion,
            // The note's paper shows on its back as it peels away.
            BacksideMode = PageBacksideMode.SolidColor,
            BacksideColor = Color.FromRgb(PeelNoteImages.NoteBackColor.Red, PeelNoteImages.NoteBackColor.Green, PeelNoteImages.NoteBackColor.Blue),
        };
        CopyRendererSettings(view);
        if (Application.Current?.Resources is { } resources
            && resources.TryGetValue("StageLight", out var light) && light is Color lightColor
            && resources.TryGetValue("StageDark", out var dark) && dark is Color darkColor)
        {
            view.SetAppThemeColor(PageTurnView.SurfaceColorProperty, lightColor, darkColor);
        }

        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        AddSceneView(view, "PeelPageView");
        _peelView = view;
        UpdatePeelDescription();
        return view;
    }

    // What the page shows, for screen readers: the question while the note
    // covers the answer, then the answer.
    private void UpdatePeelDescription()
    {
        if (_peelView is null) return;
        SemanticProperties.SetDescription(_peelView, _navigation[ShowcaseScene.Peel].PageIndex == 0
            ? $"Sticky note: {PeelNoteCopy.Question} Peel it from the lower-right corner, or use Next, to see the answer."
            : $"Answer: {PeelNoteCopy.Answer} Use Previous to stick the note back.");
    }

    private PageTurnView EnsureCalendarView()
    {
        if (_calendarView is not null) return _calendarView;
        var view = new PageTurnView
        {
            IsVisible = _scene == ShowcaseScene.Calendar,
            ContentScale = SinglePageView.ContentScale,
            LockedAnchor = CalendarAnchor,
            PageAspectRatio = CalendarPageImages.AspectRatio,
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            ReduceMotion = SinglePageView.ReduceMotion,
            // The plain back of a month page shows as it flips over the binding.
            BacksideMode = PageBacksideMode.SolidColor,
            BacksideColor = Color.FromRgb(CalendarPageImages.BackColor.Red, CalendarPageImages.BackColor.Green, CalendarPageImages.BackColor.Blue),
        };
        CopyRendererSettings(view);
        if (Application.Current?.Resources is { } resources
            && resources.TryGetValue("StageLight", out var light) && light is Color lightColor
            && resources.TryGetValue("StageDark", out var dark) && dark is Color darkColor)
        {
            view.SetAppThemeColor(PageTurnView.SurfaceColorProperty, lightColor, darkColor);
        }

        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        AddSceneView(view, "CalendarPageView");
        _calendarView = view;
        return view;
    }

    private PageSpreadView EnsureMagazineView()
    {
        if (_magazineView is not null) return _magazineView;
        var view = new PageSpreadView
        {
            IsVisible = _scene == ShowcaseScene.Magazine,
            PageAspectRatio = MagazineSpreadImages.PageAspectRatio,
            // A thin fold line; the pictures run straight across it.
            GutterWidth = 1,
            GutterColor = Color.FromArgb("#40000000"),
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            ReduceMotion = SinglePageView.ReduceMotion,
        };
        CopyRendererSettings(view.Overlay);
        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        view.SnapshotFailed += OnSnapshotFailed;
        view.PropertyChanged += (_, e) =>
        {
            if (_scene == ShowcaseScene.Magazine && e.PropertyName is nameof(PageSpreadView.CanTurnForward) or nameof(PageSpreadView.CanTurnBackward))
                UpdateNavigationButtons();
        };
        AddSceneView(view, "MagazinePageView");
        return _magazineView = view;
    }

    private PageSpreadView EnsureBookView()
    {
        if (_bookView is not null) return _bookView;
        var style = _bookStyle ??= new BookPageStyle(BookPagination.Load());
        var navigation = _bookNavigation = new PageSpreadNavigationState(style.Book.PageCount);
        var shown = _scene == ShowcaseScene.Book;
        var view = new PageSpreadView
        {
            IsVisible = shown,
            PageAspectRatio = BookPageStyle.PageAspectRatio,
            GutterWidth = 2,
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            ReduceMotion = SinglePageView.ReduceMotion,
        };
        CopyRendererSettings(view.Overlay);
        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        view.SnapshotFailed += OnSnapshotFailed;
        view.PropertyChanged += (_, e) =>
        {
            if (_scene == ShowcaseScene.Book && e.PropertyName is nameof(PageSpreadView.CanTurnForward) or nameof(PageSpreadView.CanTurnBackward))
                UpdateNavigationButtons();
        };
        // Sized before the spread lays out its pages, so they are laid out at the whole-pixel size.
        view.SizeChanged += (_, _) => FitBookPagesToPixels(view);

        // The slider picks a spread; while it is dragged it only previews
        // the pages, and the book moves when it is let go. Keyboard and
        // screen-reader adjustments move the book at once.
        var scrubber = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(1, SpreadCount(navigation) - 1),
            MinimumHeightRequest = 44,
            VerticalOptions = LayoutOptions.Center,
        };
        scrubber.ValueChanged += OnBookScrubberChanged;
        scrubber.DragStarted += (_, _) => _bookScrubbing = true;
        scrubber.DragCompleted += (_, _) =>
        {
            _bookScrubbing = false;
            GoToBookSpread((int)Math.Round(scrubber.Value));
        };
        var label = new Label { VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.End };
        if (Application.Current?.Resources.TryGetValue("QuietText", out var quiet) == true && quiet is Style quietStyle) label.Style = quietStyle;
        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 10,
            Padding = new Thickness(4, 0),
        };
        row.Add(scrubber, 0);
        row.Add(label, 1);
        var scene = new Grid
        {
            IsVisible = shown,
            RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
            RowSpacing = 8,
        };
        scene.Add(view, 0, 0);
        scene.Add(row, 0, 1);
        AddSceneView(scene, "BookScene");
        ((INameScope)this).RegisterName("BookPageView", view);
        ((INameScope)this).RegisterName("BookScrubber", scrubber);
        ((INameScope)this).RegisterName("BookScrubberLabel", label);
        _bookScene = scene;
        _bookScrubber = scrubber;
        _bookScrubberLabel = label;
        _bookView = view;
        SyncBookScrubber();
        return view;
    }

    // Book pages are a whole number of pixels where the display scale allows
    // it (BookPageStyle.WholePixelPageHeight): the spread's padding trims its
    // height to that page height, and the page width follows from the aspect.
    private static void FitBookPagesToPixels(PageSpreadView view)
    {
        if (view.Width <= 0 || view.Height <= 0) return;
        var padding = BookPageStyle.WholePixelPageHeight(view.Width, view.Height, DisplayScale(view)) is { } pageHeight
            ? new Thickness(0, (view.Height - pageHeight) / 2)
            : new Thickness(0);
        if (view.Padding != padding) view.Padding = padding;
    }

    // Pixels per point where the view is shown.
    private static double DisplayScale(View view)
    {
#if IOS || MACCATALYST
        if (view.Handler?.PlatformView is UIKit.UIView native && native.TraitCollection.DisplayScale > 0)
            return native.TraitCollection.DisplayScale;
#endif
        return view.Window?.DisplayDensity is float density && density > 0 ? density : 1;
    }

    private static int SpreadCount(PageSpreadNavigationState navigation) => (navigation.PageCount + 1) / 2;

    private void OnBookScrubberChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_bookScrubberSync || _bookNavigation is not { } navigation) return;
        var target = Math.Clamp((int)Math.Round(e.NewValue), 0, SpreadCount(navigation) - 1);
        if (_bookScrubbing)
        {
            ShowBookScrubberValue(target);
            return;
        }

        GoToBookSpread(target);
    }

    // A jump replaces the open spread and its neighbours. A turn in
    // progress returns first (CancelInteraction completes it uncommitted),
    // so no completion can land on the new spread.
    private void GoToBookSpread(int spreadIndex)
    {
        if (_bookView is not { } view || _bookNavigation is not { } current) return;
        var target = Math.Clamp(spreadIndex, 0, SpreadCount(current) - 1);
        if (!_pageActive || target == current.SpreadIndex)
        {
            SyncBookScrubber();
            return;
        }

        view.CancelInteraction();
        var navigation = new PageSpreadNavigationState(current.PageCount);
        while (navigation.SpreadIndex < target && navigation.TryCommit(PageTurnDirection.Forward))
        {
        }

        _bookNavigation = navigation;
        if (_scene != ShowcaseScene.Book)
        {
            SyncBookScrubber();
            return;
        }

        StatusLabel.Text = "Moved";
        UpdateActiveSceneContent();
    }

    private void SyncBookScrubber()
    {
        if (_bookScrubber is not { } scrubber || _bookNavigation is not { } navigation) return;
        _bookScrubberSync = true;
        try
        {
            if (!_bookScrubbing) scrubber.Value = navigation.SpreadIndex;
        }
        finally
        {
            _bookScrubberSync = false;
        }

        ShowBookScrubberValue(navigation.SpreadIndex);
    }

    // The pages and chapter of a spread, beside the slider and for screen readers.
    private void ShowBookScrubberValue(int spreadIndex)
    {
        if (_bookStyle is not { } style || _bookScrubberLabel is not { } label || _bookScrubber is not { } scrubber) return;
        var book = style.Book;
        var left = spreadIndex * 2;
        var chapter = book.Pages[left].ChapterIndex >= 0 || left + 1 >= book.PageCount
            ? book.Pages[left].ChapterIndex
            : book.Pages[left + 1].ChapterIndex;
        var chapterLabel = chapter >= 0 ? book.Chapters[chapter].Label.TrimEnd('.') : "Title page";
        label.Text = $"{BookCopy.Pages(left, book.PageCount)} · {chapterLabel}";
        SemanticProperties.SetDescription(scrubber, $"{BookCopy.ScrubberDescription}. {BookCopy.ScrubberValue(left, book.PageCount, chapterLabel)}");
    }

    // Below the performance overlay; the view keeps the name it had in XAML.
    private void AddSceneView(View view, string name)
    {
        StageHost.Children.Insert(StageHost.Children.IndexOf(PerformanceOverlay), view);
        ((INameScope)this).RegisterName(name, view);
    }

    // Benchmark scene (plan item D3): each picker applies to its own
    // renderer only; the other scenes keep the overlay switches above.
    private void OnBenchmarkMeshChanged(object? sender, EventArgs e)
    {
        if (BenchmarkMeshPicker.SelectedIndex < 0) return;
        var tessellation = MeshValues[BenchmarkMeshPicker.SelectedIndex];
        if (tessellation == _benchmarkTessellation) return;
        _benchmarkTessellation = tessellation;
        ReplaceBenchmarkView();
    }

    private void OnBenchmarkBackendChanged(object? sender, EventArgs e)
    {
        if (BenchmarkBackendPicker.SelectedIndex < 0) return;
        _benchmarkBackend = BackendValues[BenchmarkBackendPicker.SelectedIndex];
        if (_benchmarkView is null) return;
        _benchmarkView.RenderBackend = _benchmarkBackend;
        _performance.Reset();
    }

    private void OnBenchmarkGpuApiChanged(object? sender, EventArgs e)
    {
        if (BenchmarkGpuApiPicker.SelectedIndex < 0) return;
        _benchmarkGpuApi = GpuApiValues[BenchmarkGpuApiPicker.SelectedIndex];
        if (_benchmarkView is null) return;
        _benchmarkView.GpuApi = _benchmarkGpuApi;
        _performance.Reset();
    }

    private void OnBenchmarkLightingChanged(object? sender, EventArgs e)
    {
        if (BenchmarkLightingPicker.SelectedIndex < 0) return;
        _benchmarkLighting = LightingValues[BenchmarkLightingPicker.SelectedIndex];
        if (_benchmarkView is null) return;
        _benchmarkView.LightingQuality = _benchmarkLighting;
        _performance.Reset();
    }

    // Plan item R2: the public 120 Hz opt-in. It applies from the next turn on
    // the same renderer, so the view is not replaced.
    private void OnBenchmarkHighRefreshToggled(object? sender, ToggledEventArgs e)
    {
        _benchmarkHighRefresh = e.Value;
        if (_benchmarkView is null) return;
        _benchmarkView.PreferHighRefreshRate = _benchmarkHighRefresh;
        _performance.Reset();
    }

    private PageTurnView EnsureBenchmarkView()
    {
        if (_benchmarkView is not null) return _benchmarkView;
        var view = new PageTurnView(new PageCurlOptions { Tessellation = _benchmarkTessellation })
        {
            IsVisible = _scene == ShowcaseScene.Benchmark,
            ContentScale = SinglePageView.ContentScale,
            LockedAnchor = SinglePageView.LockedAnchor,
            PageChangeThreshold = SinglePageView.PageChangeThreshold,
            FlickEnabled = SinglePageView.FlickEnabled,
            PageAspectRatio = SinglePageView.PageAspectRatio,
            ReduceMotion = SinglePageView.ReduceMotion,
            RenderBackend = _benchmarkBackend,
            GpuApi = _benchmarkGpuApi,
            LightingQuality = _benchmarkLighting,
            PreferHighRefreshRate = _benchmarkHighRefresh,
        };
        if (Application.Current?.Resources is { } resources
            && resources.TryGetValue("StageLight", out var light) && light is Color lightColor
            && resources.TryGetValue("StageDark", out var dark) && dark is Color darkColor)
        {
            view.SetAppThemeColor(PageTurnView.SurfaceColorProperty, lightColor, darkColor);
        }

        SemanticProperties.SetDescription(view, "Benchmark page. Drag any free edge or corner.");
        view.PageTurnCompleted += OnPageTurnCompleted;
        view.PageChangeThresholdCrossed += OnThresholdCrossed;
        StageHost.Children.Insert(StageHost.Children.IndexOf(PerformanceOverlay), view);
        _benchmarkView = view;
        return view;
    }

    // A new mesh needs a new view; the page set stays owned by the demo.
    private void ReplaceBenchmarkView()
    {
        if (_benchmarkView is not { } old) return;
        _sceneRevision++;
        old.CancelInteraction();
        _benchmarkView = null;
        old.PageTurnCompleted -= OnPageTurnCompleted;
        old.PageChangeThresholdCrossed -= OnThresholdCrossed;
        StageHost.Children.Remove(old);
        old.FrontImage = null;
        old.BackImage = null;
        old.UnderPageImage = null;
        old.PreviousPageImage = null;
        old.Handler?.DisconnectHandler();
        if (_scene != ShowcaseScene.Benchmark) return;
        EnsureBenchmarkView();
        StatusLabel.Text = "Ready";
        UpdatePerformanceOverlayVisibility();
        UpdateActiveSceneContent();
    }

    private void UpdatePerformanceOverlay()
    {
        if (PerformanceOverlay.IsVisible) PerformanceMetricsLabel.Text = _performance.Describe();
    }

    private async void OnScriptedTurnsClicked(object? sender, EventArgs e) => await RunScriptedTurnsCommandAsync(20);

    private async Task RunScriptedTurnsCommandAsync(int turns)
    {
        if (_scriptedTurnsRunning) return;
        _scriptedTurnsRunning = true;
        SetScriptedRunControlsEnabled(false);
        try
        {
            await RunScriptedTurnsAsync(turns);
        }
        catch (Exception ex)
        {
            if (_pageActive) PerformanceRunLabel.Text = $"Run failed: {ex.Message}";
        }
        finally
        {
            _scriptedTurnsRunning = false;
            SetScriptedRunControlsEnabled(true);
        }
    }

    // Settings stay fixed while a run measures them.
    private void SetScriptedRunControlsEnabled(bool enabled)
    {
        ScriptedTurnsButton.IsEnabled = enabled;
        BenchmarkRunButton.IsEnabled = enabled;
        BenchmarkMeshPicker.IsEnabled = enabled;
        BenchmarkBackendPicker.IsEnabled = enabled;
        BenchmarkGpuApiPicker.IsEnabled = enabled;
        BenchmarkLightingPicker.IsEnabled = enabled;
        BenchmarkHighRefreshSwitch.IsEnabled = enabled;
    }

    // PAGECURL_DEMO_SCRIPTED_TURNS: once the first page has painted and the
    // surface has warmed up, run the turns and print the overlay's report.
    private async Task RunLaunchScriptedTurnsAsync(int turns)
    {
        var lifecycle = _lifecycleRevision;
        var deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 10);
        while (_pageActive && lifecycle == _lifecycleRevision && ActiveRenderer.PerformanceSnapshot.FrameCount == 0
            && Stopwatch.GetTimestamp() < deadline)
        {
            await Task.Delay(100);
        }

        await Task.Delay(2000);
        if (!_pageActive || lifecycle != _lifecycleRevision) return;
        await RunScriptedTurnsCommandAsync(turns);
        Console.WriteLine("PAGECURL_DEMO_RUN " + string.Join(" | ",
            (PerformanceMetricsLabel.Text + Environment.NewLine + PerformanceRunLabel.Text)
                .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)));
    }

    // Programmatic turns back to back through the same command path as the
    // Previous/Next buttons. Turns forward until the last page, then back.
    private async Task RunScriptedTurnsAsync(int turns)
    {
        var lifecycle = _lifecycleRevision;
        var sceneRevision = _sceneRevision;
        var target = ActiveRenderer;
        var direction = PageTurnDirection.Forward;
        var completed = 0;
        PerformanceRunLabel.IsVisible = true;
        PerformanceRunLabel.Text = $"Running {turns} turns…";
        _performance.Reset();
        var watch = Stopwatch.StartNew();
        for (var turn = 0; turn < turns && IsCurrent(); turn++)
        {
            if (AtBoundary(direction))
            {
                direction = direction == PageTurnDirection.Forward ? PageTurnDirection.Backward : PageTurnDirection.Forward;
            }

            // Live scenes may still be capturing the destination page.
            var deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 3);
            var started = false;
            while (IsCurrent() && !(started = RequestTurn(direction)) && Stopwatch.GetTimestamp() < deadline)
            {
                await Task.Delay(16);
            }

            if (!started) break;
            deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 5);
            while (IsCurrent() && target.Controller.Snapshot.State != PageTurnState.Idle && Stopwatch.GetTimestamp() < deadline)
            {
                await Task.Delay(8);
            }

            if (target.Controller.Snapshot.State != PageTurnState.Idle) break;
            completed++;
        }

        watch.Stop();
        if (!IsCurrent())
        {
            if (_pageActive) PerformanceRunLabel.Text = "Run stopped: scene changed";
            return;
        }

        var snapshot = target.PerformanceSnapshot;
        PerformanceRunLabel.Text = string.Format(
            CultureInfo.InvariantCulture,
            "Run: {0}/{1} turns in {2:F1} s, {3:N0} frames{4}Frame ms: {5:F1} avg, {6:F1} worst",
            completed,
            turns,
            watch.Elapsed.TotalSeconds,
            snapshot.FrameCount,
            Environment.NewLine,
            snapshot.AverageFrameMilliseconds,
            _performance.WorstFrameMilliseconds);
        UpdatePerformanceOverlay();

        bool IsCurrent() => _pageActive && lifecycle == _lifecycleRevision && sceneRevision == _sceneRevision
            && ReferenceEquals(target, ActiveRenderer);
    }

    private bool AtBoundary(PageTurnDirection direction) => SpreadNavigation is { } spread
        ? direction == PageTurnDirection.Forward ? !spread.CanTurnForward : !spread.CanTurnBackward
        : direction == PageTurnDirection.Forward ? !_navigation[_scene].CanTurnForward : !_navigation[_scene].CanTurnBackward;

    // The two-page scenes keep spread navigation; the others one page each.
    private PageSpreadNavigationState? SpreadNavigation => _scene switch
    {
        ShowcaseScene.Spread => _spreadNavigation,
        ShowcaseScene.Magazine => _magazineNavigation,
        ShowcaseScene.Book => _bookNavigation,
        _ => null,
    };

    private PageSpreadView? ActiveSpreadView => _scene switch
    {
        ShowcaseScene.Spread => _spreadView,
        ShowcaseScene.Magazine => _magazineView,
        ShowcaseScene.Book => _bookView,
        _ => null,
    };

    private void OnPageTurnCompleted(object? sender, PageTurnCompletedEventArgs args)
    {
        if (!_pageActive || !IsActiveTurnSender(sender)) return;
        _haptics.OnCompleted(args);
        if (!args.Committed)
        {
            StatusLabel.Text = "Returned";
            UpdateNavigationButtons();
            return;
        }

        var committed = SpreadNavigation is { } spread
            ? spread.TryCommit(args.Direction)
            : _navigation[_scene].TryCommit(args.Direction);
        StatusLabel.Text = committed ? "Turn complete" : "Boundary reached";
        UpdateActiveSceneContent();
    }

    private void OnThresholdCrossed(object? sender, PageChangeThresholdCrossedEventArgs args)
    {
        if (!_pageActive || !IsActiveTurnSender(sender)) return;
        _haptics.OnThreshold(args);
        StatusLabel.Text = args.IsCommitCandidate ? "Release to turn" : "Release to return";
    }

    private bool IsActiveTurnSender(object? sender) => _scene switch
    {
        ShowcaseScene.Single => ReferenceEquals(sender, SinglePageView.Controller) || ReferenceEquals(sender, SinglePageView),
        ShowcaseScene.Spread => _spreadView is not null && ReferenceEquals(sender, _spreadView),
        ShowcaseScene.Content => _contentView is not null && ReferenceEquals(sender, _contentView),
        ShowcaseScene.Benchmark => _benchmarkView is { } performance
            && (ReferenceEquals(sender, performance.Controller) || ReferenceEquals(sender, performance)),
        ShowcaseScene.Peel => _peelView is { } peel
            && (ReferenceEquals(sender, peel.Controller) || ReferenceEquals(sender, peel)),
        ShowcaseScene.Calendar => _calendarView is { } calendar
            && (ReferenceEquals(sender, calendar.Controller) || ReferenceEquals(sender, calendar)),
        ShowcaseScene.Magazine => _magazineView is not null && ReferenceEquals(sender, _magazineView),
        ShowcaseScene.Book => _bookView is not null && ReferenceEquals(sender, _bookView),
        _ => false,
    };

    private void OnAnchorChanged(object? sender, EventArgs e)
    {
        if (AnchorPicker.SelectedIndex < 0)
        {
            return;
        }

        var anchor = AnchorValues[AnchorPicker.SelectedIndex];
        SinglePageView.LockedAnchor = anchor;
        if (_contentView is not null) _contentView.LockedAnchor = anchor;
        if (_benchmarkView is not null) _benchmarkView.LockedAnchor = anchor;
        AnchorHelpLabel.Text = anchor switch
        {
            PageAnchor.Auto => "Auto chooses from the first inward motion.",
            PageAnchor.TopLeft or PageAnchor.TopRight or PageAnchor.BottomLeft or PageAnchor.BottomRight =>
                $"{FormatAnchor(anchor)} is pinned; the page curls around a cone.",
            _ => $"The {FormatAnchor(anchor).ToLowerInvariant()} edge stays fixed.",
        };
    }

    private void OnThresholdChanged(object? sender, ValueChangedEventArgs e)
    {
        var threshold = (float)e.NewValue;
        ThresholdLabel.Text = threshold.ToString("P0", CultureInfo.CurrentCulture);
        SinglePageView.PageChangeThreshold = threshold;
        if (_spreadView is not null) _spreadView.PageChangeThreshold = threshold;
        if (_contentView is not null) _contentView.PageChangeThreshold = threshold;
        if (_benchmarkView is not null) _benchmarkView.PageChangeThreshold = threshold;
        if (_peelView is not null) _peelView.PageChangeThreshold = threshold;
        if (_calendarView is not null) _calendarView.PageChangeThreshold = threshold;
        if (_magazineView is not null) _magazineView.PageChangeThreshold = threshold;
        if (_bookView is not null) _bookView.PageChangeThreshold = threshold;
    }

    private void OnFlickToggled(object? sender, ToggledEventArgs e)
    {
        SinglePageView.FlickEnabled = e.Value;
        if (_spreadView is not null) _spreadView.FlickEnabled = e.Value;
        if (_contentView is not null) _contentView.FlickEnabled = e.Value;
        if (_benchmarkView is not null) _benchmarkView.FlickEnabled = e.Value;
        if (_peelView is not null) _peelView.FlickEnabled = e.Value;
        if (_calendarView is not null) _calendarView.FlickEnabled = e.Value;
        if (_magazineView is not null) _magazineView.FlickEnabled = e.Value;
        if (_bookView is not null) _bookView.FlickEnabled = e.Value;
    }

    private void OnRatioChanged(object? sender, EventArgs e)
    {
        if (RatioPicker.SelectedIndex < 0)
        {
            return;
        }

        var ratio = RatioValues[RatioPicker.SelectedIndex];
        SinglePageView.PageAspectRatio = ratio;
        if (_contentView is not null) _contentView.PageAspectRatio = ratio;
        if (_benchmarkView is not null) _benchmarkView.PageAspectRatio = ratio;
        if (_spreadView is not null) _spreadView.PageAspectRatio = ratio > 0 ? ratio : 0.75f;
    }

    private void OnReduceMotionToggled(object? sender, ToggledEventArgs e)
    {
        SinglePageView.ReduceMotion = e.Value;
        if (_spreadView is not null) _spreadView.ReduceMotion = e.Value;
        if (_contentView is not null) _contentView.ReduceMotion = e.Value;
        if (_benchmarkView is not null) _benchmarkView.ReduceMotion = e.Value;
        if (_peelView is not null) _peelView.ReduceMotion = e.Value;
        if (_calendarView is not null) _calendarView.ReduceMotion = e.Value;
        if (_magazineView is not null) _magazineView.ReduceMotion = e.Value;
        if (_bookView is not null) _bookView.ReduceMotion = e.Value;
    }

    private void OnHapticsToggled(object? sender, ToggledEventArgs e)
    {
        _haptics.Enabled = e.Value;
        _haptics.Reset();
    }

    private void OnContentKindClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string value }
            && Enum.TryParse<ShowcaseContentKind>(value, out var contentKind))
        {
            if (_contentKind != contentKind)
            {
                _sceneRevision++;
                StatusLabel.Text = "Ready";
            }
            _contentKind = contentKind;
            _videoPage?.SetActive(contentKind == ShowcaseContentKind.Video);
            UpdateContentScene();
            UpdateSelectionStyles();
        }
    }

    private void OnBacksideModeClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string value }
            && Enum.TryParse<PageBacksideMode>(value, out var mode))
        {
            _backsideMode = mode;
            if (_pageSet is not null) SetSinglePage();
            UpdateSelectionStyles();
        }
    }

    private async void OnRefreshSnapshotClicked(object? sender, EventArgs e)
    {
        RefreshSnapshotButton.IsEnabled = false;
        StatusLabel.Text = "Capturing";
        try
        {
            await RefreshContentAsync("Snapshot refreshed", reportCancellation: true);
        }
        catch (Exception ex)
        {
            ReportHandlerFailure(ex);
        }
        finally
        {
            RefreshSnapshotButton.IsEnabled = true;
        }
    }

    private async Task RefreshContentAsync(string successStatus, bool reportCancellation = false)
    {
        var revision = _lifecycleRevision;
        var sceneRevision = _sceneRevision;
        if (!CanReportResult() || _contentView is not { } content) return;

        var failed = false;
        void OnCaptureFailed(object? source, PageSnapshotFailedEventArgs args) => failed = true;
        content.SnapshotFailed += OnCaptureFailed;
        try
        {
            await content.RefreshSnapshotAsync();
            if (CanReportResult() && !failed) StatusLabel.Text = successStatus;
        }
        catch (OperationCanceledException)
        {
            if (reportCancellation && CanReportResult()) StatusLabel.Text = "Capture replaced";
        }
        finally
        {
            content.SnapshotFailed -= OnCaptureFailed;
        }

        bool CanReportResult() => _pageActive && revision == _lifecycleRevision
            && sceneRevision == _sceneRevision && _scene == ShowcaseScene.Content;
    }

    private void OnSnapshotFailed(object? sender, PageSnapshotFailedEventArgs e)
    {
        if (!_pageActive || !IsActiveTurnSender(sender)) return;

        StatusLabel.Text = "Using last snapshot";
        DetailLabel.Text = $"Capture unavailable: {e.Exception.Message}";
    }

    private void OnOptionsClicked(object? sender, EventArgs e)
    {
        if (_isCompact)
        {
            SetMobileOptionsOpen(!MobileOptionsOverlay.IsVisible);
        }
    }

    private void SetMobileOptionsOpen(bool open)
    {
        if (open)
        {
            CancelAllInteractions();
        }

        StageHost.InputTransparent = open;
        MobileOptionsOverlay.IsVisible = open;
    }

    private void OnPageSizeChanged(object? sender, EventArgs e) =>
        UpdateResponsiveLayout(Width);

    private void UpdateResponsiveLayout(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var compact = width < CompactBreakpoint;
        if (_isCompact == compact && OptionsScroll.Parent is not null)
        {
            return;
        }

        _isCompact = compact;
        DesktopSceneRail.IsVisible = !compact;
        InspectorPanel.IsVisible = !compact;
        DesktopFooter.IsVisible = !compact;
        MobileFooter.IsVisible = compact;
        CloseOptionsButton.IsVisible = compact;
        AdaptiveBody.ColumnDefinitions[0].Width = compact ? 0 : 154;
        AdaptiveBody.ColumnDefinitions[2].Width = compact ? 0 : 294;
        AdaptiveBody.ColumnSpacing = compact ? 0 : 14;
        RootGrid.Padding = compact ? new Thickness(10, 10, 10, 8) : new Thickness(18, 16);

        if (compact)
        {
            InspectorContent.Children.Remove(OptionsScroll);
            if (!MobileOptionsContent.Children.Contains(OptionsScroll))
            {
                MobileOptionsContent.Children.Add(OptionsScroll);
            }

            RevealSelectedSceneButton();
        }
        else
        {
            SetMobileOptionsOpen(false);
            MobileOptionsContent.Children.Remove(OptionsScroll);
            if (!InspectorContent.Children.Contains(OptionsScroll))
            {
                InspectorContent.Children.Add(OptionsScroll);
            }
        }
    }

    private void EnsureResources()
    {
        if (_pageSet is not null)
        {
            return;
        }

        _pageSet = DemoPageSet.Create();
        _interactivePage = new InteractivePageView();
        _interactivePage.ContentChanged += OnInteractiveContentChanged;
        _videoPage = new VideoPosterPageView();
    }

    private async void OnInteractiveContentChanged(object? sender, EventArgs e)
    {
        var epoch = (_lifecycleRevision, _sceneRevision);
        if (_interactiveRefreshEpoch == epoch) return;
        _interactiveRefreshEpoch = epoch;
        try
        {
            await (_interactiveRefreshTask = RefreshInteractiveContentAsync(epoch));
        }
        catch (Exception ex)
        {
            ReportHandlerFailure(ex);
        }
    }

    private void ReportHandlerFailure(Exception exception)
    {
        if (!_pageActive) return;
        StatusLabel.Text = "Capture failed";
        DetailLabel.Text = $"Capture unavailable: {exception.Message}";
    }

    private async Task RefreshInteractiveContentAsync((int Lifecycle, int Scene) epoch)
    {
        // Several inputs can arrive in one dispatch. Present their live updates
        // before capturing the latest state once, rather than queuing one native
        // rasterization per click. Explicit Refresh keeps its direct path.
        await Task.Delay(16);
        if (_interactiveRefreshEpoch == epoch)
        {
            _interactiveRefreshEpoch = null;
            _interactiveRefreshTask = null;
        }
        if (!_pageActive || epoch != (_lifecycleRevision, _sceneRevision)
            || _scene != ShowcaseScene.Content
            || !ReferenceEquals(_contentView?.FrontContent, _interactivePage)) return;
        await RefreshContentAsync("Live content updated");
    }

    private void UpdateActiveSceneContent()
    {
        if (_pageSet is null)
        {
            return;
        }

        switch (_scene)
        {
            case ShowcaseScene.Single:
                SetSinglePage();
                break;
            case ShowcaseScene.Spread:
                UpdateSpreadScene();
                break;
            case ShowcaseScene.Content:
                UpdateContentScene();
                break;
            case ShowcaseScene.Benchmark:
                SetImagePage(EnsureBenchmarkView(), _navigation[_scene]);
                break;
            case ShowcaseScene.Peel:
                SetPeelPage();
                break;
            case ShowcaseScene.Calendar:
                SetCalendarPage();
                break;
            case ShowcaseScene.Magazine:
                UpdateMagazineScene();
                break;
            case ShowcaseScene.Book:
                UpdateBookScene();
                break;
        }

        UpdateCounter();
        UpdateNavigationButtons();
    }

    // The back image is the front page unless Single shows the next page on
    // the back (Page); Mirror and Color draw the front reversed or a color.
    private void SetSinglePage()
    {
        SinglePageView.BacksideMode = _backsideMode;
        var navigation = _navigation[ShowcaseScene.Single];
        SetImagePage(SinglePageView, navigation, _backsideMode == PageBacksideMode.CustomContent
            ? navigation.GetUnderPageIndex(PageTurnDirection.Forward)
            : navigation.PageIndex);
    }

    private void SetImagePage(PageTurnView view, PageNavigationState navigation) =>
        SetImagePage(view, navigation, navigation.PageIndex);

    private void SetImagePage(PageTurnView view, PageNavigationState navigation, int backPageIndex)
    {
        var pages = _pageSet!.Pages;
        view.FrontImage = pages[navigation.PageIndex];
        view.BackImage = pages[backPageIndex];
        view.UnderPageImage = pages[navigation.GetUnderPageIndex(PageTurnDirection.Forward)];
        view.PreviousPageImage = pages[navigation.GetUnderPageIndex(PageTurnDirection.Backward)];
    }

    private void SetPeelPage()
    {
        var view = EnsurePeelView();
        var images = _peelImages ??= PeelNoteImages.Create();
        var revealed = _navigation[ShowcaseScene.Peel].PageIndex == 1;
        view.FrontImage = revealed ? images.Answer : images.Note;
        view.BackImage = view.FrontImage;
        view.UnderPageImage = images.Answer;
        view.PreviousPageImage = images.Note;
        UpdatePeelDescription();
    }

    // Month pages are drawn when first needed: the current month and its
    // neighbours. The back is a plain color, so BackImage is the front.
    private void SetCalendarPage()
    {
        var view = EnsureCalendarView();
        var images = _calendarImages ??= new CalendarPageImages();
        var navigation = _navigation[ShowcaseScene.Calendar];
        view.FrontImage = images[navigation.PageIndex];
        view.BackImage = view.FrontImage;
        view.UnderPageImage = images[navigation.GetUnderPageIndex(PageTurnDirection.Forward)];
        view.PreviousPageImage = images[navigation.GetUnderPageIndex(PageTurnDirection.Backward)];
        SemanticProperties.SetDescription(view, CalendarCopy.Description(navigation.PageIndex));
    }

    private void UpdateSpreadScene()
    {
        var left = _spreadNavigation.LeftPageIndex;
        if (_spreadContentIndex == left) return;
        _spreadContentIndex = left;
        var right = _spreadNavigation.RightPageIndex;
        var spread = EnsureSpreadView();
        spread.LeftContent = CreatePageView(left);
        spread.RightContent = right.HasValue ? CreatePageView(right.Value) : null;
        spread.PreviousLeftContent = _spreadNavigation.CanTurnBackward
            ? CreatePageView(Math.Max(left - 2, 0))
            : null;
        // The sheet's back faces carry the adjacent pages the turn lands on,
        // so each turn reads like flipping one sheet of a physical book.
        spread.PreviousRightContent = _spreadNavigation.CanTurnBackward
            ? CreatePageView(Math.Max(left - 1, 0))
            : null;
        spread.NextLeftContent = _spreadNavigation.CanTurnForward
            ? CreatePageView(left + 2)
            : null;
        spread.NextRightContent = _spreadNavigation.CanTurnForward
            ? CreatePageViewOrNull(left + 3)
            : null;
    }

    // Page p shows half p % 2 of picture p / 2; the sheet's back faces carry
    // the adjacent pages, as in Spread. Pictures are drawn when first needed.
    private void UpdateMagazineScene()
    {
        var left = _magazineNavigation.LeftPageIndex;
        if (_magazineContentIndex == left) return;
        _magazineContentIndex = left;
        var spread = EnsureMagazineView();
        var images = _magazineImages ??= MagazineSpreadImages.CreateSet();
        View Page(int pageIndex) => new ImageSliceView(images[pageIndex / 2], pageIndex % 2, 2);
        spread.LeftContent = Page(left);
        spread.RightContent = Page(left + 1);
        spread.PreviousLeftContent = _magazineNavigation.CanTurnBackward ? Page(left - 2) : null;
        spread.PreviousRightContent = _magazineNavigation.CanTurnBackward ? Page(left - 1) : null;
        spread.NextLeftContent = _magazineNavigation.CanTurnForward ? Page(left + 2) : null;
        spread.NextRightContent = _magazineNavigation.CanTurnForward ? Page(left + 3) : null;
        SemanticProperties.SetDescription(spread, MagazineCopy.Description(_magazineNavigation.SpreadIndex));
    }

    // The six pages around the open spread. Under an odd final page the
    // sheet turns onto a blank page (BookPageView past the last page).
    private void UpdateBookScene()
    {
        var spread = EnsureBookView();
        var navigation = _bookNavigation!;
        var left = navigation.LeftPageIndex;
        if (_bookContentIndex != left)
        {
            _bookContentIndex = left;
            var style = _bookStyle!;
            View Page(int pageIndex) => new BookPageView(style, pageIndex);
            spread.LeftContent = Page(left);
            spread.RightContent = navigation.RightPageIndex is { } right ? Page(right) : null;
            spread.PreviousLeftContent = navigation.CanTurnBackward ? Page(left - 2) : null;
            spread.PreviousRightContent = navigation.CanTurnBackward ? Page(left - 1) : null;
            spread.NextLeftContent = navigation.CanTurnForward ? Page(left + 2) : null;
            spread.NextRightContent = navigation.CanTurnForward ? Page(left + 3) : null;
        }

        SyncBookScrubber();
    }

    private void UpdateContentScene()
    {
        // Before its first open the scene has no view; opening it applies the kind.
        if (_contentView is not { } content) return;
        var navigation = _navigation[ShowcaseScene.Content];
        content.FrontContent = _contentKind == ShowcaseContentKind.Video ? _videoPage : _interactivePage;
        content.UnderPageImage = _pageSet!.Pages[navigation.GetUnderPageIndex(PageTurnDirection.Forward)];
        content.PreviousPageImage = _pageSet.Pages[navigation.GetUnderPageIndex(PageTurnDirection.Backward)];
    }

    private static DemoPageView CreatePageView(int pageIndex)
    {
        var copy = DemoPageCopy.Pages[pageIndex];
        return new DemoPageView(pageIndex + 1, copy.Eyebrow, copy.Title, copy.Body);
    }

    private static DemoPageView? CreatePageViewOrNull(int pageIndex) =>
        pageIndex < PageCount ? CreatePageView(pageIndex) : null;

    private void UpdateCounter()
    {
        if (SpreadNavigation is { } spread)
        {
            var right = spread.RightPageIndex;
            PageCounterLabel.Text = right.HasValue
                ? $"{spread.LeftPageIndex + 1:00}–{right.Value + 1:00} / {spread.PageCount:00}"
                : $"{spread.LeftPageIndex + 1:00} / {spread.PageCount:00}";
            return;
        }

        var navigation = _navigation[_scene];
        PageCounterLabel.Text = $"{navigation.PageIndex + 1:00} / {navigation.PageCount:00}";
    }

    private void UpdateNavigationButtons()
    {
        var spread = SpreadNavigation;
        var canBack = spread is not null
            ? spread.CanTurnBackward && ActiveSpreadView?.CanTurnBackward == true
            : _navigation[_scene].CanTurnBackward;
        var canForward = spread is not null
            ? spread.CanTurnForward && ActiveSpreadView?.CanTurnForward == true
            : _navigation[_scene].CanTurnForward;
        PreviousButton.IsEnabled = canBack;
        NextButton.IsEnabled = canForward;
        MobilePreviousButton.IsEnabled = canBack;
        MobileNextButton.IsEnabled = canForward;
    }

    private void UpdateSelectionStyles()
    {
        var selectedScene = (Style)Application.Current!.Resources["SceneButtonSelected"];
        var normalScene = (Style)Application.Current.Resources["SceneButton"];
        SetSceneButtonStyle(SingleSceneButton, MobileSingleSceneButton, ShowcaseScene.Single, normalScene, selectedScene);
        SetSceneButtonStyle(SpreadSceneButton, MobileSpreadSceneButton, ShowcaseScene.Spread, normalScene, selectedScene);
        SetSceneButtonStyle(ContentSceneButton, MobileContentSceneButton, ShowcaseScene.Content, normalScene, selectedScene);
        SetSceneButtonStyle(BenchmarkSceneButton, MobileBenchmarkSceneButton, ShowcaseScene.Benchmark, normalScene, selectedScene);
        SetSceneButtonStyle(PeelSceneButton, MobilePeelSceneButton, ShowcaseScene.Peel, normalScene, selectedScene);
        SetSceneButtonStyle(CalendarSceneButton, MobileCalendarSceneButton, ShowcaseScene.Calendar, normalScene, selectedScene);
        SetSceneButtonStyle(MagazineSceneButton, MobileMagazineSceneButton, ShowcaseScene.Magazine, normalScene, selectedScene);
        SetSceneButtonStyle(BookSceneButton, MobileBookSceneButton, ShowcaseScene.Book, normalScene, selectedScene);

        var segment = (Style)Application.Current.Resources["SegmentButton"];
        var selected = (Style)Application.Current.Resources["CobaltButton"];
        InteractiveContentButton.Style = _contentKind == ShowcaseContentKind.Interactive ? selected : segment;
        VideoContentButton.Style = _contentKind == ShowcaseContentKind.Video ? selected : segment;
        MirrorBackButton.Style = _backsideMode == PageBacksideMode.MirroredFront ? selected : segment;
        ColorBackButton.Style = _backsideMode == PageBacksideMode.SolidColor ? selected : segment;
        CustomBackButton.Style = _backsideMode == PageBacksideMode.CustomContent ? selected : segment;
    }

    private void SetSceneButtonStyle(
        Button desktop,
        Button mobile,
        ShowcaseScene scene,
        Style normal,
        Style selected)
    {
        desktop.Style = _scene == scene ? selected : normal;
        mobile.Style = _scene == scene ? selected : normal;
    }

    private void CancelAllInteractions()
    {
        SinglePageView.CancelInteraction();
        _contentView?.CancelInteraction();
        _spreadView?.CancelInteraction();
        _benchmarkView?.CancelInteraction();
        _peelView?.CancelInteraction();
        _calendarView?.CancelInteraction();
        _magazineView?.CancelInteraction();
        _bookView?.CancelInteraction();
    }

    private void ClearAllContent()
    {
        SinglePageView.FrontImage = null;
        SinglePageView.BackImage = null;
        SinglePageView.UnderPageImage = null;
        SinglePageView.PreviousPageImage = null;

        if (_contentView is { } content)
        {
            content.FrontContent = null;
            content.BackContent = null;
            content.UnderPageImage = null;
            content.PreviousPageImage = null;
        }
        if (_benchmarkView is not null)
        {
            _benchmarkView.FrontImage = null;
            _benchmarkView.BackImage = null;
            _benchmarkView.UnderPageImage = null;
            _benchmarkView.PreviousPageImage = null;
        }
        if (_peelView is not null)
        {
            _peelView.FrontImage = null;
            _peelView.BackImage = null;
            _peelView.UnderPageImage = null;
            _peelView.PreviousPageImage = null;
        }
        if (_calendarView is not null)
        {
            _calendarView.FrontImage = null;
            _calendarView.BackImage = null;
            _calendarView.UnderPageImage = null;
            _calendarView.PreviousPageImage = null;
        }
        if (_spreadView is { } spread)
        {
            spread.LeftContent = null;
            spread.RightContent = null;
            spread.PreviousLeftContent = null;
            spread.NextRightContent = null;
            spread.PreviousRightContent = null;
            spread.NextLeftContent = null;
        }
        if (_magazineView is { } magazine)
        {
            magazine.LeftContent = null;
            magazine.RightContent = null;
            magazine.PreviousLeftContent = null;
            magazine.NextRightContent = null;
            magazine.PreviousRightContent = null;
            magazine.NextLeftContent = null;
        }
        if (_bookView is { } book)
        {
            book.LeftContent = null;
            book.RightContent = null;
            book.PreviousLeftContent = null;
            book.NextRightContent = null;
            book.PreviousRightContent = null;
            book.NextLeftContent = null;
        }
    }

    private static string FormatAnchor(PageAnchor anchor) => anchor switch
    {
        PageAnchor.TopLeft => "Top left",
        PageAnchor.TopRight => "Top right",
        PageAnchor.BottomLeft => "Bottom left",
        PageAnchor.BottomRight => "Bottom right",
        _ => anchor.ToString(),
    };
}
