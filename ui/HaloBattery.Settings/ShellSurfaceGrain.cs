using System.Numerics;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Content;
using Microsoft.UI.Xaml;
using DisplayInformation = Microsoft.Graphics.Display.DisplayInformation;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

internal sealed record ShellGrainDiagnostics(bool Active, int TilePhysicalPixels, double Opacity,
    string LoadStatus, int TileCount, int DecodedWidth, int DecodedHeight,
    double Scale, int MaximumTiles, string AssetUri)
{
    public string AdvancedColorMode { get; init; } = "Unknown";
    public string AdvancedColorSource { get; init; } = "NotCreated";
    public int AdvancedColorError { get; init; }
    public long AdvancedColorMonitor { get; init; }
}

/// <summary>Static, fine SDK Acrylic texture. Owned by one shell surface on its UI
/// thread; the compositor repeats the same small texture through reusable tiles.
/// No CPU paint loop, random clock, per-frame allocations or theme reloads.</summary>
internal sealed partial class ShellSurfaceGrain : IDisposable
{
    internal const int TilePhysicalPixels = 256;
    // The native XAML Acrylic graph uses this exact noise opacity.
    internal const double GrainOpacity = .02;
    private const int MaximumTiles = 256;
    private const string AssetUri = "ms-appx:///Microsoft.UI.Xaml/Assets/NoiseAsset_256x256_PNG.png";
    private readonly Grid host;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private readonly ContainerVisual container;
    private readonly CompositionRoundedRectangleGeometry geometry;
    private readonly CompositionGeometricClip clip;
    private readonly List<SpriteVisual> tiles = [];
    private LoadedImageSurface? image;
    private CompositionSurfaceBrush? brush;
    private string loadStatus = "Loading";
    private int decodedWidth, decodedHeight;
    private double width, height, scale = 1;
    private bool loaded, disposed, tileLimitExceeded;
    private float effectiveOpacity;
    private AdvancedColorState colorState = AdvancedColorState.Unknown("NotObserved");
    private AdvancedColorRefresh? colorRefresh;
    private DisplayInformation? displayInformation;
    private ContentIslandEnvironment? colorEnvironment;
    private nint colorWindow;

    internal ShellSurfaceGrain(Grid host)
    {
        this.host = host;
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        container = compositor.CreateContainerVisual();
        // Keep the opaque texture unchanged. Opacity stays a float scene property
        // on each SpriteVisual, not alpha baked into an 8-bit premultiplied PNG.
        container.Opacity = 1;
        effectiveOpacity = (float)colorState.NoiseOpacity(GrainOpacity, host.ActualTheme == ElementTheme.Light);
        geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.CornerRadius = new(8, 8);
        clip = compositor.CreateGeometricClip(geometry);
        container.Clip = clip; // Clip grain only; the neighbouring DropShadow is untouched.
        ElementCompositionPreview.SetElementChildVisual(host, container);
        host.Loaded += OnColorHostLoaded;
        host.ActualThemeChanged += OnGrainThemeChanged;
        ObserveColor();
        try
        {
            // This is the existing WinUI runtime asset copied by the SDK, not a
            // repository copy or a new dependency. Its native PNG is256x256.
            image = LoadedImageSurface.StartLoadFromUri(new Uri(AssetUri));
            image.LoadCompleted += OnImageLoaded;
            brush = compositor.CreateSurfaceBrush(image);
            brush.Stretch = CompositionStretch.Fill;
            brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.NearestNeighbor;
        }
        catch (Exception error)
        {
            loadStatus = "LoadFailed: " + error.Message;
            UiEventLog.Write("Shell SDK grain unavailable: " + loadStatus);
        }
    }

