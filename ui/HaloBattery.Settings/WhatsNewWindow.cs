using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.ViewManagement;

namespace HaloBattery.Settings;

/// <summary>One persistent release-notes card on the existing shell compositor surface.</summary>
internal sealed partial class WhatsNewWindow : Window, IDisposable
{
    private readonly WhatsNewPayload payload;
    private readonly UISettings colors = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue uiQueue;
    private readonly TaskCompletionSource retired = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid windowRoot = new();
    private readonly Grid root = new() { Padding = new(WhatsNewLayout.Padding - 1) };
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel sections = new() { Spacing = 16 };
    private readonly ScrollViewer scroll = new();
    private readonly Button gotIt = new(), closeButton = new();
    private readonly HyperlinkButton fullNotes = new();
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly QuickSettingsBackdrop backing;
    private ShellAnimatedSurface? surface;
    private readonly nint hwnd;
    private Action? onClosed;
    private bool closed, closeRequested, visualsReleased, handlersReleased, nativeCloseAllowed;
    private bool shown, showPending, showRunning, positioning;
    private bool alignmentQueued, aligningCurrent;
    private bool enterPressPending, hiddenBeforeRetirement;
    private long cardSizeRevision, alignmentPasses;
    private readonly Queue<JsonObject> alignmentTrace = new();
    private bool? diagnosticTheme;
    private double scale = 1;
    private WhatsNewScreenRect screenBounds, workBounds;
    private WhatsNewPlacement? placement;
    internal bool IsClosed => closed || closeRequested;
    internal WhatsNewPayload Payload => payload;
    internal Task Retirement => retired.Task;
    internal nint WindowHandle => closed ? 0 : hwnd;

    internal sealed record WidgetOffer(string Title, string Hint, string SaveError,
        string OneLabel, string AllLabel, string OneHint, string AllHint,
        bool Enabled, bool All, WidgetPreviewStyle Style, Func<string, string, Task> Save);
    private readonly WidgetOffer? widgetOffer;
    private ToggleSwitch? widgetToggle;
    private bool syncingWidget, confirmedWidget, confirmedAll, widgetPending;
    private long widgetRevision;
    private Task widgetWrite = Task.CompletedTask;
    internal bool HasWidgetOffer => widgetOffer is not null;

