using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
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
    private const double CardWidth = 360, PlotWidth = 294, PlotHeight = 75, PlotTop = 9, PlotBottom = PlotTop + PlotHeight;
    private const double AxisFontSize = 10;
    private readonly UISettings colors = new();
    private readonly Grid windowBackground = new();
    private readonly Border surface = new() { CornerRadius = new(0), BorderThickness = new(0) };
    private readonly StackPanel layout = new() { Margin = new(19, 17, 19, 11) };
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
    private readonly FontIcon infoIcon = new()
    {
        Glyph = "\uE946", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
        Width = 20, Height = 20, IsTextScaleFactorEnabled = false,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly Flyout info = new() { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
    private readonly TextBlock infoTitle = new(), infoBody = new();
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
#if HALO_BATTERY_VERIFICATION
    private readonly bool debugDayPinned = Environment.GetCommandLineArgs().Contains("--debug-day-pinned");
#endif

    public BatteryDayWindow(BatteryDayModel initial)
    {
        model = initial;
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
        SetWindowLongPtr(hwnd, -16, (nint)(windowStyle & ~0x00CC0000)); // no caption/dialog/resize frame
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x0037); // apply frame change without moving or activating
        // The same native acrylic, contour and border as the existing menu.
        SystemBackdrop = new ContextMenuBackdrop(hwnd, initial.Light);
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
        infoButton.Click += OnInfoClick;
        var explanation = new StackPanel { Width = 250, Spacing = 8 };
        infoTitle.FontSize = 14; infoTitle.FontFamily = medium;
        infoBody.FontSize = 13; infoBody.FontFamily = regular;
        infoTitle.TextWrapping = infoBody.TextWrapping = TextWrapping.Wrap;
        explanation.Children.Add(infoTitle); explanation.Children.Add(infoBody); info.Content = explanation;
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
        surface.Child = layout;
        windowBackground.Children.Add(surface); Content = windowBackground;
        surface.KeyDown += OnKeyDown;
        surface.Loaded += OnLoaded;
        Activated += OnActivated;
        AppWindow.Closing += OnNativeClosing;
        Closed += OnClosed;
        colors.ColorValuesChanged += OnColorsChanged;
        minute = DispatcherQueue.CreateTimer(); minute.Interval = TimeSpan.FromMinutes(1); minute.Tick += OnMinute;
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
        if (shown) Position();
        infoButton.Focus(FocusState.Pointer);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RefreshNativeMaterial);
#if HALO_BATTERY_VERIFICATION
        QueueDayVerificationCapture();
#endif
    }
    private void OnLayoutRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!closed && shown && Math.Abs(sender.RasterizationScale - scale) > .001) Position();
    }
    private void OnMinute(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) { if (!closed) RefreshRequested?.Invoke(this, EventArgs.Empty); }
    private void OnColorsChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (closed || closePending) return;
        var background = colors.GetColorValue(UIColorType.Background);
        model.Light = background.R * .299 + background.G * .587 + background.B * .114 >= 128;
        ApplyColors(); DrawPlot(); DrawLegend();
    });
    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape) return;
        args.Handled = true;
        if (info.IsOpen) info.Hide(); else Close();
    }
    private void OnInfoClick(object sender, RoutedEventArgs args) { if (info.IsOpen) info.Hide(); else info.ShowAt(infoButton); }
    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        windowActive = args.WindowActivationState != WindowActivationState.Deactivated;
        deactivationReleaseObserved = false;
        if (windowActive) { deactivationGrace?.Stop(); return; }
#if HALO_BATTERY_VERIFICATION
        if (debugDayPinned) { deactivationGrace?.Stop(); return; }