    // Existing App SDK event source is UI-owned. CCD detection itself stays in
    // the WinUI-free Tray library and runs outside the opening/click path.
    private void OnColorHostLoaded(object sender, RoutedEventArgs args) => ObserveColor();
    private void DispatchColor(Action action)
    {
        if (disposed) return;
        if (host.DispatcherQueue.HasThreadAccess) action();
        else host.DispatcherQueue.TryEnqueue(() => { if (!disposed) action(); });
    }
    private void ObserveColor()
    {
        VerifyThread();
        if (disposed || colorRefresh is not null || host.XamlRoot?.ContentIslandEnvironment is not { } environment) return;
        colorWindow = Microsoft.UI.Win32Interop.GetWindowFromWindowId(environment.AppWindowId);
        if (colorWindow == 0) return;
        colorEnvironment = environment;
        colorRefresh = new AdvancedColorRefresh(() => AdvancedColorMonitor.ReadWindow(colorWindow), DispatchColor, ApplyColor);
        environment.StateChanged += OnColorEnvironmentChanged;
        environment.SettingChanged += OnColorSettingChanged;
        try
        {
            // No new package, hidden HWND, polling timer or display-setting write.
            displayInformation = DisplayInformation.CreateForWindowId(environment.AppWindowId);
            displayInformation.AdvancedColorInfoChanged += OnAdvancedColorChanged;
            displayInformation.ColorProfileChanged += OnAdvancedColorChanged;
            colorRefresh.Request();
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or PlatformNotSupportedException or InvalidOperationException)
        {
            ApplyColor(AdvancedColorState.Unknown("DisplayNotificationsUnavailable", 50));
            UiEventLog.Write("Shell grain color notifications unavailable: " + error.Message);
        }
    }
    private void OnAdvancedColorChanged(DisplayInformation sender, object args) => DispatchColor(() => colorRefresh?.Request());
    private void OnColorSettingChanged(ContentIslandEnvironment sender, ContentEnvironmentSettingChangedEventArgs args) =>
        DispatchColor(() => { if (displayInformation is not null) colorRefresh?.Request(); });
    private void OnColorEnvironmentChanged(ContentIslandEnvironment sender, ContentEnvironmentStateChangedEventArgs args) => DispatchColor(() =>
    {
        if (args.DidAppWindowIdChange) { ReleaseColor(); ObserveColor(); }
        else if (args.DidDisplayIdChange && displayInformation is not null) colorRefresh?.Request();
    });
    private void ApplyColor(AdvancedColorState state)
    {
        VerifyThread();
        if (disposed) return;
        bool changed = colorState != state;
        colorState = state;
        ApplyOpacity(changed);
    }
    private void OnGrainThemeChanged(FrameworkElement sender, object args) => DispatchColor(() => ApplyOpacity(true));
    private void ApplyOpacity(bool report)
    {
        VerifyThread();
        if (disposed) return;
        bool light = host.ActualTheme == ElementTheme.Light;
        effectiveOpacity = (float)colorState.NoiseOpacity(GrainOpacity, light);
        foreach (var tile in tiles) tile.Opacity = effectiveOpacity;
        if (report) UiEventLog.Write($"Shell grain own-opacity={effectiveOpacity} color={colorState.Mode} theme={(light ? "Light" : "Dark")} source={colorState.Source} error={colorState.Error}");
    }
    private void ReleaseColor()
    {
        VerifyThread();
        colorRefresh?.Dispose(); colorRefresh = null;
        if (colorEnvironment is not null)
        {
            colorEnvironment.StateChanged -= OnColorEnvironmentChanged;
            colorEnvironment.SettingChanged -= OnColorSettingChanged;
            colorEnvironment = null;
        }
        if (displayInformation is { } information)
        {
            displayInformation = null;
            try
            {
                information.AdvancedColorInfoChanged -= OnAdvancedColorChanged;
                information.ColorProfileChanged -= OnAdvancedColorChanged;
            }
            catch (System.Runtime.InteropServices.COMException error) { UiEventLog.Write("Shell grain color unsubscribe: " + error.Message); }
            finally
            {
                try { information.Dispose(); }
                catch (System.Runtime.InteropServices.COMException error) { UiEventLog.Write("Shell grain color close: " + error.Message); }
            }
        }
        colorWindow = 0;
    }

