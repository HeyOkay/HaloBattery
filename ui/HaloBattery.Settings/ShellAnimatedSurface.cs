using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

// One compositor subtree contains material, stroke, content and shadow. Native
// AnimateWindow clips stationary content, so it cannot implement this motion.
internal sealed partial class ShellAnimatedSurface : IDisposable
{
    internal Grid Root { get; } = new();
    private readonly Grid motionLayer = new();
    internal Thickness Padding { get; } = new(80);
    internal Grid Panel { get; } = new() { Margin = new(80) };
    internal SolidColorBrush BorderBrush { get; } = new();
    // InputSwitcher SurfaceStrokeColorDefaultBrush / FlyoutBorderThemeThickness.
    internal double BorderThickness => 1;
    internal bool FadeOnly { get; set; }
    private double scale = 1;
    private Vector3 EffectiveMotionOffset => FadeOnly ? Vector3.Zero : MotionOffset;
    private readonly Grid shadowHost = new() { IsHitTestVisible = false };
    private readonly Grid grainHost = new() { IsHitTestVisible = false };
    private ShellSurfaceGrain? grain;
    private SpriteVisual? shadowVisual;
    private DropShadow? shadow;
    private ShapeVisual? maskVisual;
    private CompositionRoundedRectangleGeometry? maskGeometry;
    private CompositionSpriteShape? maskShape;
    private CompositionColorBrush? maskInk;
    private CompositionVisualSurface? maskSurface;
    private CompositionSurfaceBrush? maskBrush;
    internal Vector3 MotionOffset { get; set; } = new(0, 36, 0);
    private readonly SystemBackdropElement backdrop;
    private readonly SurfaceMaterial material;
    private readonly Border content;
    private readonly Vector3 initialContentTranslation;
    private ThemeShadow? systemShadowProbe;
    private int shadowProbeMode = 1;
    private CancellationTokenSource? materialProbeStop;
    private Border? resourceXamlLayer;
    private ShellProbeAcrylicBrush? resourceXamlBrush;
    private double grainOpacityBeforeResourceProbe = 1;
    private bool playing, openCompleted, closeCompleted;
    internal bool AcrylicEnabled => backdrop.SystemBackdrop is SurfaceMaterial material && material.AcrylicEnabled;
    internal bool SoftEdgesEnabled => backdrop.SystemBackdrop is SurfaceMaterial { SoftEdgesEnabled: true };
    private Visual? visual;
    private CompositionScopedBatch? batch;
    private ScalarKeyFrameAnimation? opacityAnimation;
    private ScalarKeyFrameAnimation? translationAnimation;
    private string translationPath = "Translation.Y";
    private TaskCompletionSource<bool>? completion;
    private bool disposed;
    private bool showing;
    private bool lightTheme;