#endif
        if (!shown || closed || closePending) return;
        if (GetCursorPos(out var pointer) && BatteryDayDeactivation.CanDeferTrayDeactivation(
            pointer.X, pointer.Y, (GetAsyncKeyState(1) & 0x8000) != 0, anchor.X, anchor.Y, anchor.Width, anchor.Height))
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
        Close();
    }
    private void OnDeactivationGrace(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
#if HALO_BATTERY_VERIFICATION
        if (debugDayPinned) return;
#endif
        if (windowActive || closed || closePending) return;
        if (BatteryDayDeactivation.CanCloseAfterGraceTick((GetAsyncKeyState(1) & 0x8000) != 0, ref deactivationReleaseObserved)) Close();
        else sender.Start(); // One-shot: rearm only for this still-pending gesture.
    }

    // Flush the final protocol message before destroying the last WinUI HWND.
    // Window.Close is not virtual: AppWindow.Closing also funnels native closes
    // through this path, so escape, deactivation and host requests agree.
    public new async void Close()
    {
        if (closed || closePending) return;
        closePending = true;
        minute.Stop();
        deactivationGrace?.Stop();
        try { if (BeforeCloseAsync is { } flush) await flush(); }
        catch (Exception error) { System.Diagnostics.Debug.WriteLine(error); }
        finally
        {
            if (!closed) { nativeCloseAllowed = true; base.Close(); }
        }
    }
    private void OnNativeClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (nativeCloseAllowed || closed) return;
        args.Cancel = true;
        DispatcherQueue.TryEnqueue(Close);
    }

    public void ApplyModel(BatteryDayModel next)
    {
        if (closed || closePending) return;
        model = next;
        model.Bins ??= []; model.Legend ??= [];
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
        ToolTipService.SetToolTip(infoButton, model.InfoTitle);
        ApplyColors();
        number.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        summary.Height = Math.Max(26, number.DesiredSize.Height);
        DrawPlot(); DrawLegend();
        if (shown) Position();
    }

    public void ShowAt(RectInt32 trayRect, RectInt32 workingArea, double dpiScale)
    {
        if (closed || closePending) return;
        anchor = trayRect; work = workingArea;
        scale = double.IsFinite(dpiScale) && dpiScale is >= .5 and <= 8 ? dpiScale : 1;
        Position(); shown = true; Activate(); minute.Start();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RefreshNativeMaterial);
#if HALO_BATTERY_VERIFICATION
        if (surface.IsLoaded) QueueDayVerificationCapture();
