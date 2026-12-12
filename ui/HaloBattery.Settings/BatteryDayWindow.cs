using System.Runtime.InteropServices;
using HaloBattery.Core.Presentation;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.System;

namespace HaloBattery.Settings;

// This visual tree exists only while the card is open. No settings MainWindow,
// rendering loop, device polling, global resource overrides or hidden warm window.
public sealed partial class BatteryDayWindow : Window
{
    public event EventHandler? RefreshRequested;
    public Func<Task>? BeforeCloseAsync { get; set; }
    public Func<Task>? BeforeDismissAsync { get; set; }
    public event EventHandler? Dismissed;
    public bool IsDismissed { get; private set; }
    private bool destroying;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue uiQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    private Task? retirement;
    private readonly TrayDayDismissal dismissal = new();
    internal bool CanReuse => !closed && !destroying && retirement is null;
    internal bool NextShowIsNonActivatingProbe { get; set; }
    private bool nonActivatingProbe;
    internal Task<bool> WaitForDismissalAsync() => !CanReuse ? Task.FromResult(false)
        : IsDismissed ? Task.FromResult(true) : dismissal.Pending;
    private ShellInputSwitchRetirement? inputSwitchRetirement;
    private bool inputSwitchDeferralCancelled;
    private bool visualsReleased, visualHandlersReleased;
    private readonly QuickSettingsBackdrop nativeWindowBacking;
    private const double CardWidth = 360, PlotWidth = 294, PlotHeight = 75, PlotTop = 9, PlotBottom = PlotTop + PlotHeight;
    private const double AxisFontSize = 10;
    private readonly UISettings colors = new();
    private readonly Grid windowBackground = new();
    private ShellAnimatedSurface? animatedSurface;
    private bool pendingShowAnimation;
    private bool activating;
    private readonly Border surface = new() { CornerRadius = new(8) };
    private readonly StackPanel layout = new() { Margin = new(19, 17, 19, 11) };
    private readonly Grid cardLayers = new();
    private readonly Grid header = new() { Height = 22 };
    private readonly Grid summary = new() { Height = 33, ColumnSpacing = 14, Margin = new(0, 11, 38, 11) };
    private readonly Grid heading = new() { Height = 18, Margin = new(0, 0, 0, 5) };
    private readonly Canvas plot = new() { Width = 320, Height = PlotBottom + 18 };
    private readonly StackPanel legend = new() { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new(0, 6, 0, 0) };
    private readonly TextBlock name = new(), remaining = new(), status = new(), number = new(), percent = new(), today = new();
    private readonly ContentControl deviceIcon = new() { Width = 18, Height = 18, IsTabStop = false, VerticalAlignment = VerticalAlignment.Center };
    private string? displayedDeviceGlyph;
    private Color displayedDeviceInk;
    private readonly Button infoButton = new() { Width = 28, Height = 28, MinWidth = 0, MinHeight = 0, Padding = new(4), Margin = new(-5), BorderThickness = new(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ContentControl infoIcon = new()
    {
        Width = 20, Height = 20, IsTabStop = false,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
    };
    // Unlike a monitor-constrained ToolTip popup, this hover surface remains
    // inside the card and cannot cover the pointer's information-icon target.
    private readonly Border info = (Border)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
        <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            Background="{ThemeResource ToolTipBackgroundBrush}"
            BackgroundSizing="InnerBorderEdge"
            BorderBrush="{ThemeResource ToolTipBorderBrush}"
            BorderThickness="{ThemeResource ToolTipBorderThemeThickness}"
            CornerRadius="{ThemeResource ControlCornerRadius}"
            Padding="9,6,9,8" Width="248"
            HorizontalAlignment="Right" VerticalAlignment="Top"
            IsHitTestVisible="False" Visibility="Collapsed" />
        """);
    private readonly TextBlock infoTitle = new(), infoBody = new();
    private const int InfoHoverDelayMs = 150;
    private const int InfoFadeInMs = 250, InfoFadeOutMs = 200;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer infoDelay;
    private bool infoPointerInside;
    private Visual? infoVisual;
    private CompositionScopedBatch? infoFadeBatch;
    private ScalarKeyFrameAnimation? infoFadeAnimation;
    private bool infoFadeShowing;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer minute;
    private readonly nint hwnd;
    private FontFamily regular = new("ms-appx:///Assets/DayFonts/GoogleSans-400.ttf#Google Sans, Segoe UI");
    private FontFamily medium = new("ms-appx:///Assets/DayFonts/GoogleSans-500.ttf#Google Sans Medium, Segoe UI");
    private string selectedFont = "Google Sans";
    private BatteryDayModel model;
    private SolidColorBrush foreground = new(), secondary = new(), grid = new(), battery = new(), charging = new();
    private bool closed, shown, closePending, nativeCloseAllowed;
    private bool paletteInitialized, paletteLight;
    private Color paletteAccent;
    public bool IsClosing => closePending || closed;
    private RectInt32 anchor, work;
    private double scale = 1;
    private bool positioning;
    private XamlRoot? layoutRoot;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? deactivationGrace;
    private bool windowActive;
    private bool deactivationReleaseObserved;

    // The optional legacy delegate remains an in-process host compatibility argument.
    // The reference card draws its own Lucide vector; it never uses a tray PNG.
    public BatteryDayWindow(BatteryDayModel initial, Func<int, bool, byte[]>? iconRenderer = null)
    {
        model = initial;
        foreach (var text in new[] { name, remaining, status, number, percent, today, infoTitle, infoBody })
            Typography.SetStandardLigatures(text, false);
        Title = initial.Name;
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }
        // Native APIs here configure the window shell only; all rendering is XAML.
        var style = GetWindowLongPtr(hwnd, -20).ToInt64();
        SetWindowLongPtr(hwnd, -20, (nint)((style | 0x80) & ~0x40100)); // tool window, no classic window edge
        var windowStyle = GetWindowLongPtr(hwnd, -16).ToInt64();
        SetWindowLongPtr(hwnd, -16, (nint)((windowStyle & ~0x00CC0000) | 0x80000000L)); // popup, no caption/dialog/resize frame
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x0037); // apply frame change without moving or activating
        // The same native acrylic, contour and border as the existing menu.
        var nativeBackdrop = new QuickSettingsBackdrop(hwnd, initial.Light) { VisibleBoundsForInput = VisiblePanelBounds };
        nativeWindowBacking = nativeBackdrop;
        nativeBackdrop.NativeActivationChanged += OnNativeActivationChanged;
        SystemBackdrop = nativeBackdrop;
        header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = new(18) });
        var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        identity.Children.Add(deviceIcon);
        name.FontSize = 13; name.FontFamily = medium; name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        identity.Children.Add(name); header.Children.Add(identity);
        // A constrained grid keeps long real device names inside the header.
        identity.SizeChanged += OnIdentitySizeChanged;
        Grid.SetColumn(infoButton, 1); header.Children.Add(infoButton);
        infoButton.Content = infoIcon;
        infoButton.PointerEntered += OnInfoPointerEntered;
        infoButton.PointerExited += OnInfoPointerExited;
        infoButton.PointerCanceled += OnInfoPointerExited;
        var explanation = new StackPanel { Spacing = 4 };
        infoTitle.FontSize = 12; infoTitle.FontFamily = medium;
        infoBody.FontSize = 11.5; infoBody.FontFamily = regular;
        infoTitle.TextWrapping = infoBody.TextWrapping = TextWrapping.Wrap;
        explanation.Children.Add(infoTitle); explanation.Children.Add(infoBody); info.Child = explanation;
        summary.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        summary.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var copy = new Grid();
        remaining.FontSize = 13; remaining.VerticalAlignment = VerticalAlignment.Top;
        status.FontSize = 11; status.VerticalAlignment = VerticalAlignment.Bottom;
        remaining.TextLineBounds = status.TextLineBounds = TextLineBounds.Tight;
        remaining.TextTrimming = status.TextTrimming = TextTrimming.CharacterEllipsis;
        copy.Children.Add(remaining); copy.Children.Add(status); summary.Children.Add(copy);
        var value = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Bottom };
        number.FontSize = 36; number.FontFamily = medium; number.TextLineBounds = TextLineBounds.Tight;
        percent.FontSize = 18; percent.FontFamily = medium; percent.Text = "%"; percent.TextLineBounds = TextLineBounds.Tight; percent.VerticalAlignment = VerticalAlignment.Bottom;
        value.Children.Add(number); value.Children.Add(percent); Grid.SetColumn(value, 1); summary.Children.Add(value);
        today.FontSize = 13; today.FontFamily = medium;
        heading.Children.Add(today);
        foreach (var child in new UIElement[] { header, summary, heading, plot, legend }) layout.Children.Add(child);
        cardLayers.Children.Add(layout);
        cardLayers.Children.Add(info);
        surface.Child = cardLayers;
        animatedSurface = new ShellAnimatedSurface(surface, initial.Light);
        surface.Width = CardWidth;
        windowBackground.Children.Add(animatedSurface.Root); Content = windowBackground;
        surface.KeyDown += OnKeyDown;
        surface.Loaded += OnLoaded;
        AppWindow.Closing += OnNativeClosing;
        Closed += OnClosed;
        colors.ColorValuesChanged += OnColorsChanged;
        minute = DispatcherQueue.CreateTimer(); minute.Interval = TimeSpan.FromMinutes(1); minute.Tick += OnMinute;
        infoDelay = DispatcherQueue.CreateTimer();
        infoDelay.IsRepeating = false;
        infoDelay.Interval = TimeSpan.FromMilliseconds(InfoHoverDelayMs);
        infoDelay.Tick += OnInfoDelay;
        ApplyModel(initial);
    }

    private void OnIdentitySizeChanged(object sender, SizeChangedEventArgs args) => name.MaxWidth = Math.Max(0, args.NewSize.Width - 26);
    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (layoutRoot is null && surface.XamlRoot is { } currentRoot)
        {
            layoutRoot = currentRoot;
            layoutRoot.Changed += OnLayoutRootChanged;
        }
        if (shown) { Position(); if (!nonActivatingProbe && CustomMenuNative.GetForegroundWindow() == hwnd) infoButton.Focus(FocusState.Programmatic); }
        QueueNativeMaterialRefresh();
    }
    private void OnLayoutRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!closed && shown && Math.Abs(sender.RasterizationScale - scale) > .001) Position();
    }
    private void OnMinute(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) { if (!closed) RefreshRequested?.Invoke(this, EventArgs.Empty); }
    private void OnColorsChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (closed || closePending || IsDismissed) return;
        var background = colors.GetColorValue(UIColorType.Background);
        model.Light = background.R * .299 + background.G * .587 + background.B * .114 >= 128;
        ApplyColors(); DrawPlot(); DrawLegend();
    });
    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape) return;
        args.Handled = true;
        if (info.Visibility == Visibility.Visible) EndInfoHover(); else Close();
    }
    private void OnInfoPointerEntered(object sender, PointerRoutedEventArgs args) => BeginInfoHover();
    private void OnInfoPointerExited(object sender, PointerRoutedEventArgs args) => EndInfoHover();
    private void BeginInfoHover()
    {
        if (closed || closePending || !shown) return;
        infoPointerInside = true;
        if (info.Visibility == Visibility.Visible) FadeInfo(true);
        else infoDelay.Start();
    }
    private void EndInfoHover(bool immediately = false)
    {
        infoPointerInside = false;
        infoDelay.Stop();
        FadeInfo(false, immediately);
    }
    private void OnInfoDelay(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (!infoPointerInside || closed || closePending || !shown) return;
        var bounds = infoButton.TransformToVisual(cardLayers).TransformBounds(
            new Windows.Foundation.Rect(0, 0, infoButton.ActualWidth, infoButton.ActualHeight));
        double right = Math.Max(12, cardLayers.ActualWidth - bounds.Left + 6);
        double top = Math.Max(12, bounds.Top);
        info.Width = Math.Min(248, Math.Max(1, cardLayers.ActualWidth - right - 12));
        info.MaxHeight = Math.Max(1, cardLayers.ActualHeight - top - 12);
        info.Margin = new(12, top, right, 12);
        FadeInfo(true);
    }
    private void FadeInfo(bool show, bool immediately = false)
    {
        bool wasHidden = info.Visibility == Visibility.Collapsed;
        ReleaseInfoFade();
        if (!show && wasHidden) return;
        var visual = infoVisual ??= ElementCompositionPreview.GetElementVisual(info);
        infoFadeShowing = show;
        if (immediately || !AnimationsEnabled())
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = show ? 1 : 0;
            info.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        if (show && wasHidden)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = 0;
            info.Visibility = Visibility.Visible;
        }
        var compositor = visual.Compositor;
        infoFadeAnimation = compositor.CreateScalarKeyFrameAnimation();
        infoFadeAnimation.Duration = TimeSpan.FromMilliseconds(show ? InfoFadeInMs : InfoFadeOutMs);
        // A quick return reverses the current fade without an opacity jump.
        infoFadeAnimation.InsertExpressionKeyFrame(0, "this.StartingValue");
        using var easing = compositor.CreateCubicBezierEasingFunction(new(.33f, 0), new(.67f, 1));
        infoFadeAnimation.InsertKeyFrame(1, show ? 1 : 0, easing);
        infoFadeBatch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        infoFadeBatch.Completed += OnInfoFadeCompleted;
        visual.StartAnimation("Opacity", infoFadeAnimation);
        infoFadeBatch.End();
    }
    private void OnInfoFadeCompleted(object sender, CompositionBatchCompletedEventArgs args)
    {
        if (!ReferenceEquals(sender, infoFadeBatch)) return;
        if (infoVisual is { } visual)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = infoFadeShowing ? 1 : 0;
        }
        if (!infoFadeShowing) info.Visibility = Visibility.Collapsed;
        ReleaseInfoFade();
    }
    private void ReleaseInfoFade()
    {
        if (infoFadeBatch is not null)
        {
            infoFadeBatch.Completed -= OnInfoFadeCompleted;
            infoFadeBatch.Dispose(); infoFadeBatch = null;
        }
        infoFadeAnimation?.Dispose(); infoFadeAnimation = null;
    }
    private void OnNativeActivationChanged(bool active)
    {
        // The native hook queues notifications. An older Hide/Show activation
        // must not dismiss a successor already using this same HWND.
        if (active == nativeWindowBacking.IsNativeActive) HandleActivation(active);
    }
    private void HandleActivation(bool active)
    {
        windowActive = active;
        // WinUI/DWM can bounce activation while loading a cloaked HWND. Real
        // external interaction in this interval is observed independently.
        if (SystemBackdrop is QuickSettingsBackdrop { IsRevealed:false }) return;
        if (active) { activationObserved = true; deactivationGrace?.Stop(); return; }
        if (nonActivatingProbe) return;
        if (!shown || closed || closePending) return;
        deactivationReleaseObserved = false;
        if (ShouldDeferTrayGesture())
        {
            // Mouse-down deactivates the popup before the tray's delayed single
            // click can toggle it. Let that callback close this same instance.
            // A cancelled drag/release elsewhere must not leave an inactive card.
            if (deactivationGrace is null)
            {
                deactivationGrace = DispatcherQueue.CreateTimer();
                deactivationGrace.IsRepeating = false;
                deactivationGrace.Tick += OnDeactivationGrace;
            }
            deactivationGrace.Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime() + 150);
            deactivationGrace.Start();
            return;
        }
        if (activating) { if (activationObserved) externalDepartureObserved = true; return; }
        externalDepartureObserved = true;
        Close();
    }
    private void OnDeactivationGrace(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (closed || closePending) return;
        windowActive = CustomMenuNative.GetForegroundWindow() == hwnd;
        if (windowActive) return;
        if (BatteryDayDeactivation.CanCloseAfterGraceTick((GetAsyncKeyState(1) & 0x8000) != 0, ref deactivationReleaseObserved)) Close();
        else sender.Start(); // One-shot: rearm only for this still-pending gesture.
    }

    // The reference close animation completes before Hide. The in-process
    // host then retires this card on the UI thread; no separate process/cache.
    public new async void Close()
    {
        if (closed || closePending || IsDismissed) return;
        var dismissed = dismissal.BeginDismissal();
        int generation = dismissed.Generation;
        closePending = true;
        UiEventLog.Write($"Day close start hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
        activating = false;
        minute.Stop(); deactivationGrace?.Stop();
        EndInfoHover(immediately: true);
        // The host can queue a successor while this exit finishes. It retains
        // this owner only for that request, then starts the reference fresh entry.
        try { if (BeforeDismissAsync is { } flush) await flush(); }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        if (closed || destroying || !dismissal.IsCurrent(generation)) return;
        try
        {
            if (animatedSurface is not null && !await animatedSurface.AnimateAsync(false, AnimationsEnabled()))
            {
                if (!closed && !destroying && dismissal.IsCurrent(generation)) closePending = false;
                dismissal.Complete(dismissed, false);
                return;
            }
        }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        if (closed || destroying || !dismissal.IsCurrent(generation)) return;
        StopDismissObservation();
        shown = false;
        UiEventLog.Write($"Day before animated Hide hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
        HideWithoutActivation();
        UiEventLog.Write($"Day after animated Hide hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
        IsDismissed = true;
        if (!closed && !destroying)
        {
            closePending = false;
            try { Dismissed?.Invoke(this, EventArgs.Empty); }
            finally { dismissal.Complete(dismissed, true); }
        }
    }

    private void HideWithoutActivation()
    {
        // AppWindow.Hide can restore the application's previous foreground
        // window while a newly opened Shell popup is still taking activation.
        // Hide this transient HWND without activating/reordering another window.
        const uint flags = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0080 | 0x0200;
        if (!SetWindowPos(hwnd, 0, 0, 0, 0, 0, flags))
        {
            UiEventLog.Write("Day native no-activate hide failed: " + Marshal.GetLastWin32Error());
            AppWindow.Hide(); // Last-resort visibility cleanup, never the ordinary path.
        }
    }

    public void Destroy() => _ = ObserveRetirementAsync();
    private async Task ObserveRetirementAsync()
    {
        try { await DestroyAsync(); }
        catch (Exception error) { UiEventLog.Write("Day retirement: " + error); }
    }
    public Task DestroyAsync(bool deferForInputSwitch = false)
    {
        if (!deferForInputSwitch) CompleteInputSwitchRetirement();
        if (retirement is not null)
        {
            return retirement;
        }
        if (closed) return Task.CompletedTask;
        dismissal.Retire();
        destroying = true; closePending = true; shown = false;
        StopDismissObservation();
        animatedSurface?.Cancel();
        minute.Stop(); deactivationGrace?.Stop();
        HideWithoutActivation();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        retirement = done.Task;
        if (!uiQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            try
            {
                if (BeforeCloseAsync is { } flush) await flush();
                // The owned external backdrop link must close on its UI thread,
                // before Window.Close can release the native content site.
                UiEventLog.Write($"Day before retire Close hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
                // Match WinUI CloseImpl: PrepareToClose must precede removal
                // of focused controls. Our external backdrop alone retires first.
                // InputSwitcher retains the previously focused input island.
                // Destroying it while the picker is open also dismisses the
                // picker, even after its foreground event has been observed.
                // Keep only this hidden input host until the picker closes;
                // do not reactivate or modify any of the Shell's windows.
                if (deferForInputSwitch && !inputSwitchDeferralCancelled && externalDepartureObserved)
                    inputSwitchRetirement = ShellInputSwitchRetirement.TryCreate(closingFocusTarget, uiQueue);
                PrepareVisualRetirement();
                UiEventLog.Write($"Day after backdrop retire hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
                if (inputSwitchRetirement is { } inputLease)
                {
                    await inputLease.Completion;
                    inputLease.Dispose(); inputSwitchRetirement = null;
                }
                nativeCloseAllowed = true; base.Close(); closed = true; shown = false;
                UiEventLog.Write($"Day after framework Close hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
                ReleaseVisuals();
                UiEventLog.Write($"Day after retire Close hwnd=0x{hwnd:x} foreground=0x{CustomMenuNative.GetForegroundWindow():x}");
                done.TrySetResult();
            }
            catch (Exception error) { done.TrySetException(error); }
            finally { inputSwitchRetirement?.Dispose(); inputSwitchRetirement = null; GC.KeepAlive(this); }
        })) done.TrySetException(new InvalidOperationException("Day retirement dispatcher stopped."));
        return retirement;
    }
    internal void CompleteInputSwitchRetirement()
    { inputSwitchDeferralCancelled = true; inputSwitchRetirement?.Dispose(); }
    private void OnNativeClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (nativeCloseAllowed || closed) return;
        args.Cancel = true;
        DispatcherQueue.TryEnqueue(Close);
    }

    public void ApplyModel(BatteryDayModel next)
    {
        if (closed || closePending) return;
        // Preserve the fresh shell geometry across data-only model refreshes.
        if (shown) { next.Taskbar = model.Taskbar; next.Gap = model.Gap; }
        model = next;
        model.Bins ??= []; model.Legend ??= []; model.TimeTicks ??= [];
        string requestedFont = model.FontFamily is "Microsoft YaHei UI" or "Microsoft JhengHei UI" or "Yu Gothic UI" ? model.FontFamily : "Google Sans";
        if (selectedFont != requestedFont)
        {
            selectedFont = requestedFont;
            // Locale-specific fonts fill missing glyphs only. Latin device names,
            // digits and punctuation must retain Google Sans even in CJK locales.
            string fallback = requestedFont == "Google Sans" ? "Segoe UI" : requestedFont;
            regular = new("ms-appx:///Assets/DayFonts/GoogleSans-400.ttf#Google Sans, " + fallback);
            medium = new("ms-appx:///Assets/DayFonts/GoogleSans-500.ttf#Google Sans Medium, " + fallback);
            paletteInitialized = false;
        }
        Title = model.Name;
        name.Text = model.Name; remaining.Text = model.Remaining; status.Text = model.Status;
        UpdateDeviceIcon();
        number.Text = model.Level is >= 0 and <= 100 ? ((model.Approx || model.Approximate) ? "~" : "") + model.Level.Value : "?";
        percent.Visibility = model.Level is >= 0 and <= 100 ? Visibility.Visible : Visibility.Collapsed;
        today.Text = model.Today;
        infoTitle.Text = model.InfoTitle; infoBody.Text = model.InfoBody;
        AutomationProperties.SetName(surface, model.Name + ", " + number.Text + (percent.Visibility == Visibility.Visible ? "%" : "") + ", " + model.Status + ", " + model.Remaining);
        AutomationProperties.SetName(infoButton, model.InfoTitle);
        AutomationProperties.SetHelpText(infoButton, model.InfoBody);
        ApplyColors();
        number.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        summary.Height = Math.Max(26, number.DesiredSize.Height);
        DrawPlot(); DrawLegend();
        if (shown) Position();
    }

    internal void ShowAt(TrayShellSnapshot snapshot)
    {
        var area = snapshot.WorkArea;
        var monitor = snapshot.MonitorBounds;
        // Recreate the taskbar-edge rectangle consumed by the literal reference
        // placement routine from this invocation's real shell monitor snapshot.
        model.Taskbar = snapshot.Edge switch
        {
            TrayTaskbarEdge.Top => [area.X, monitor.Y, area.X + area.Width, area.Y],
            TrayTaskbarEdge.Left => [monitor.X, area.Y, area.X, area.Y + area.Height],
            TrayTaskbarEdge.Right => [area.X + area.Width, area.Y, monitor.X + monitor.Width, area.Y + area.Height],
            _ => [area.X, area.Y + area.Height, area.X + area.Width, monitor.Y + monitor.Height],
        };
        if (model.Taskbar[2] <= model.Taskbar[0] || model.Taskbar[3] <= model.Taskbar[1])
        {
            // Auto-hidden taskbar: retain the detected edge with a one-pixel
            // outside-work-area rectangle rather than anchoring to the cursor.
            model.Taskbar = snapshot.Edge switch
            {
                TrayTaskbarEdge.Top => [area.X, area.Y - 1, area.X + area.Width, area.Y],
                TrayTaskbarEdge.Left => [area.X - 1, area.Y, area.X, area.Y + area.Height],
                TrayTaskbarEdge.Right => [area.X + area.Width, area.Y, area.X + area.Width + 1, area.Y + area.Height],
                _ => [area.X, area.Y + area.Height, area.X + area.Width, area.Y + area.Height + 1],
            };
        }
        model.Gap = 12; // Explicit value sent by the actual reference Python caller.
        var icon = snapshot.Anchor;
        ShowAt(new(icon.Left, icon.Top, icon.Right - icon.Left, icon.Bottom - icon.Top), area, snapshot.Scale);
    }

    public void ShowAt(RectInt32 trayRect, RectInt32 workingArea, double dpiScale)
    {
        if (closed || closePending) return;
        dismissal.BeginPresentation();
        nonActivatingProbe = NextShowIsNonActivatingProbe;
        NextShowIsNonActivatingProbe = false;
        anchor = trayRect; work = workingArea;
        scale = double.IsFinite(dpiScale) && dpiScale is >= .5 and <= 8 ? dpiScale : 1;
        activating = true;
        StartDismissObservation();
        IsDismissed = false; pendingShowAnimation = true;
        animatedSurface?.PrepareShow();
        Position(); shown = true;
        AppWindow.Show(false); // Activate once only after the prepared surface is revealed.
        minute.Start();
        QueueNativeMaterialRefresh();
    }

    public void PrepareHidden()
    {
        if (closed || shown) return;
        IsDismissed = true;
        animatedSurface?.PrepareShow();
        AppWindow.ResizeClient(new(530, 400));
        AppWindow.Show(false); // Initial DWM cloak keeps this entirely invisible.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!shown && !closed) AppWindow.Hide();
        });
    }

    private void QueueNativeMaterialRefresh()
    {
        int generation = dismissal.Generation;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => RefreshNativeMaterial(generation));
    }
    private async void RefreshNativeMaterial(int generation)
    {
        if (!dismissal.IsCurrent(generation) || !shown || closed || closePending || SystemBackdrop is not QuickSettingsBackdrop backdrop) return;
        try
        {
            backdrop.UpdateTheme(model.Light);
            backdrop.Reveal();
            if (externalDepartureObserved) { activating = false; Close(); return; }
            // A cloaked initial activation may not take effect. Retry only if
            // no external click/focus departure happened during preparation.
            if (!nonActivatingProbe && backdrop.IsRevealed && !activationObserved && CustomMenuNative.GetForegroundWindow() == openingForeground)
            {
                Activate(); SetForegroundWindow(hwnd);
                if (CustomMenuNative.GetForegroundWindow() == hwnd) infoButton.Focus(FocusState.Programmatic);
            }
            CustomMenuNative.Stack([hwnd]);
            if (activating)
            {
                activating = false;
                if (!nonActivatingProbe) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () => { if (dismissal.IsCurrent(generation) && shown && !closed && !closePending) HandleActivation(backdrop.IsNativeActive); });
            }
            if (pendingShowAnimation && animatedSurface is not null)
            {
                pendingShowAnimation = false;
                await animatedSurface.AnimateAsync(true, AnimationsEnabled());
            }
        }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); if (dismissal.IsCurrent(generation)) Close(); }
    }
    private bool AnimationsEnabled()
    {
        try { return colors.AnimationsEnabled; }
        catch (COMException) { return false; }
    }

    private void Position()
    {
        if (positioning || closed) return;
        positioning = true;
        try
        {
            // Python may be DPI-unaware. Its scale is only a placement hint;
            // the actual HWND DPI determines this XAML client's pixel size.
            // A move can change monitor DPI, so settle once on the target monitor.
            for (int pass = 0; pass < 2; pass++)
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi > 0) scale = dpi / 96.0;
                else if (layoutRoot is { } current) scale = current.RasterizationScale;
                animatedSurface?.SetScale(scale);
                surface.Measure(new(CardWidth, double.PositiveInfinity));
                double heightDip = surface.DesiredSize.Height;
                int width = (int)Math.Round(CardWidth * scale), height = (int)Math.Ceiling(heightDip * scale);
                var padding = animatedSurface?.Padding ?? new Thickness(80);
                var direction = new System.Numerics.Vector3(0,36,0);
                if (model.Taskbar is { Length:4 } bar && bar[2]>bar[0] && bar[3]>bar[1])
                {
                    if (bar[2]-bar[0]>bar[3]-bar[1])
                    {
                        if (bar[1]<=work.Y) { direction=new(0,-36,0); }
                    }
                    else if(bar[0]<=work.X) { direction=new(-36,0,0); }
                    else { direction=new(36,0,0); }
                }
                if(animatedSurface is not null) { animatedSurface.Panel.Margin=padding;animatedSurface.MotionOffset=direction; }
                AppWindow.ResizeClient(new(width+(int)Math.Round((padding.Left+padding.Right)*scale),height+(int)Math.Round((padding.Top+padding.Bottom)*scale)));
                var (x, y) = BatteryDayPlacement.Place(anchor.X + anchor.Width / 2, anchor.Y + anchor.Height / 2,
                    width, height, [work.X, work.Y, work.X + work.Width, work.Y + work.Height], model.Taskbar, scale, model.Gap);
                AppWindow.Move(new(x-(int)Math.Round(padding.Left*scale),y-(int)Math.Round(padding.Top*scale)));
                animatedSurface?.SetWorkAreaClip(CustomMenuNative.Bounds(hwnd),work,scale,hwnd);
                if (Math.Abs(GetDpiForWindow(hwnd) / 96.0 - scale) < .001) break;
            }
        }
        finally { positioning = false; }
    }

    private static Color Hex(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static SolidColorBrush Brush(uint rgb) => new(Hex(rgb));
    private void ApplyColors()
    {
        bool light = model.Light;
        var accent = colors.GetColorValue(light ? UIColorType.AccentDark1 : UIColorType.AccentLight2);
        if (paletteInitialized && light == paletteLight && accent.Equals(paletteAccent)) return;
        paletteInitialized = true; paletteLight = light; paletteAccent = accent;
        windowBackground.RequestedTheme = surface.RequestedTheme = light ? ElementTheme.Light : ElementTheme.Dark;
        info.RequestedTheme = surface.RequestedTheme;
        var background = Hex(light ? 0xF8F8F8u : 0x252525u);
        if (SystemBackdrop is QuickSettingsBackdrop backdrop) backdrop.UpdateTheme(light);
        animatedSurface?.UpdateTheme(light);
        windowBackground.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        surface.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreground = Brush(light ? 0x202020u : 0xF3F3F3u); secondary = Brush(light ? 0x666666u : 0xB7B7B7u);
        grid = animatedSurface?.BorderBrush ?? (SolidColorBrush)surface.BorderBrush;
        // Mix the system accent into the surface, matching the approved muted palette.
        battery = new(Color.FromArgb(255, Blend(accent.R, background.R), Blend(accent.G, background.G), Blend(accent.B, background.B)));
        charging = Brush(light ? 0x58C76Du : 0x70CF83u);
        foreach (var text in new[] { name, remaining, number, percent, today, infoTitle, infoBody }) { text.Foreground = foreground; text.FontFamily = text == remaining || text == infoBody ? regular : medium; }
        status.Foreground = secondary; status.FontFamily = regular;
        infoButton.Foreground = secondary;
        infoIcon.Content = new FontIcon
        {
            Glyph = "\uE946", FontFamily = new("Segoe Fluent Icons"), FontSize = 16,
            IsTextScaleFactorEnabled = false, Foreground = secondary,
        };
        UpdateDeviceIcon();
    }
    private static byte Blend(byte accent, byte surface) => (byte)Math.Round(accent * .44 + surface * .56);
    private void UpdateDeviceIcon()
    {
        if (!paletteInitialized) return;
        string glyph = ReferenceDayLucide.DeviceKindGlyph(model.Kind);
        var ink = foreground.Color;
        if (glyph == displayedDeviceGlyph && ink.Equals(displayedDeviceInk)) return;
        displayedDeviceGlyph = glyph; displayedDeviceInk = ink;
        deviceIcon.Content = ReferenceDayLucide.CreateLucideIcon(glyph, 18, $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}");
    }
    private TextBlock Text(string text, double size, SolidColorBrush brush)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontFamily = regular, Foreground = brush, TextLineBounds = TextLineBounds.Full };
        Typography.SetStandardLigatures(block, false);
        return block;
    }
    private void Place(UIElement item, double x, double y) { Canvas.SetLeft(item, x); Canvas.SetTop(item, y); plot.Children.Add(item); }
    private void DrawPlot()
    {
        ReleaseTimeTickHandlers();plot.Children.Clear();
        double progress = double.IsFinite(model.Progress) ? Math.Clamp(model.Progress, 0, 1) : 0;
        foreach (int value in new[] { 100, 50, 0 })
        {
            double y = PlotBottom - value * PlotHeight / 100;
            Place(new Line { X2 = PlotWidth, Stroke = grid, StrokeThickness = surface.BorderThickness.Left }, 0, y);
            var label = Text(value + "%", AxisFontSize, secondary); label.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            Place(label, 311 - label.DesiredSize.Width / 2, y - label.DesiredSize.Height / 2);
        }
        bool any = false;
        for (int i = 0; i < Math.Min(48, model.Bins.Length); i++)
        {
            var bin = model.Bins[i];
            if (bin is null) continue;
            if (bin.Forecast) continue; // Forecast is one continuous area, never historical bars.
            if (bin.Level is not double level || !double.IsFinite(level) || level is < 0 or > 100) continue;
            any = true;
            double width = PlotWidth / 48 - 1.6, height = level * PlotHeight / 100, x = i * PlotWidth / 48 + .8;
            width = Math.Min(width, PlotWidth * progress - x);
            if(width <= 0) continue; // History must never extend to the future side of the current-time marker.
            var bar = new Rectangle { Width = width, Height = height, RadiusX = width / 2, RadiusY = width / 2, Fill = bin.Charging ? charging : battery, Opacity = bin.Approximate ? .65 : 1 };
            Place(bar, x, PlotBottom - height);
        }
        if (!any)
        {
            var empty = Text(model.NoHistory, 13, secondary); empty.Width = PlotWidth; empty.TextWrapping = TextWrapping.Wrap; empty.TextAlignment = TextAlignment.Center;
            empty.Measure(new(PlotWidth, double.PositiveInfinity));
            Place(empty, 0, PlotTop + Math.Max(0, (PlotHeight - empty.DesiredSize.Height) / 2));
        }
        if (any && model.Level is >= 0 and <= 100 && model.ForecastEnd is double end && double.IsFinite(end) &&
            end > progress && end <= 1 && model.ForecastEndLevel is double endLevel && double.IsFinite(endLevel) && endLevel is >= 0 and <= 100)
        {
            double x1 = PlotWidth * progress, y1 = PlotBottom - model.Level.Value * PlotHeight / 100;
            double x2 = PlotWidth * end, y2 = PlotBottom - endLevel * PlotHeight / 100;
            var figure = new PathFigure { StartPoint = new(x1, y1), IsClosed = true, IsFilled = true };
            figure.Segments.Add(new LineSegment { Point = new(x2, y2) });
            figure.Segments.Add(new LineSegment { Point = new(x2, PlotBottom) });
            figure.Segments.Add(new LineSegment { Point = new(x1, PlotBottom) });
            var geometry = new PathGeometry(); geometry.Figures.Add(figure);
            Place(new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Fill = battery, Opacity = .24 }, 0, 0);
            Place(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = battery, StrokeThickness = 1.3, StrokeDashArray = new DoubleCollection { 3, 3 }, Opacity = .7 }, 0, 0);
        }
        Place(new Line { Y2 = PlotHeight + 2, Stroke = foreground, StrokeThickness = 1, Opacity = .65 }, PlotWidth * progress, PlotTop - 2);
        var timeTicks = model.TimeTicks.Length > 0 ? model.TimeTicks : new[] { 0, 6, 12, 18, 24 }
            .Select(hour => new BatteryDayAxisTick { Position = hour / 24d, Label = hour.ToString("00") }).ToArray();
        foreach (var tick in timeTicks.Take(12))
        {
            if(!double.IsFinite(tick.Position) || tick.Position is < 0 or > 1 || string.IsNullOrEmpty(tick.Label)) continue;
            var label = Text(tick.Label, AxisFontSize, secondary); label.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            label.Tag = tick.Position;
            label.SizeChanged += OnTimeTickSizeChanged;
            Place(label, 0, PlotBottom + 1);
            PositionTimeTick(label, tick.Position);
        }
        AutomationProperties.SetName(plot, model.Today + ", " + model.Time + (any ? "" : ", " + model.NoHistory));
    }
    private void ReleaseTimeTickHandlers()
    {
        foreach (var label in plot.Children.OfType<TextBlock>())
        {
            label.SizeChanged -= OnTimeTickSizeChanged;
            label.Tag = null;
        }
    }
    private static void OnTimeTickSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is TextBlock { Tag: double position } label) PositionTimeTick(label, position);
    }
    private static void PositionTimeTick(TextBlock label, double position)
    {
        // Font metrics can change after the label joins a125%/150% XamlRoot.
        // Use its real width and round inward so the last label stays in bounds.
        double width = label.ActualWidth > 0 ? label.ActualWidth : label.DesiredSize.Width;
        double raster = label.XamlRoot?.RasterizationScale ?? 1;
        double maxLeft = Math.Max(0, Math.Floor((PlotWidth - width) * raster) / raster);
        double left = Math.Round((PlotWidth * position - width / 2) * raster) / raster;
        Canvas.SetLeft(label, Math.Clamp(left, 0, maxLeft));
    }
    private void DrawLegend()
    {
        legend.Children.Clear();
        for (int i = 0; i < Math.Min(3, model.Legend.Length); i++)
        {
            var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            entry.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = i == 1 ? charging : battery, Opacity = i == 2 ? .3 : 1, VerticalAlignment = VerticalAlignment.Center });
            entry.Children.Add(Text(model.Legend[i], 11, secondary)); legend.Children.Add(entry);
        }
    }
    internal bool IsPresented => shown && SystemBackdrop is QuickSettingsBackdrop { IsRevealed: true };
    internal nint NativeWindowHandle => hwnd;
    internal nint NativePopupWindowHandle => hwnd;
    internal nint PopupWindowHandle => hwnd;
    internal RectInt32 VisiblePanelBounds()
    {
        var bounds = surface.TransformToVisual(windowBackground).TransformBounds(
            new Windows.Foundation.Rect(0, 0, surface.ActualWidth, surface.ActualHeight));
        var origin = new NativePoint();
        if (!ClientToScreen(hwnd, ref origin)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        double raster = surface.XamlRoot?.RasterizationScale ?? scale;
        return new(origin.X + (int)Math.Round(bounds.X * raster), origin.Y + (int)Math.Round(bounds.Y * raster),
            (int)Math.Round(bounds.Width * raster), (int)Math.Round(bounds.Height * raster));
    }
    internal DayPresentationSmoke PresentationForSmoke()
    {
        var headingPoint = today.TransformToVisual(cardLayers).TransformPoint(new(0, 0));
        var reference = new DayReferencePresentation(surface.ActualWidth, surface.ActualHeight, surface.BorderThickness.Left,
            surface.CornerRadius.TopLeft, layout.Margin, summary.Margin, legend.Margin,
            regular.Source, medium.Source, name.FontSize, remaining.FontSize, status.FontSize, number.FontSize, percent.FontSize,
            today.FontSize, infoTitle.FontSize, infoBody.FontSize, foreground.Color.ToString(), secondary.Color.ToString(),
            grid.Color.ToString(), battery.Color.ToString(), charging.Color.ToString(), model.Gap,
            ((SolidColorBrush)surface.BorderBrush).Color.ToString(), false, false);
        var animation = animatedSurface!.Diagnostics with
        { NativeFrameDisabled = SystemBackdrop is QuickSettingsBackdrop { NativeFrameDisabled: true } };
        return new(animation, false, -1, headingPoint.Y, 0,
            animatedSurface.AcrylicEnabled, VisiblePanelBounds(), reference) { Surface = animatedSurface.SurfaceDiagnostics };
    }
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint window, ref NativePoint point);
    private void OnClosed(object sender, WindowEventArgs args)
    {
        dismissal.Retire();
        closed = true; shown = false;
        // Closed is raised before DWXS.PrepareToClose inside WinUI. Do not
        // detach the focused tree from this event; finish after Close returns.
        if (!nativeCloseAllowed)
        {
            PrepareVisualRetirement();
            uiQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ReleaseVisuals);
        }
    }
    private void PrepareVisualRetirement()
    {
        if (visualHandlersReleased) return;
        visualHandlersReleased = true;
        StopDismissObservation();
        nativeWindowBacking.NativeActivationChanged -= OnNativeActivationChanged;
        nativeWindowBacking.VisibleBoundsForInput = null;
        closed = true; shown = false;
        minute?.Stop();
        if (minute is not null) minute.Tick -= OnMinute;
        RefreshRequested = null; BeforeCloseAsync = null; BeforeDismissAsync = null; Dismissed = null;
        if (deactivationGrace is not null) { deactivationGrace.Stop(); deactivationGrace.Tick -= OnDeactivationGrace; deactivationGrace = null; }
        colors.ColorValuesChanged -= OnColorsChanged;
        Closed -= OnClosed; AppWindow.Closing -= OnNativeClosing;
        surface.Loaded -= OnLoaded; surface.KeyDown -= OnKeyDown;
        infoButton.PointerEntered -= OnInfoPointerEntered;
        infoButton.PointerExited -= OnInfoPointerExited;
        infoButton.PointerCanceled -= OnInfoPointerExited;
        infoDelay.Stop(); infoDelay.Tick -= OnInfoDelay;
        ReleaseInfoFade(); infoVisual?.StopAnimation("Opacity"); infoVisual = null;
        if (layoutRoot is not null) { layoutRoot.Changed -= OnLayoutRootChanged; layoutRoot = null; }
        if (header.Children[0] is StackPanel identity) identity.SizeChanged -= OnIdentitySizeChanged;
        ReleaseTimeTickHandlers();
        animatedSurface?.RetireOwnedBackdropBeforeWindowClose();
    }
    private void ReleaseVisuals()
    {
        if (visualsReleased) return;
        visualsReleased = true;
        // No Window/AppWindow getters or setters are valid after Window.Close.
        // All event subscriptions and composition resources retired beforehand.
        animatedSurface?.ReleaseClosedTree(); animatedSurface = null;
        info.Child = null;
        ReleaseTimeTickHandlers();plot.Children.Clear(); legend.Children.Clear(); layout.Children.Clear(); cardLayers.Children.Clear(); surface.Child = null; windowBackground.Children.Clear();
        model = new();
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint window);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