    internal WhatsNewWindow(WhatsNewPayload payload, Action? onClosed = null, WidgetOffer? widgetOffer = null)
    {
        ArgumentNullException.ThrowIfNull(payload);
        uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        this.payload = payload; this.onClosed = onClosed; this.widgetOffer = widgetOffer;
        Title = payload.Title;
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        }
        CustomMenuNative.Configure(hwnd, 0);
        backing = new(hwnd, IsLightTheme()) { VisibleBoundsForInput = VisiblePanelBounds };
        SystemBackdrop = backing;
        BuildLayout(); card.Child = root;
        surface = new(card, IsLightTheme()) { FadeOnly = true };
        windowRoot.Children.Add(surface.Root); Content = windowRoot;
        InstallDragging();
        root.KeyDown += OnKeyDown; root.Loaded += OnLoaded;
        card.SizeChanged += OnCardSizeChanged;
        gotIt.Click += GotIt; closeButton.Click += GotIt; fullNotes.Click += OpenNotes;
        AppWindow.Closing += OnNativeClosing; Closed += OnClosed;
        colors.ColorValuesChanged += OnColorsChanged;
        ApplyTheme();
    }

    internal void Present()
    {
        if (IsClosed) return;
        if (!shown)
        {
            SelectDisplay(); Position();
            surface!.PrepareShow(); showPending = true; shown = true;
        }
        if (FeatureVerificationGuard.Allowed) FeatureVerificationGuard.ShowBackground(this);
        else AppWindow.Show(false);
        // A no-activate QA show still executes the same compositor animation.
        if (root.IsLoaded) _ = ShowSurfaceAsync();
    }
    private void OnLoaded(object sender, RoutedEventArgs args) => _ = ShowSurfaceAsync();
    private async Task ShowSurfaceAsync()
    {
        if (IsClosed || !shown || showRunning) return;
        if (!showPending)
        {
            if (!FeatureVerificationGuard.Allowed) { Activate(); gotIt.Focus(FocusState.Programmatic); }
            return;
        }
        showRunning = true; showPending = false;
        try
        {
            Position(); root.UpdateLayout(); backing.Reveal();
            if (!FeatureVerificationGuard.Allowed) { Activate(); gotIt.Focus(FocusState.Programmatic); }
            if (surface is not null) await surface.AnimateAsync(true, AnimationsEnabled());
            AlignCurrentSurface("open-animation-completed");
        }
        catch (Exception exception) { UiEventLog.Write("What's New presentation failed", exception); CloseWindow(); }
        finally { showRunning = false; }
    }
    internal void CloseWindow()
    {
        if (closed) { ReleaseVisuals(); return; }
        if (closeRequested) return;
        closeRequested = true; _ = CloseAnimatedAsync();
    }
    public void Dispose() => CloseWindow();
    private async Task CloseAnimatedAsync()
    {
        try
        {
            if (shown && root.IsLoaded && surface is not null)
                await surface.AnimateAsync(false, AnimationsEnabled());
        }
        catch (Exception exception) { UiEventLog.Write("What's New close animation failed", exception); }
        finally
        {
            // Retire composition before Close; detach focused XAML only after
            // WinUI prepares its ContentRoot and Close returns.
            try
            {
                // Removing a live external backdrop can expose an opaque frame
                // even after its compositor opacity reached zero. Hide this
                // HWND first, on the same UI turn, then retire its resources.
                try { if (!closed) { AppWindow.Hide(); hiddenBeforeRetirement = true; } }
                finally { ReleaseHandlersAndSurface(); }
            }
            catch (Exception exception) { UiEventLog.Write("What's New surface retirement failed", exception); }
            finally
            {
                nativeCloseAllowed = true;
                if (!closed) Close();
                if (closed) ReleaseVisuals();
            }
        }
    }
    private void OnNativeClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (nativeCloseAllowed) return;
        args.Cancel = true; CloseWindow();
    }
    private void GotIt(object sender, RoutedEventArgs args) => CloseWindow();
    internal void SyncWidgetMode(bool enabled, bool all, WidgetPreviewStyle style)
    {
        // Keep the latest acknowledged mode for rollback. An earlier command's
        // reply must not briefly undo a second toggle while it is being saved.
        confirmedWidget = enabled;
        confirmedAll = all;
        if (previewStyle != style)
        {
            previewStyle = style;
            if (previewDpi != 0 && !IsClosed && allTile is not null)
            {
                DrawPreview(allTile);
                RenderOneRing();
            }
        }
        if (IsClosed || widgetPending || widgetToggle is null || oneTile is null || allTile is null) return;
        var target = all ? allTile : oneTile;
        if (widgetToggle.IsOn == enabled && target.Choice.IsChecked == true) return;
        syncingWidget = true;
        try
        {
            widgetToggle.IsOn = enabled;
            target.Choice.IsChecked = true;
            PaintModes();
        }
        finally { syncingWidget = false; }
    }

    private void WidgetToggled(object sender, RoutedEventArgs args)
    {
        if (syncingWidget || IsClosed || widgetToggle is null || widgetOffer is null) return;
        SaveWidgetChoice("display_mode", widgetToggle.IsOn ? "widget" : "tray");
    }

    private void SaveWidgetChoice(string key, string value)
    {
        if (widgetOffer is null || IsClosed) return;
        PaintModes();
        widgetPending = true;
        widgetWrite = SaveWidgetModeAsync(widgetOffer, key, value, ++widgetRevision);
    }

    private async Task SaveWidgetModeAsync(WidgetOffer offer, string key, string value, long revision)
    {
        bool failed = false;
        try { await offer.Save(key, value); }
        catch (Exception exception)
        {
            failed = true;
            UiEventLog.Write("What's New widget setting failed", exception);
        }
        if (IsClosed || revision != widgetRevision) return;
        widgetPending = false;
        SyncWidgetMode(confirmedWidget, confirmedAll, previewStyle);
        if (failed || error.Text == offer.SaveError)
        {
            error.Text = failed ? offer.SaveError : "";
            error.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            Position();
        }
    }

    private async void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Escape or VirtualKey.Enter)) return;
        if (args.Key == VirtualKey.Enter && fullNotes.XamlRoot is { } xamlRoot &&
            FocusManager.GetFocusedElement(xamlRoot) is HyperlinkButton or ToggleSwitch or RadioButton) return;
        args.Handled = true;
        if (args.Key == VirtualKey.Escape) { CloseWindow(); return; }
        if (enterPressPending || IsClosed) return;
        enterPressPending = true;
        // Python _press_key shows the pressed face for90ms before closing.
        gotItChrome?.SetDiagnosticState("pressed");
        await Task.Delay(90);
        if (!IsClosed) CloseWindow();
    }
    private async void OpenNotes(object sender, RoutedEventArgs args)
    {
        if (IsClosed) return;
        try
        {
            bool opened = await Launcher.LaunchUriAsync(payload.NotesUri);
            if (!opened && !IsClosed) ShowLinkError();
        }
        catch (Exception exception)
        {
            UiEventLog.Write("What's New release link failed", exception);
            if (!IsClosed) ShowLinkError();
        }
    }
    private void ShowLinkError()
    {
        error.Text = payload.Language == "ru" ? "Не удалось открыть список изменений." : "Could not open the full release notes.";
        error.Visibility = Visibility.Visible; Position();
    }
    private bool AnimationsEnabled()
    {
        try { return colors.AnimationsEnabled; }
        catch (COMException) { return false; }
    }
    private void OnColorsChanged(UISettings sender, object args) => uiQueue.TryEnqueue(() =>
    {
        if (IsClosed) return;
        ApplyTheme(); Position();
    });
    private void ReleaseHandlersAndSurface()
    {
        if (handlersReleased) return;
        handlersReleased = true;
        colors.ColorValuesChanged -= OnColorsChanged;
        root.KeyDown -= OnKeyDown; root.Loaded -= OnLoaded;
        card.SizeChanged -= OnCardSizeChanged;
        RemoveDragging();
        gotItChrome?.Dispose(); closeChrome?.Dispose(); linkChrome?.Dispose();
        gotIt.Click -= GotIt; closeButton.Click -= GotIt; fullNotes.Click -= OpenNotes;
        if (widgetToggle is not null) widgetToggle.Toggled -= WidgetToggled;
        ReleaseModePicker();
        AppWindow.Closing -= OnNativeClosing;
        backing.VisibleBoundsForInput = null;
        surface?.RetireOwnedBackdropBeforeWindowClose();
    }
    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (closed) return;
        closed = true; closeRequested = true; Closed -= OnClosed;
        if (!uiQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ReleaseVisuals)) NotifyClosed();
    }
    private void ReleaseVisuals()
    {
        if (visualsReleased || !closed) return;
        visualsReleased = true;
        // Never access Window.Content/AppWindow after Window.Close.
        logo.Source = null; brand.Inlines.Clear(); sections.Children.Clear();
        scroll.Content = null; root.Children.Clear(); card.Child = null; windowRoot.Children.Clear(); surface = null;
        NotifyClosed();
    }
    private void NotifyClosed()
    {
        retired.TrySetResult();
        var callback = onClosed; onClosed = null;
        try { callback?.Invoke(); }
        catch (Exception exception) { UiEventLog.Write("What's New close callback failed", exception); }
    }

    private void SelectDisplay()
    {
        PointInt32 point = new();
        if (CustomMenuNative.GetCursorPos(out var cursor)) point = new(cursor.X, cursor.Y);
        var display = DisplayArea.GetFromPoint(point, DisplayAreaFallback.Primary);
        var screen = display.OuterBounds; var work = display.WorkArea;
        screenBounds = new(screen.X, screen.Y, screen.Width, screen.Height);
        workBounds = new(work.X, work.Y, work.Width, work.Height);
        AppWindow.Move(new(screen.X + screen.Width / 2, screen.Y + screen.Height / 2));
    }
    private void Position()
    {
        if (closed || handlersReleased || positioning || nativeDragging || surface is null) return;
        positioning = true;
        try
        {
            if (workBounds.Width <= 0) SelectDisplay();
            for (int pass = 0; pass < 2; pass++)
            {
                uint dpi = GetDpiForWindow(hwnd);
                scale = dpi > 0 ? dpi / 96d : root.XamlRoot?.RasterizationScale ?? 1;
                surface.SetScale(scale);
                RefreshPreviews();
                gotItChrome?.Paint(); closeChrome?.Paint(); linkChrome?.Paint();
                card.Width = Math.Min(WhatsNewLayout.Width, workBounds.Width / scale);
                LayoutHeader(); scroll.MaxHeight = WhatsNewLayout.BodyMaximumHeight;
                card.Measure(new(card.Width, double.PositiveInfinity));
                double extra = card.DesiredSize.Height - workBounds.Height / scale;
                if (extra > 0)
                {
                    scroll.MaxHeight = Math.Max(1, scroll.DesiredSize.Height - scroll.Margin.Top - extra);
                    card.Measure(new(card.Width, double.PositiveInfinity));
                }
                placement = WhatsNewLayout.Place(screenBounds, workBounds, card.Width, card.DesiredSize.Height, scale, surface.Padding.Left);
                var window = placement.Window;
                if (userPositioned)
                {
                    var current = CustomMenuNative.Bounds(hwnd);
                    window = window with { X = current.X, Y = current.Y };
                }
                AppWindow.ResizeClient(new(window.Width, window.Height));
                AppWindow.Move(new(window.X, window.Y));
                surface.SetWorkAreaClip(CustomMenuNative.Bounds(hwnd), new(workBounds.X, workBounds.Y, workBounds.Width, workBounds.Height), scale, hwnd);
                if (Math.Abs(GetDpiForWindow(hwnd) / 96d - scale) < .001) break;
            }
            // Measure is only a viewport estimate. Center the real arranged
            // card while retaining every pixel of the current window/footer.
            if (root.IsLoaded)
            {
                root.UpdateLayout();
                AlignCurrentSurface("position-arranged");
                UpdateDragRegion();
            }
        }
        finally { positioning = false; }
    }
    private RectInt32 VisiblePanelBounds()
    {
        if (closed) return default;
        return VisiblePanelBounds(CustomMenuNative.Bounds(hwnd));
    }
    private RectInt32 VisiblePanelBounds(RectInt32 window)
    {
        if (!closed && card.XamlRoot is not null && card.ActualWidth > 0 && card.ActualHeight > 0)
        {
            var origin = card.TransformToVisual(windowRoot).TransformPoint(new(0, 0));
            double actual = card.XamlRoot.RasterizationScale;
            return new(window.X + (int)Math.Round(origin.X * actual), window.Y + (int)Math.Round(origin.Y * actual),
                (int)Math.Round(card.ActualWidth * actual), (int)Math.Round(card.ActualHeight * actual));
        }
        var panel = placement?.Panel ?? default;
        return new(panel.X, panel.Y, panel.Width, panel.Height);
    }

    private void OnCardSizeChanged(object sender, SizeChangedEventArgs args)
    {
        cardSizeRevision++;
        if (IsClosed || handlersReleased || alignmentQueued) return;
        alignmentQueued = true;
        if (!uiQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            alignmentQueued = false;
            if (IsClosed || handlersReleased) return;
            try { AlignCurrentSurface("size-changed"); }
            catch (Exception exception) { UiEventLog.Write("What's New arranged alignment failed", exception); }
        })) alignmentQueued = false;
    }
    private void AlignCurrentSurface(string reason)
    {
        if (IsClosed || handlersReleased || aligningCurrent || !shown || !root.IsLoaded || surface is null ||
            card.XamlRoot is null || card.ActualWidth <= 0 || card.ActualHeight <= 0) return;
        UpdateDragRegion();
        if (userPositioned || nativeDragging)
        {
            surface.SetWorkAreaClip(CustomMenuNative.Bounds(hwnd), new(workBounds.X, workBounds.Y, workBounds.Width, workBounds.Height), scale, hwnd);
            return;
        }
        aligningCurrent = true;
        try
        {
            // Read the native origin ONCE and derive the panel from that same
            // sample. SizeChanged never calls Position, Measure or Resize.
            var window = CustomMenuNative.Bounds(hwnd);
            var panel = VisiblePanelBounds(window);
            placement = WhatsNewLayout.AlignArranged(screenBounds, workBounds,
                new(panel.X, panel.Y, panel.Width, panel.Height), new(window.X, window.Y, window.Width, window.Height));
            bool moved = placement.Window.X != window.X || placement.Window.Y != window.Y;
            if (moved) AppWindow.Move(new(placement.Window.X, placement.Window.Y));
            var after = moved ? CustomMenuNative.Bounds(hwnd) : window;
            surface.SetWorkAreaClip(after, new(workBounds.X, workBounds.Y, workBounds.Width, workBounds.Height), scale, hwnd);
            alignmentPasses++;
            if (FeatureVerificationGuard.Allowed)
            {
                while (alignmentTrace.Count >= 16) alignmentTrace.Dequeue();
                static JsonObject Rect(int x, int y, int width, int height) => new()
                    { ["X"] = x, ["Y"] = y, ["Width"] = width, ["Height"] = height };
                alignmentTrace.Enqueue(new JsonObject
                {
                    ["Reason"] = reason, ["AtUtc"] = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    ["Pass"] = alignmentPasses, ["SizeRevision"] = cardSizeRevision, ["Moved"] = moved,
                    ["ActualWidthDip"] = card.ActualWidth, ["ActualHeightDip"] = card.ActualHeight,
                    ["DesiredHeightDip"] = card.DesiredSize.Height, ["Scale"] = card.XamlRoot.RasterizationScale,
                    ["BeforePanel"] = Rect(panel.X, panel.Y, panel.Width, panel.Height),
                    ["BeforeWindow"] = Rect(window.X, window.Y, window.Width, window.Height),
                    ["TargetPanel"] = Rect(placement.Panel.X, placement.Panel.Y, placement.Panel.Width, placement.Panel.Height),
                    ["RequestedWindow"] = Rect(placement.Window.X, placement.Window.Y, placement.Window.Width, placement.Window.Height),
                    ["AfterWindow"] = Rect(after.X, after.Y, after.Width, after.Height)
                });
            }
        }
        finally { aligningCurrent = false; }
    }

    private static void RequireFeatureDiagnostics()
    {
        if (!FeatureVerificationGuard.Allowed)
            throw new InvalidOperationException("Feature diagnostics require the opt-in demo host.");
    }
    internal void SetDiagnosticTheme(bool? light)
    {
        RequireFeatureDiagnostics();
        if (IsClosed) throw new InvalidOperationException("What's New is closed.");
        diagnosticTheme = light; ApplyTheme(); Position(); root.UpdateLayout();
    }
    internal Task SetDiagnosticWidgetAsync(bool value)
    {
        RequireFeatureDiagnostics();
        if (IsClosed || widgetToggle is null) throw new InvalidOperationException("Widget switch unavailable.");
        if (widgetToggle.IsOn != value)
        {
            var toggle = new ToggleSwitchAutomationPeer(widgetToggle).GetPattern(PatternInterface.Toggle) as IToggleProvider
                ?? throw new InvalidOperationException("Widget switch has no native Toggle pattern.");
            toggle.Toggle();
        }
        return widgetWrite;
    }
    internal void InvokeDiagnosticGotIt() { RequireFeatureDiagnostics(); InvokeButton(gotIt); }
    internal void InvokeDiagnosticClose() { RequireFeatureDiagnostics(); InvokeButton(closeButton); }
    internal bool FocusDiagnosticLink()
    {
        RequireFeatureDiagnostics();
        if (IsClosed) throw new InvalidOperationException("What's New is closed.");
        return fullNotes.Focus(FocusState.Keyboard);
    }
    private void InvokeButton(Button button)
    {
        if (IsClosed) return;
        var invoke = new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) as IInvokeProvider
            ?? throw new InvalidOperationException("What's New button has no native Invoke pattern.");
        invoke.Invoke();
    }
    internal JsonObject DiagnosticSnapshot()
    {
        RequireFeatureDiagnostics();
        var content = new JsonArray();
        foreach (var section in payload.Sections)
        {
            var items = new JsonArray(); foreach (string item in section.Items) items.Add((JsonNode?)JsonValue.Create(item));
            content.Add((JsonNode)new JsonObject { ["Heading"] = section.Heading, ["Items"] = items });
        }
        static JsonObject Rect(WhatsNewScreenRect r) => new() { ["X"] = r.X, ["Y"] = r.Y, ["Width"] = r.Width, ["Height"] = r.Height };
        var window = IsClosed ? default : CustomMenuNative.Bounds(hwnd);
        var panel = IsClosed ? default : VisiblePanelBounds(window);
        var trace = new JsonArray(); foreach (var sample in alignmentTrace) trace.Add((JsonNode)sample.DeepClone());
        var captionRegistration = new JsonArray();
        foreach (var region in captionRegions) captionRegistration.Add((JsonNode)Rect(new(region.X, region.Y, region.Width, region.Height)));
        bool centered = !IsClosed && Math.Abs(2L * panel.X + panel.Width - (2L * screenBounds.X + screenBounds.Width)) <= 1 &&
            Math.Abs(2L * panel.Y + panel.Height - (2L * screenBounds.Y + screenBounds.Height)) <= 1;
        var result = new JsonObject
        {
            ["Version"] = payload.Version, ["Language"] = payload.Language, ["Title"] = payload.Title,
            ["Heading"] = eyebrow.Text, ["Subtitle"] = payload.Subtitle, ["Theme"] = root.RequestedTheme.ToString(),
            ["DiagnosticTheme"] = diagnosticTheme, ["IsClosed"] = IsClosed, ["Retired"] = retired.Task.IsCompleted,
            ["FullNotesUrl"] = payload.NotesUri.AbsoluteUri, ["GotItLabel"] = payload.GotItLabel, ["Sections"] = content,
            ["Hwnd"] = IsClosed ? 0 : hwnd.ToInt64(), ["Scale"] = scale, ["SystemCaption"] = false,
            ["PanelRect"] = Rect(new(panel.X, panel.Y, panel.Width, panel.Height)),
            ["WindowRect"] = Rect(new(window.X, window.Y, window.Width, window.Height)), ["ScreenRect"] = Rect(screenBounds), ["WorkAreaRect"] = Rect(workBounds),
            ["CenteredOnScreen"] = centered, ["ClampedToWorkArea"] = placement?.ClampedToWorkArea,
            ["WidgetOfferVisible"] = !IsClosed && widgetToggle is { Visibility: Visibility.Visible },
            ["WidgetEnabled"] = widgetToggle?.IsOn, ["WidgetPending"] = widgetPending,
            ["WidgetDisplay"] = allTile?.Choice.IsChecked == true ? "all" : "one_ring",
            ["WidgetModeEnabled"] = oneTile?.Choice.IsEnabled,
            ["WidgetPreviewDpi"] = previewDpi,
            ["WidgetTitle"] = widgetOffer?.Title, ["WidgetHint"] = widgetOffer?.Hint,
            ["WidgetError"] = widgetOffer is not null && error.Text == widgetOffer.SaveError,
            ["BulletCount"] = bulletCount, ["BodyMaximumHeight"] = scroll.MaxHeight,
            ["BodyViewportHeight"] = scroll.ActualHeight, ["BodyContentHeight"] = sections.ActualHeight,
            ["CloseLabel"] = payload.CloseLabel, ["CloseButtonWidth"] = closeButton.ActualWidth,
            ["AlignmentPasses"] = alignmentPasses, ["CardSizeRevision"] = cardSizeRevision,
            ["AlignmentQueued"] = alignmentQueued, ["AlignmentTrace"] = trace,
            ["BrandFont"] = brand.FontFamily.Source, ["BrandSize"] = brand.FontSize,
            ["VersionFontSize"] = version.FontSize, ["VersionMetricsFamily"] = versionMetricsFamily, ["VersionMetricsError"] = versionMetricsError,
            ["VersionXamlFamily"] = version.FontFamily.Source, ["VersionWeight"] = version.FontWeight.Weight,
            ["BrandBaselineDip"] = Canvas.GetTop(brand) + brand.BaselineOffset,
            ["VersionBaselineDip"] = Canvas.GetTop(version) + version.BaselineOffset,
            ["LinkKeyboardFocus"] = fullNotes.FocusState == FocusState.Keyboard,
            ["BrandLowercaseInkHeight"] = brandLowercaseInkHeight, ["VersionInkHeight"] = versionInkHeight,
            ["VersionBaselineCorrection"] = versionBaselineCorrection,
            ["UserPositioned"] = userPositioned, ["NativeDragging"] = nativeDragging, ["HiddenBeforeRetirement"] = hiddenBeforeRetirement,
            ["CaptionRect"] = Rect(new(captionRect.X, captionRect.Y, captionRect.Width, captionRect.Height)),
            ["CaptionCloseRect"] = Rect(new(captionCloseRect.X, captionCloseRect.Y, captionCloseRect.Width, captionCloseRect.Height)),
            ["CaptionRegionApplied"] = captionRegionApplied, ["CaptionRegionError"] = captionRegionError,
            ["CaptionRegions"] = captionRegistration,
            ["GotItState"] = gotItChrome?.State, ["CloseState"] = closeChrome?.State, ["LinkState"] = linkChrome?.State,
            ["ButtonDepthDurationMs"] = ChromeButton.DepthDurationMs,
            ["GotItDepthTransitions"] = gotItChrome?.DepthTransitions, ["GotItLastDepthTransitionUtc"] = gotItChrome?.LastDepthTransitionUtc,
            ["CloseDepthTransitions"] = closeChrome?.DepthTransitions, ["CloseLastDepthTransitionUtc"] = closeChrome?.LastDepthTransitionUtc,
            ["LinkDepthTransitions"] = linkChrome?.DepthTransitions, ["LinkLastDepthTransitionUtc"] = linkChrome?.LastDepthTransitionUtc,
            ["LogoUri"] = (logo.Source as Microsoft.UI.Xaml.Media.Imaging.SvgImageSource)?.UriSource?.AbsoluteUri,
            ["HasFocus"] = !IsClosed && CustomMenuNative.GetForegroundWindow() == hwnd
        };
        if (!handlersReleased && surface is { } current)
        {
            var frame = ClientElementBounds(current.Panel); var border = ClientElementBounds(card);
            result["SurfacePanelClientRect"] = Rect(new(frame.X, frame.Y, frame.Width, frame.Height));
            result["CardClientRect"] = Rect(new(border.X, border.Y, border.Width, border.Height));
            result["FrameMatchesCard"] = frame.Equals(border);
            if (widgetToggle is not null)
            {
                var toggle = ClientElementBounds(widgetToggle);
                result["WidgetToggleClientRect"] = Rect(new(toggle.X, toggle.Y, toggle.Width, toggle.Height));
            }
            var gotItRect = ClientElementBounds(gotIt); var linkRect = ClientElementBounds(fullNotes);
            result["GotItClientRect"] = Rect(new(gotItRect.X, gotItRect.Y, gotItRect.Width, gotItRect.Height));
            result["LinkClientRect"] = Rect(new(linkRect.X, linkRect.Y, linkRect.Width, linkRect.Height));
            if (linkChrome is { } chrome)
            {
                var labelRect = ClientElementBounds(chrome.LabelElement);
                result["LinkLabelClientRect"] = Rect(new(labelRect.X, labelRect.Y, labelRect.Width, labelRect.Height));
            }
            var material = current.MaterialDiagnostics; var grain = current.GrainDiagnostics; var animation = current.Diagnostics;
            result["Surface"] = new JsonObject
            {
                ["CornerRadius"] = card.CornerRadius.TopLeft, ["BorderThickness"] = current.BorderThickness,
                ["FadeOnly"] = current.FadeOnly, ["AcrylicActive"] = material.AcrylicActive,
                ["TintOpacity"] = material.TintOpacity, ["LuminosityOpacity"] = material.LuminosityOpacity,
                ["MaterialConnections"] = material.Connections, ["GrainActive"] = grain.Active,
                ["GrainOpacity"] = grain.Opacity, ["GrainColorMode"] = grain.AdvancedColorMode,
                ["Playing"] = animation.Playing, ["OpenCompleted"] = animation.Completed,
                ["CloseCompleted"] = animation.CloseCompleted, ["Opacity"] = animation.CurrentOpacity,
                ["OpenDurationMs"] = animation.DurationMs, ["CloseDurationMs"] = animation.CloseDurationMs
            };
        }
        return result;
    }
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
}