#endif
    }

    private void RefreshNativeMaterial()
    {
        if (shown && !closed && !closePending && SystemBackdrop is ContextMenuBackdrop backdrop)
        {
            backdrop.UpdateTheme(model.Light);
            backdrop.Reveal();
        }
    }

    private void Position()
    {
        if (positioning || closed) return;
        positioning = true;
        try
        {
            surface.Measure(new(CardWidth, double.PositiveInfinity));
            double heightDip = surface.DesiredSize.Height;
            // Python may be DPI-unaware. Its scale is only a placement hint;
            // the actual HWND DPI determines this XAML client's pixel size.
            // A move can change monitor DPI, so settle once on the target monitor.
            for (int pass = 0; pass < 2; pass++)
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi > 0) scale = dpi / 96.0;
                else if (layoutRoot is { } current) scale = current.RasterizationScale;
                AppWindow.ResizeClient(new((int)Math.Round(CardWidth * scale), (int)Math.Ceiling(heightDip * scale)));
                int width = AppWindow.Size.Width, height = AppWindow.Size.Height;
                var (x, y) = BatteryDayPlacement.Place(anchor.X + anchor.Width / 2, anchor.Y + anchor.Height / 2,
                    width, height, [work.X, work.Y, work.X + work.Width, work.Y + work.Height], model.Taskbar, scale, model.Gap);
                AppWindow.Move(new(x, y));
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
        if (info.Content is FrameworkElement explanation) explanation.RequestedTheme = surface.RequestedTheme;
        var background = Hex(light ? 0xF8F8F8u : 0x252525u);
        if (SystemBackdrop is ContextMenuBackdrop backdrop) backdrop.UpdateTheme(light);
        windowBackground.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        surface.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreground = Brush(light ? 0x202020u : 0xF3F3F3u); secondary = Brush(light ? 0x666666u : 0xB7B7B7u); grid = Brush(light ? 0xDEDEDEu : 0x414141u);
        // Mix the system accent into the surface, matching the approved muted palette.
        battery = new(Color.FromArgb(255, Blend(accent.R, background.R), Blend(accent.G, background.G), Blend(accent.B, background.B)));
        charging = Brush(light ? 0x58C76Du : 0x70CF83u);
        foreach (var text in new[] { name, remaining, number, percent, today, infoTitle, infoBody }) { text.Foreground = foreground; text.FontFamily = text == remaining || text == infoBody ? regular : medium; }
        status.Foreground = secondary; status.FontFamily = regular;
        infoButton.Foreground = secondary;
        infoIcon.Foreground = secondary;
        UpdateDeviceIcon();
    }
    private static byte Blend(byte accent, byte surface) => (byte)Math.Round(accent * .44 + surface * .56);
    private void UpdateDeviceIcon()
    {
        if (!paletteInitialized) return;
        string glyph = MainWindow.DeviceKindGlyph(model.Kind);
        var ink = foreground.Color;
        if (glyph == displayedDeviceGlyph && ink.Equals(displayedDeviceInk)) return;
        displayedDeviceGlyph = glyph; displayedDeviceInk = ink;
        deviceIcon.Content = MainWindow.CreateLucideIcon(glyph, 18, $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}");
    }
    private TextBlock Text(string text, double size, SolidColorBrush brush) => new() { Text = text, FontSize = size, FontFamily = regular, Foreground = brush, TextLineBounds = TextLineBounds.Full };
    private void Place(UIElement item, double x, double y) { Canvas.SetLeft(item, x); Canvas.SetTop(item, y); plot.Children.Add(item); }
    private void DrawPlot()
    {
        plot.Children.Clear();
        foreach (int value in new[] { 100, 50, 0 })
        {
            double y = PlotBottom - value * PlotHeight / 100;
            Place(new Line { X2 = PlotWidth, Stroke = grid, StrokeThickness = 1 }, 0, y);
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
            var bar = new Rectangle { Width = width, Height = height, RadiusX = width / 2, RadiusY = width / 2, Fill = bin.Charging ? charging : battery, Opacity = bin.Approximate ? .65 : 1 };
            Place(bar, x, PlotBottom - height);
        }
        if (!any)
        {
            var empty = Text(model.NoHistory, 13, secondary); empty.Width = PlotWidth; empty.TextWrapping = TextWrapping.Wrap; empty.TextAlignment = TextAlignment.Center;
            empty.Measure(new(PlotWidth, double.PositiveInfinity));
            Place(empty, 0, PlotTop + Math.Max(0, (PlotHeight - empty.DesiredSize.Height) / 2));
        }
        double progress = double.IsFinite(model.Progress) ? Math.Clamp(model.Progress, 0, 1) : 0;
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
        foreach (int hour in new[] { 0, 6, 12, 18, 24 })
        {
            var label = Text(hour.ToString("00"), AxisFontSize, secondary); label.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            double x = PlotWidth * hour / 24 - (hour == 0 ? 0 : hour == 24 ? label.DesiredSize.Width : label.DesiredSize.Width / 2);
            Place(label, x, PlotBottom + 1);
        }
        AutomationProperties.SetName(plot, model.Today + ", " + model.Time + (any ? "" : ", " + model.NoHistory));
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
    private void OnClosed(object sender, WindowEventArgs args)
    {
        closed = true; shown = false;
        minute.Stop(); minute.Tick -= OnMinute; RefreshRequested = null; BeforeCloseAsync = null;
        if (deactivationGrace is not null) { deactivationGrace.Stop(); deactivationGrace.Tick -= OnDeactivationGrace; deactivationGrace = null; }
        colors.ColorValuesChanged -= OnColorsChanged;
        Activated -= OnActivated; Closed -= OnClosed; AppWindow.Closing -= OnNativeClosing;
        surface.Loaded -= OnLoaded; surface.KeyDown -= OnKeyDown; infoButton.Click -= OnInfoClick;
        if (layoutRoot is not null) { layoutRoot.Changed -= OnLayoutRootChanged; layoutRoot = null; }
        if (header.Children[0] is StackPanel identity) identity.SizeChanged -= OnIdentitySizeChanged;
        info.Hide(); info.Content = null; SystemBackdrop = null; plot.Children.Clear(); legend.Children.Clear(); layout.Children.Clear(); surface.Child = null; windowBackground.Children.Clear(); Content = null;
        model = new();
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