    private void OnImageLoaded(LoadedImageSurface sender, LoadedImageSourceLoadCompletedEventArgs args)
    {
        if (disposed) return;
        if (!host.DispatcherQueue.HasThreadAccess)
        {
            host.DispatcherQueue.TryEnqueue(() => OnImageLoaded(sender, args));
            return;
        }
        VerifyThread();
        loaded = args.Status == LoadedImageSourceLoadStatus.Success;
        loadStatus = args.Status.ToString();
        if (loaded)
        {
            decodedWidth = (int)Math.Round(sender.DecodedPhysicalSize.Width);
            decodedHeight = (int)Math.Round(sender.DecodedPhysicalSize.Height);
            if (decodedWidth != TilePhysicalPixels || decodedHeight != TilePhysicalPixels)
            {
                // Never silently stretch a DPI-selected or unexpectedly resized
                // asset into larger grit. Report the actual decoder result to QA.
                loaded = false;
                loadStatus = $"UnexpectedDecodedSize:{decodedWidth}x{decodedHeight}";
            }
        }
        UiEventLog.Write($"Shell SDK grain load={loadStatus} physical={decodedWidth}x{decodedHeight} opacity={effectiveOpacity} color={colorState.Mode}");
        Resize(width, height, scale);
    }

    internal void Resize(double width, double height, double scale)
    {
        VerifyThread();
        if (disposed) return;
        ObserveColor();
        this.width = double.IsFinite(width) ? Math.Max(0, width) : 0;
        this.height = double.IsFinite(height) ? Math.Max(0, height) : 0;
        this.scale = double.IsFinite(scale) && scale is >= .5 and <= 8 ? scale : 1;
        geometry.Size = container.Size = new((float)this.width, (float)this.height);
        double columns = Math.Ceiling(this.width * this.scale / TilePhysicalPixels);
        double rows = Math.Ceiling(this.height * this.scale / TilePhysicalPixels);
        tileLimitExceeded = columns > MaximumTiles || rows > MaximumTiles || columns * rows > MaximumTiles;
        int count = loaded && brush is not null && !tileLimitExceeded ? (int)(columns * rows) : 0;
        while (tiles.Count > count)
        {
            var tile = tiles[^1];
            container.Children.Remove(tile);
            tile.Brush = null;
            tile.Dispose();
            tiles.RemoveAt(tiles.Count - 1);
        }
        while (tiles.Count < count)
        {
            var tile = container.Compositor.CreateSpriteVisual();
            tile.Brush = brush;
            tile.Opacity = effectiveOpacity;
            container.Children.InsertAtTop(tile);
            tiles.Add(tile);
        }
        if (count == 0) return;
        int cols = (int)columns;
        float tileDip = (float)(TilePhysicalPixels / this.scale);
        for (int i = 0; i < tiles.Count; i++)
        {
            // Every full tile maps256 source pixels onto256 physical destination
            // pixels. Partial edge tiles are clipped rather than stretched.
            tiles[i].Size = new(tileDip, tileDip);
            tiles[i].Offset = new((i % cols) * tileDip, (i / cols) * tileDip, 0);
        }
    }

    internal ShellGrainDiagnostics Diagnostics => new(!disposed && loaded && !tileLimitExceeded && tiles.Count > 0 && effectiveOpacity > 0,
        TilePhysicalPixels, tiles.Count > 0 ? tiles[0].Opacity : effectiveOpacity, loadStatus, tiles.Count, decodedWidth, decodedHeight, scale,
        MaximumTiles, AssetUri) { AdvancedColorMode = colorState.Mode.ToString(), AdvancedColorSource = colorState.Source,
            AdvancedColorError = colorState.Error, AdvancedColorMonitor = colorState.Monitor.ToInt64() };

    private void VerifyThread()
    {
        if (Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Shell grain belongs to the surface UI thread.");
    }

    public void Dispose()
    {
        VerifyThread();
        if (disposed) return;
        disposed = true;
        host.Loaded -= OnColorHostLoaded;
        host.ActualThemeChanged -= OnGrainThemeChanged;
        ReleaseColor();
        if (image is not null) image.LoadCompleted -= OnImageLoaded;
        ElementCompositionPreview.SetElementChildVisual(host, null);
        container.Children.RemoveAll();
        foreach (var tile in tiles) { tile.Brush = null; tile.Dispose(); }
        tiles.Clear();
        container.Clip = null;
        if (brush is not null) brush.Surface = null;
        brush?.Dispose(); brush = null;
        image?.Dispose(); image = null;
        clip.Dispose(); geometry.Dispose(); container.Dispose();
    }
}