    internal ShellAnimatedSurface(Border content, bool light)
    {
        this.content = content;
        initialContentTranslation = content.Translation;
        lightTheme=light;
        material = new SurfaceMaterial(light);
        backdrop = new() { SystemBackdrop = material, CornerRadius = new(8) };
        content.CornerRadius = new(8);
        content.BorderBrush = BorderBrush;
        content.BorderThickness = new(BorderThickness);
        Panel.Children.Add(shadowHost);
        Panel.Children.Add(backdrop);
        Panel.Children.Add(grainHost);
        Panel.Children.Add(content);
        motionLayer.Children.Add(Panel);
        Root.Children.Add(motionLayer);
        UpdateTheme(light);
        ElementCompositionPreview.SetIsTranslationEnabled(motionLayer, true);
        Panel.Loaded += OnPanelLoaded;
        Panel.SizeChanged += OnPanelSizeChanged;
        backdrop.Loaded += OnPanelLoaded;
    }
    private void OnPanelLoaded(object sender, RoutedEventArgs args)
    {
        if (disposed) return;
        EnsureShadow();
        EnsureGrain();
        SetSoftBorders(ElementCompositionPreview.GetElementVisual(Panel));
        if (ElementCompositionPreview.GetElementChildVisual(backdrop) is { } placement) SetSoftBorders(placement);
    }
    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (disposed) return;
        EnsureShadow();
        EnsureGrain();
        ResizeShadow();
    }
    private void EnsureGrain()
    {
        if (disposed) return;
        grain ??= new ShellSurfaceGrain(grainHost);
        grain.Resize(Panel.ActualWidth, Panel.ActualHeight, scale);
    }
    internal ShellGrainDiagnostics GrainDiagnostics => grain?.Diagnostics
        ?? new(false, ShellSurfaceGrain.TilePhysicalPixels, ShellSurfaceGrain.GrainOpacity,
            "NotCreated", 0, 0, 0, scale, 256,
            "ms-appx:///Microsoft.UI.Xaml/Assets/NoiseAsset_256x256_PNG.png");
    private void EnsureShadow()
    {
        if (shadowProbeMode != 1) return; // Real ThemeShadow needs no manual mask/graph.
        EnsureManualShadow();
    }
    private void EnsureManualShadow()
    {
        if (shadowVisual is not null || disposed) return;
        var compositor = ElementCompositionPreview.GetElementVisual(shadowHost).Compositor;
        // The off-tree white rounded ShapeVisual is sampled only as an alpha
        // mask. It is never painted over the desktop Acrylic/content.
        maskGeometry = compositor.CreateRoundedRectangleGeometry();
        maskGeometry.CornerRadius = new(8, 8);
        maskInk = compositor.CreateColorBrush(Microsoft.UI.Colors.White);
        maskShape = compositor.CreateSpriteShape(maskGeometry);
        maskShape.FillBrush = maskInk;
        maskVisual = compositor.CreateShapeVisual();
        maskVisual.Shapes.Add(maskShape);
        maskSurface = compositor.CreateVisualSurface();
        maskSurface.SourceVisual = maskVisual;
        maskBrush = compositor.CreateSurfaceBrush(maskSurface);
        maskBrush.Stretch = CompositionStretch.Fill;
        shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = 28;
        shadow.Offset = new(0, 8, 0);
        shadow.Color = Windows.UI.Color.FromArgb(lightTheme ? (byte)0x4D : (byte)0x66, 0, 0, 0);
        shadow.Opacity = 1;
        shadow.Mask = maskBrush;
        shadowVisual = compositor.CreateSpriteVisual();
        shadowVisual.Shadow = shadow;
        shadowHost.Opacity = shadowProbeMode == 1 ? 1 : 0;
        ElementCompositionPreview.SetElementChildVisual(shadowHost, shadowVisual);
        ResizeShadow();
    }
    internal string ActualShadowProbeKind => shadowProbeMode switch
    {
        0 => "None", 2 => "ThemeShadow", _ => "ManualDropShadow",
    };
    internal float ShadowProbeXamlZ => content.Translation.Z;

    internal void SetSystemShadowForProbe(int mode)
    {
        if (!Root.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Change the shadow probe on the surface UI thread.");
        ObjectDisposedException.ThrowIf(disposed, this);
        if (mode is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(mode));
        shadowProbeMode = mode;
        if(mode==1)EnsureManualShadow();
        content.Shadow = null;
        content.Translation = mode == 2
            ? new(initialContentTranslation.X, initialContentTranslation.Y, 36)
            : initialContentTranslation;
        if (mode == 2)
        {
            systemShadowProbe ??= new ThemeShadow();
            content.Shadow = systemShadowProbe;
        }
        // Preserve the original manual graph for exact restoration. Its host
        // contributes no pixels in None/ThemeShadow modes and owns no input.
        shadowHost.Opacity = mode == 1 ? 1 : 0;
    }

    internal string ActualMaterialProbeKind => resourceXamlLayer is null ? "DesktopController" : "BuiltInXamlBaseAcrylic";
    internal string? ActualMaterialProbeGraphType => resourceXamlBrush?.NativeGraph?.GetType().FullName;
    internal bool ResourceXamlProbeConnected => resourceXamlBrush?.ConnectedObserved == true;

    internal void SetXamlResourceMaterialForProbe(bool enabled)
    {
        if (!Root.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Change the XAML material probe on the surface UI thread.");
        ObjectDisposedException.ThrowIf(disposed, this);
        if (enabled == (resourceXamlLayer is not null)) return;
        if (!enabled) { RemoveXamlResourceMaterialForProbe(true); return; }
        var brush = ShellBuiltInAcrylicProbe.CreateBaseBrush(lightTheme);
        var layer = new Border
        {
            CornerRadius = new(8), IsHitTestVisible = false, Background = brush,
            RequestedTheme = lightTheme ? ElementTheme.Light : ElementTheme.Dark,
        };
        grainOpacityBeforeResourceProbe = grainHost.Opacity;
        try
        {
            material.SuspendForProbe(true);
            resourceXamlBrush = brush;
            resourceXamlLayer = layer;
            Panel.Children.Insert(Panel.Children.IndexOf(grainHost), layer);
            grainHost.Opacity = 0; // The built-in Acrylic graph already contains its noise.
        }
        catch
        {
            layer.Background = null;
            Panel.Children.Remove(layer);
            resourceXamlBrush = null; resourceXamlLayer = null;
            grainHost.Opacity = grainOpacityBeforeResourceProbe;
            material.SuspendForProbe(false);
            throw;
        }
    }

    private void RemoveXamlResourceMaterialForProbe(bool restoreTarget)
    {
        if (resourceXamlLayer is not {} layer) return;
        // Restore first so a rejected reattach leaves the probe layer intact for retry.
        // Both changes finish on this UI turn before the next compositor frame.
        if (restoreTarget) material.SuspendForProbe(false);
        layer.Background = null;
        Panel.Children.Remove(layer);
        resourceXamlLayer = null; resourceXamlBrush = null;
        grainHost.Opacity = grainOpacityBeforeResourceProbe;
    }
    internal async Task<ShellMaterialProbeResult> ProbeSystemMaterialAsync()
    {
        if (!Root.DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("Probe the material on the surface UI thread.");
        ObjectDisposedException.ThrowIf(disposed, this);
        if (materialProbeStop is not null)
            throw new InvalidOperationException("A material capability probe is already pending.");
        using var stop = new CancellationTokenSource();
        materialProbeStop = stop;
        try { return await ShellBuiltInAcrylicProbe.RunAsync(Root, lightTheme, stop.Token); }
        finally { if (ReferenceEquals(materialProbeStop, stop)) materialProbeStop = null; }
    }
    private void ResizeShadow()
    {
        if (shadowVisual is null || maskVisual is null || maskGeometry is null || maskSurface is null) return;
        var size = new Vector2((float)Math.Max(0, Panel.ActualWidth), (float)Math.Max(0, Panel.ActualHeight));
        shadowVisual.Size = maskVisual.Size = maskSurface.SourceSize = maskGeometry.Size = size;
    }
    internal void SetScale(double value)
    {
        scale = double.IsFinite(value) && value is >= .5 and <= 8 ? value : 1;
        content.BorderThickness = new(BorderThickness);
        grain?.Resize(Panel.ActualWidth, Panel.ActualHeight, scale);
    }
    private static void SetSoftBorders(Visual current)
    {
        current.BorderMode = CompositionBorderMode.Soft;
        if (current is ContainerVisual container)
            foreach (var child in container.Children) SetSoftBorders(child);
    }
    internal void UpdateTheme(bool light)
    {
        if(lightTheme!=light) { lightTheme=light;material.UpdateTheme(light); }
        BorderBrush.Color = Windows.UI.Color.FromArgb(0x66, 0x75, 0x75, 0x75);
        if (shadow is not null) shadow.Color = Windows.UI.Color.FromArgb(light ? (byte)0x4D : (byte)0x66, 0, 0, 0);
        Root.RequestedTheme = light ? ElementTheme.Light : ElementTheme.Dark;
        if (resourceXamlBrush is not null) ShellBuiltInAcrylicProbe.ApplyBaseTheme(resourceXamlBrush, light);
        if (resourceXamlLayer is not null) resourceXamlLayer.RequestedTheme = Root.RequestedTheme;
    }
    private Visual GetVisual() => visual ??= ElementCompositionPreview.GetElementVisual(motionLayer);
    internal void PrepareShow()
    {
        if (disposed) return;
        Cancel(); openCompleted = false; closeCompleted = false;
        var current = GetVisual();
        current.Properties.InsertVector3("Translation", EffectiveMotionOffset);
        current.Opacity = 0;
    }
    internal Task<bool> AnimateAsync(bool show, bool animationsEnabled)
    {
        if (disposed) return Task.FromResult(false);
        var current = GetVisual();
        showing = show;
        playing = animationsEnabled;
        if (show) openCompleted = false; else closeCompleted = false;
        // Replacing an animation samples its current presentation value via
        // this.StartingValue. Detach the old batch without snapping its visuals.
        CancelCore(false);
        if (!animationsEnabled)
        {
            SetFinal(show);
            if (show) openCompleted = true; else closeCompleted = true;
            return Task.FromResult(true);
        }
        var compositor = current.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(show ? new(0, 0) : new(1, 0), show ? new(0, 1) : new(1, 1));
        var effectiveOffset = EffectiveMotionOffset;
        bool horizontal = effectiveOffset.X != 0;
        translationPath = horizontal ? "Translation.X" : "Translation.Y";
        translationAnimation = compositor.CreateScalarKeyFrameAnimation();
        translationAnimation.Duration = TimeSpan.FromMilliseconds(show ? ReferenceCardAnimation.OpenDurationMs : ReferenceCardAnimation.CloseDurationMs);
        translationAnimation.InsertExpressionKeyFrame(0, "this.StartingValue");
        translationAnimation.InsertKeyFrame(1, show ? 0 : horizontal ? effectiveOffset.X : effectiveOffset.Y, easing);
        opacityAnimation = compositor.CreateScalarKeyFrameAnimation();
        opacityAnimation.Duration = translationAnimation.Duration;
        opacityAnimation.InsertExpressionKeyFrame(0, "this.StartingValue");
        opacityAnimation.InsertKeyFrame(1, show ? 1 : 0, easing);
        easing.Dispose();
        completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = completion.Task;
        batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        showing = show;
        batch.Completed += OnBatchCompleted;
        try
        {
            current.StartAnimation(translationPath, translationAnimation);
            current.StartAnimation("Opacity", opacityAnimation);
            batch.End();
        }
        catch { Cancel(); throw; }
        return task;
    }
    private void OnBatchCompleted(object sender, CompositionBatchCompletedEventArgs args)
    {
        if (!ReferenceEquals(sender, batch)) return;
        var done = completion; completion = null;
        try
        {
            SetFinal(showing); playing = false;
            if (showing) openCompleted = true; else closeCompleted = true;
        }
        finally { ReleaseBatch(); done?.TrySetResult(true); }
    }
    private void ReleaseBatch()
    {
        if (batch is not null) { batch.Completed -= OnBatchCompleted; batch.Dispose(); batch = null; }
        translationAnimation?.Dispose(); translationAnimation = null;
        opacityAnimation?.Dispose(); opacityAnimation = null;
    }
    private void SetFinal(bool show)
    {
        var current = GetVisual(); current.StopAnimation(translationPath); current.StopAnimation("Opacity");
        current.Properties.InsertVector3("Translation", show ? Vector3.Zero : EffectiveMotionOffset);
        current.Opacity = show ? 1 : 0;
    }
    private void CancelCore(bool stop)
    {
        var old = completion; completion = null;
        try
        {
            ReleaseBatch();
            if (stop && visual is not null) { visual.StopAnimation(translationPath); visual.StopAnimation("Opacity"); }
        }
        catch (Exception error) when (error is COMException or ObjectDisposedException)
        { System.Diagnostics.Debug.WriteLine(error); }
        finally { old?.TrySetResult(false); }
    }
    internal void Cancel() { playing = false; CancelCore(true); }
    internal DayEntryDiagnostics Diagnostics => new(ReferenceEquals(backdrop.Parent, Panel) && ReferenceEquals(content.Parent, Panel)
        && ReferenceEquals(Panel.Parent, motionLayer) && ReferenceEquals(motionLayer.Parent, Root), false, playing, openCompleted,
        ReferenceCardAnimation.OpenDurationMs, Math.Abs(EffectiveMotionOffset.X != 0 ? EffectiveMotionOffset.X : EffectiveMotionOffset.Y), 0,
        0, 0, 0, 0, material.ConnectionCount, material.ThemeUpdateCount,
        closeCompleted, ReferenceCardAnimation.CloseDurationMs, GetVisual().Opacity,
        MotionOffset.X, MotionOffset.Y, showing);
    internal ShellMaterialDiagnostics MaterialDiagnostics => material.Diagnostics;
    internal ShellDropShadowDiagnostics ShadowDiagnostics => shadowProbeMode==2 ? new(ReferenceEquals(content.Shadow,systemShadowProbe)&&content.Translation.Z==36,0,0,0,36,"ThemeShadow",1,8,Panel.ActualWidth,Panel.ActualHeight) : new(
        shadowProbeMode == 1 && shadowHost.Opacity > 0 && shadowVisual is not null && shadow is not null && ReferenceEquals(shadowVisual.Shadow, shadow)
            && ReferenceEquals(ElementCompositionPreview.GetElementChildVisual(shadowHost), shadowVisual)
            && ReferenceEquals(shadow.Mask, maskBrush) && maskSurface?.SourceVisual is not null
            && ReferenceEquals(shadowHost.Parent, Panel)
            && shadowVisual.Size.X > 0 && shadowVisual.Size.Y > 0,
        shadow?.BlurRadius ?? 0, shadow?.Offset.X ?? 0, shadow?.Offset.Y ?? 0, shadow?.Offset.Z ?? 0,
        shadow?.Color.ToString() ?? "", shadow?.Opacity ?? 0, maskGeometry?.CornerRadius.X ?? 0,
        shadowVisual?.Size.X ?? 0, shadowVisual?.Size.Y ?? 0);
    internal ShellSurfaceDiagnostics SurfaceDiagnostics => new(content.CornerRadius.TopLeft, BorderBrush.Color.ToString(),
        BorderThickness, content.BorderThickness.Left * scale, Padding, FadeOnly, MaterialDiagnostics, ShadowDiagnostics) { Grain=GrainDiagnostics, WorkAreaClip=WorkAreaClipForSmoke,NativeViewportApplied=nativeViewportApplied };
    internal void ResetHidden()
    { if (disposed) return; Cancel(); SetFinal(false); }
    // Framework PrepareToClose must run before the focused tree is detached.
    // This second stage touches only our saved elements, never a closed Window.
    internal void ReleaseClosedTree()
    {
        Panel.Children.Clear(); motionLayer.Children.Clear(); Root.Children.Clear(); Root.Clip = null;
    }
    internal void RetireOwnedBackdropBeforeWindowClose() => DisposeCore(false);
    public void Dispose() => DisposeCore(true);
    private void DisposeCore(bool detachTree)
    {
        if (disposed) return;
        Cancel(); disposed = true; materialProbeStop?.Cancel();
        RemoveXamlResourceMaterialForProbe(false);
        content.Shadow = null; content.Translation = initialContentTranslation; systemShadowProbe = null;
        material.Retire(); backdrop.SystemBackdrop = null;
        Panel.Loaded -= OnPanelLoaded;
        Panel.SizeChanged -= OnPanelSizeChanged;
        backdrop.Loaded -= OnPanelLoaded;
        grain?.Dispose(); grain = null;
        ElementCompositionPreview.SetElementChildVisual(shadowHost, null);
        if (shadowVisual is not null) shadowVisual.Shadow = null;
        if (shadow is not null) shadow.Mask = null;
        if (maskBrush is not null) maskBrush.Surface = null;
        if (maskSurface is not null) maskSurface.SourceVisual = null;
        if (maskVisual is not null) maskVisual.Shapes.Clear();
        if (maskShape is not null) maskShape.FillBrush = null;
        shadowVisual?.Dispose(); shadowVisual = null;
        shadow?.Dispose(); shadow = null;
        maskBrush?.Dispose(); maskBrush = null;
        maskSurface?.Dispose(); maskSurface = null;
        maskVisual?.Dispose(); maskVisual = null;
        maskShape?.Dispose(); maskShape = null;
        maskGeometry?.Dispose(); maskGeometry = null;
        maskInk?.Dispose(); maskInk = null;
        // Window.Close prepares its ContentRoot before detaching focused controls.
        // Card retirement must leave that tree intact until framework shutdown.
        if (detachTree) { Panel.Children.Clear(); motionLayer.Children.Clear(); Root.Children.Clear(); Root.Clip=null; }
        visual = null;
    }
}
