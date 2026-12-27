using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Input;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

namespace HaloBattery.Settings;

internal sealed partial class WhatsNewWindow
{
    private sealed class ModeTile
    {
        internal readonly Border Frame = new() { BorderThickness = new(1), CornerRadius = new(6), Padding = new(4, 4, 4, 5) };
        internal readonly Image Preview = new() { Width = 132, Height = 44, Stretch = Stretch.Fill };
        internal readonly RadioButton Choice = new()
        {
            GroupName = "WidgetDisplay", MinWidth = 0, MinHeight = 24, HorizontalAlignment = HorizontalAlignment.Center
        };
        internal readonly TextBlock Hint = new() { TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
        internal bool Over;
    }

    private ModeTile? oneTile, allTile;
    private readonly SolidColorBrush normalTile = new();
    private IWidgetPreview? widgetPreview;
    private SKBitmap? previewPixels;
    private SKCanvas? previewCanvas;
    private uint previewDpi;
    private bool previewLight, renderingPreview, animatePreview;
    private WidgetPreviewStyle previewStyle;

    private void BuildModePicker(Grid panel, WidgetOffer offer)
    {
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var tiles = new Grid { ColumnSpacing = 9 };
        tiles.ColumnDefinitions.Add(new());
        tiles.ColumnDefinitions.Add(new());
        // Both hints participate in measurement so switching modes cannot move the buttons.
        var hints = new Grid();
        var picker = new StackPanel { Margin = new(0, 12, 0, 0), Spacing = 8 };
        picker.Children.Add(tiles);
        picker.Children.Add(hints);
        Grid.SetRow(picker, 1);
        Grid.SetColumnSpan(picker, 2);
        panel.Children.Add(picker);

        ModeTile Add(int column, string name, string hint)
        {
            var tile = new ModeTile();
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            ConfigureText(text, name, 13, true, ink);
            tile.Choice.Content = text;
            AutomationProperties.SetName(tile.Choice, name);
            AutomationProperties.SetHelpText(tile.Choice, hint);
            ConfigureText(tile.Hint, hint, 12, false, muted);
            AutomationProperties.SetAccessibilityView(tile.Hint, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            hints.Children.Add(tile.Hint);
            var contents = new StackPanel();
            contents.Children.Add(tile.Preview);
            contents.Children.Add(tile.Choice);
            tile.Frame.Child = contents;
            Grid.SetColumn(tile.Frame, column);
            tiles.Children.Add(tile.Frame);
            tile.Frame.PointerEntered += TileEntered;
            tile.Frame.PointerExited += TileExited;
            tile.Frame.Tapped += TileTapped;
            tile.Choice.Checked += ModeChecked;
            return tile;
        }

        oneTile = Add(0, offer.OneLabel, offer.OneHint);
        allTile = Add(1, offer.AllLabel, offer.AllHint);
        widgetPreview = WinUiEntry.CreateWidgetPreview();
        SyncWidgetMode(offer.Enabled, offer.All, offer.Style);
    }

    private void PaintModes()
    {
        if (oneTile is null || allTile is null || widgetToggle is null) return;
        Paint(oneTile);
        Paint(allTile);
        void Paint(ModeTile tile)
        {
            bool selected = tile.Choice.IsChecked == true;
            tile.Choice.IsEnabled = widgetToggle.IsOn;
            tile.Frame.BorderBrush = selected ? buttonFace : dividerInk;
            tile.Frame.Background = tile.Over ? chipHover : normalTile;
            tile.Hint.Opacity = selected ? 1 : 0;
        }
    }

    private ModeTile? TileFor(object sender) => ReferenceEquals(sender, oneTile?.Frame) ? oneTile : allTile;

    private void TileEntered(object sender, PointerRoutedEventArgs args) => HoverTile(TileFor(sender), true);
    private void TileExited(object sender, PointerRoutedEventArgs args) => HoverTile(TileFor(sender), false);

    private void TileTapped(object sender, TappedRoutedEventArgs args)
    {
        if (!IsClosed && TileFor(sender) is { Choice.IsEnabled: true } tile) tile.Choice.IsChecked = true;
    }

    private void HoverTile(ModeTile? tile, bool over)
    {
        if (IsClosed || tile is null || tile.Over == over) return;
        tile.Over = over;
        PaintModes();
        if (tile != oneTile) return;
        animatePreview = AnimationsEnabled();
        RenderOneRing();
    }

    private void RefreshPreviews()
    {
        if (widgetPreview is null || IsClosed || oneTile is null || allTile is null) return;
        uint dpi = (uint)Math.Round(scale * 96);
        bool light = root.RequestedTheme == ElementTheme.Light;
        if (dpi == previewDpi && light == previewLight) return;
        previewLight = light;
        if (previewDpi != dpi)
        {
            previewDpi = dpi;
            int width = (int)Math.Round(oneTile.Preview.Width * scale);
            int height = (int)Math.Round(oneTile.Preview.Height * scale);
            previewCanvas?.Dispose();
            previewPixels?.Dispose();
            previewPixels = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            previewCanvas = new SKCanvas(previewPixels);
            oneTile.Preview.Source = new WriteableBitmap(width, height);
            allTile.Preview.Source = new WriteableBitmap(width, height);
        }
        DrawPreview(allTile);
        RenderOneRing();
    }

    private bool DrawPreview(ModeTile tile)
    {
        if (widgetPreview is null || previewCanvas is null || previewPixels is null ||
            tile.Preview.Source is not WriteableBitmap image) return false;
        bool moving = widgetPreview.Draw(previewCanvas, previewDpi, previewLight, tile == allTile,
            tile.Over, animatePreview, Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency, previewStyle);
        previewCanvas.Flush();
        using (var stream = image.PixelBuffer.AsStream()) stream.Write(previewPixels.GetPixelSpan());
        image.Invalidate();
        return moving;
    }

    private void OnPreviewFrame(object? sender, object args) => RenderOneRing();

    private void RenderOneRing()
    {
        bool moving = !IsClosed && oneTile is not null && DrawPreview(oneTile);
        if (moving == renderingPreview) return;
        renderingPreview = moving;
        if (moving) CompositionTarget.Rendering += OnPreviewFrame;
        else CompositionTarget.Rendering -= OnPreviewFrame;
    }

    private void ReleaseModePicker()
    {
        if (renderingPreview) CompositionTarget.Rendering -= OnPreviewFrame;
        renderingPreview = false;
        void Detach(ModeTile? tile)
        {
            if (tile is null) return;
            tile.Choice.Checked -= ModeChecked;
            tile.Frame.PointerEntered -= TileEntered;
            tile.Frame.PointerExited -= TileExited;
            tile.Frame.Tapped -= TileTapped;
        }
        Detach(oneTile);
        Detach(allTile);
        widgetPreview?.Dispose();
        widgetPreview = null;
        previewCanvas?.Dispose();
        previewPixels?.Dispose();
        oneTile = allTile = null;
    }

    private void ModeChecked(object sender, RoutedEventArgs args)
    {
        if (syncingWidget || IsClosed || widgetToggle?.IsOn != true) return;
        SaveWidgetChoice("widget_display", ReferenceEquals(sender, allTile?.Choice) ? "all" : "one_ring");
    }

    internal async Task<System.Text.Json.Nodes.JsonObject> CheckDiagnosticHoverAsync()
    {
        RequireFeatureDiagnostics();
        if (IsClosed || oneTile is null || previewPixels is null)
            throw new InvalidOperationException("Widget preview unavailable.");
        var tile = oneTile;
        var intervals = new List<double>();
        var timer = Stopwatch.StartNew();
        double last = 0;
        void Frame(object? sender, object args)
        {
            double now = timer.Elapsed.TotalMilliseconds;
            if (last > 0) intervals.Add(now - last);
            last = now;
        }
        async Task Settle(bool over)
        {
            last = 0;
            HoverTile(tile, over);
            while (!IsClosed && renderingPreview && timer.ElapsedMilliseconds < 3000) await Task.Delay(16);
            if (IsClosed || renderingPreview) throw new InvalidOperationException("Preview did not settle.");
        }
        CompositionTarget.Rendering += Frame;
        try
        {
            var rest = previewPixels.Bytes;
            await Settle(true);
            bool revealed = !rest.AsSpan().SequenceEqual(previewPixels.GetPixelSpan());
            await Settle(false);
            intervals.Sort();
            return new()
            {
                ["Revealed"] = revealed, ["Restored"] = rest.AsSpan().SequenceEqual(previewPixels.GetPixelSpan()),
                ["Animating"] = renderingPreview, ["AnimationsEnabled"] = animatePreview,
                ["Intervals"] = intervals.Count, ["MaxMs"] = intervals.LastOrDefault(),
                ["P95Ms"] = intervals.Count == 0 ? 0 : intervals[(intervals.Count - 1) * 95 / 100]
            };
        }
        finally
        {
            CompositionTarget.Rendering -= Frame;
            HoverTile(tile, false);
        }
    }

    internal Task SelectDiagnosticModeAsync(bool all)
    {
        RequireFeatureDiagnostics();
        var tile = all ? allTile : oneTile;
        if (IsClosed || tile is null || !tile.Choice.IsEnabled)
            throw new InvalidOperationException("Widget mode unavailable.");
        var pattern = new RadioButtonAutomationPeer(tile.Choice).GetPattern(PatternInterface.SelectionItem)
            as ISelectionItemProvider ?? throw new InvalidOperationException("Widget mode has no selection pattern.");
        pattern.Select();
        return widgetWrite;
    }
}
