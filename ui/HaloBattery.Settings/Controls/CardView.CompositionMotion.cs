using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace HaloBattery.Settings.Controls;

internal sealed partial class CardView
{
    private CompositionMotion? compositionMotion;
    private Grid? compositionFrameHost;

    private void ToggleCompositionMotion()
    {
        LastCompositionMotionError = "";
        var opening = !expanded;
        var from = RevealedBodyHeight;
        var angle = compositionMotion?.CurrentAngle ?? chevronTurn.Angle;
        StopAnimation(settleComposition: false);
        expanded = opening;
        UpdateChevronName();
        if (FullHeight <= 0 && divider.Width > 0)
            divider.Measure(new Size(divider.Width, double.PositiveInfinity));
        MotionBodyHeight = VisibleBodyHeight(FullHeight);
        from = Math.Clamp(from, 0, MotionBodyHeight);
        if (!ui.AnimationsEnabled || !IsLoaded || ActualWidth <= 2 || head.ActualHeight <= 0 || FullHeight <= 0)
        {
            ApplyExpandedState();
            return;
        }
        try
        {
            compositionFrameHost ??= new Grid { IsHitTestVisible = false };
            var layers = (Grid)Content;
            if (!layers.Children.Contains(compositionFrameHost)) layers.Children.Insert(0, compositionFrameHost);
            var motion = new CompositionMotion(this, layers, compositionFrameHost, from,
                opening ? MotionBodyHeight : 0, angle, opening ? 180 : 0);
            compositionMotion = motion;
            // The complete rows are laid out once. Only the independent visual
            // clip, rounded frame and chevron change during the following 300 ms.
            // A temporary sibling shield blocks input while the compositor clip
            // moves. The rows retain their native styling and live spotlight;
            // input resumes when the native endpoint has been committed.
            bodyHost.IsHitTestVisible = opening;
            head.CornerRadius = new CornerRadius(19, 19, 0, 0);
            SetBodyHeight(FullHeight);
            motion.Start();
        }
        catch (Exception error) when (CompositionMotion.OptionalFailure(error))
        {
            LastCompositionMotionError = error.GetType().Name + ": " + error.Message;
            Debug.WriteLine("Provider expander composition unavailable: " + error);
            StopCompositionMotion(settle: false);
            ApplyExpandedState();
        }
    }

    private void StopCompositionMotion(bool settle)
    {
        if (compositionMotion is not { } motion) return;
        compositionMotion = null;
        var angle = motion.CurrentAngle;
        motion.Dispose();
        chevronTurn.Angle = angle;
        if (settle) ApplyExpandedState();
    }

    private void CompleteCompositionMotion(CompositionMotion motion)
    {
        // A cancelled batch can already have queued completion on the dispatcher.
        if (!ReferenceEquals(compositionMotion, motion)) return;
        StopCompositionMotion(settle: true);
        ui.InvalidateCardSpotlightGeometry();
    }

    // Resources are owned only for one motion and are released on completion,
    // reversal, resize or Unloaded. No Rendering handler or per-frame allocation.
    private sealed partial class CompositionMotion : IDisposable
    {
        private readonly CardView owner;
        private readonly Grid host, layers;
        private readonly List<CompositionObject> resources = new();
        private readonly List<CompositionObject> borderResources = new();
        private readonly double from, to, angleFrom, angleTo, headerHeight;
        private readonly Brush? savedBackground, savedGlow;
        private Brush? savedBorder;
        private readonly Visual rootVisual;
        private readonly CompositionClip? savedClip;
        private readonly string clipTag = "HaloBattery.ProviderExpander." + Guid.NewGuid().ToString("N");
        private RectangleClip? revealClip;
        private CompositionRoundedRectangleGeometry? geometry;
        private CompositionSpriteShape? borderShape;
        private CompositionRadialGradientBrush? spotlight;
        private ShapeVisual? surface;
        private Grid? inputShield;
        private Visual? glyphVisual;
        private float savedGlyphRotation;
        private Vector3 savedGlyphCenter, savedGlyphAxis;
        private CompositionScopedBatch? batch;
        private TypedEventHandler<object, CompositionBatchCompletedEventArgs>? completed;
        private long started;
        private bool disposed;

        internal double CurrentBodyHeight => ExpanderMotion.Interpolate(from, to, ElapsedMilliseconds);
        internal double CurrentAngle => ExpanderMotion.Interpolate(angleFrom, angleTo, ElapsedMilliseconds);
        private double ElapsedMilliseconds => started == 0 ? 0 : Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        internal CompositionMotion(CardView owner, Grid layers, Grid host, double from, double to, double angleFrom, double angleTo)
        {
            this.owner = owner; this.host = host; this.layers = layers;
            this.from = from; this.to = to; this.angleFrom = angleFrom; this.angleTo = angleTo;
            headerHeight = owner.head.ActualHeight + owner.frame.BorderThickness.Top + owner.frame.BorderThickness.Bottom;
            savedBackground = owner.frame.Background;
            savedBorder = owner.frame.BorderBrush;
            savedGlow = owner.glow.BorderBrush;
            rootVisual = ElementCompositionPreview.GetElementVisual(layers);
            savedClip = rootVisual.Clip;
            try
            {
                var compositor = rootVisual.Compositor;
                // Do not temporarily replace a clip owned by another effect.
                if (savedClip is not null) throw new InvalidOperationException("Card visual already has an owned clip.");
                revealClip = Own(compositor.CreateRectangleClip());
                revealClip.Comment = clipTag;
                revealClip.Left = 0; revealClip.Top = 0; revealClip.Right = (float)owner.ActualWidth;
                revealClip.Bottom = (float)(headerHeight + from);
                revealClip.TopLeftRadius = revealClip.TopRightRadius = new Vector2(20);
                revealClip.BottomLeftRadius = revealClip.BottomRightRadius = new Vector2(20);
                geometry = Own(compositor.CreateRoundedRectangleGeometry());
                geometry.Offset = new Vector2(.5f);
                geometry.Size = new Vector2((float)owner.ActualWidth - 1, (float)(headerHeight + from) - 1);
                geometry.CornerRadius = new Vector2(19.5f);
                borderShape = Own(compositor.CreateSpriteShape(geometry));
                borderShape.FillBrush = CopyBrush(savedBackground, resources);
                borderShape.StrokeThickness = 1;
                borderShape.StrokeBrush = CopyBrush(savedBorder, borderResources);
                spotlight = Own(compositor.CreateRadialGradientBrush());
                spotlight.MappingMode = CompositionMappingMode.Absolute;
                spotlight.ExtendMode = CompositionGradientExtendMode.Clamp;
                spotlight.EllipseRadius = new Vector2((float)owner.spot.RadiusX, (float)owner.spot.RadiusY);
                spotlight.GradientOriginOffset = Vector2.Zero;
                foreach (var stop in owner.spot.GradientStops)
                    spotlight.ColorStops.Add(Own(compositor.CreateColorGradientStop((float)stop.Offset, MultiplyOpacity(stop.Color, owner.spot.Opacity))));
                SetSpotlight(owner.spot.Center);
                var glowShape = Own(compositor.CreateSpriteShape(geometry));
                glowShape.StrokeThickness = 1; glowShape.StrokeBrush = spotlight;
                surface = Own(compositor.CreateShapeVisual());
                surface.Size = new Vector2((float)owner.ActualWidth, (float)(headerHeight + owner.FullHeight));
                surface.Shapes.Add(borderShape); surface.Shapes.Add(glowShape);
                if (owner.chevron?.Content is FrameworkElement glyph)
                {
                    glyphVisual = ElementCompositionPreview.GetElementVisual(glyph);
                    savedGlyphRotation = glyphVisual.RotationAngleInDegrees;
                    savedGlyphCenter = glyphVisual.CenterPoint;
                    savedGlyphAxis = glyphVisual.RotationAxis;
                    glyphVisual.CenterPoint = new Vector3((float)glyph.ActualWidth / 2, (float)glyph.ActualHeight / 2, 0);
                    glyphVisual.RotationAxis = Vector3.UnitZ;
                    // RenderTransform remains the captured native base angle.
                    // Composition owns only a temporary delta around that base.
                    owner.chevronTurn.Angle = angleFrom;
                    glyphVisual.RotationAngleInDegrees = savedGlyphRotation;
                }
                rootVisual.Clip = revealClip;
                ElementCompositionPreview.SetElementChildVisual(host, surface);
                owner.frame.Background = null; owner.frame.BorderBrush = null; owner.glow.BorderBrush = null;
                // Visual.Clip is not a native XAML layout/hit-test clip. Do not
                // let the full layout extent expose still-hidden row controls.
                // This transparent sibling leaves row reveal eligibility intact.
                inputShield = new Grid
                {
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    Margin = new Thickness(1, headerHeight - 1, 1, 1)
                };
                layers.Children.Add(inputShield);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Start()
        {
            var compositor = rootVisual.Compositor;
            using var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(1f / 3, 0), new Vector2(2f / 3, 1));
            using var height = compositor.CreateScalarKeyFrameAnimation();
            height.Duration = TimeSpan.FromMilliseconds(ExpanderMotion.DurationMilliseconds);
            height.InsertKeyFrame(0, (float)(headerHeight + from));
            height.InsertKeyFrame(1, (float)(headerHeight + to), easing);
            using var size = compositor.CreateVector2KeyFrameAnimation();
            size.Duration = height.Duration;
            size.InsertKeyFrame(0, new Vector2((float)owner.ActualWidth - 1, (float)(headerHeight + from) - 1));
            size.InsertKeyFrame(1, new Vector2((float)owner.ActualWidth - 1, (float)(headerHeight + to) - 1), easing);
            using var turn = compositor.CreateScalarKeyFrameAnimation();
            turn.Duration = height.Duration;
            turn.InsertKeyFrame(0, savedGlyphRotation);
            turn.InsertKeyFrame(1, savedGlyphRotation + (float)(angleTo - angleFrom), easing);
            batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            completed = (_, _) => owner.DispatcherQueue.TryEnqueue(() => owner.CompleteCompositionMotion(this));
            batch.Completed += completed;
            started = Stopwatch.GetTimestamp();
            revealClip!.StartAnimation("Bottom", height);
            geometry!.StartAnimation("Size", size);
            glyphVisual?.StartAnimation("RotationAngleInDegrees", turn);
            batch.End();
        }

        internal void SetSpotlight(Point point)
        {
            if (spotlight is not null) spotlight.EllipseCenter = new Vector2((float)point.X, (float)point.Y);
        }

        internal void SetBorderBrush(Brush brush)
        {
            if (disposed || borderShape is null) return;
            borderShape.StrokeBrush = null;
            DisposeAll(borderResources);
            savedBorder = brush;
            borderShape.StrokeBrush = CopyBrush(brush, borderResources);
        }

        private T Own<T>(T value) where T : CompositionObject { resources.Add(value); return value; }

        private CompositionBrush CopyBrush(Brush? brush, List<CompositionObject> owned)
        {
            var compositor = rootVisual.Compositor;
            if (brush is SolidColorBrush solid)
            {
                var color = compositor.CreateColorBrush(MultiplyOpacity(solid.Color, solid.Opacity));
                owned.Add(color); return color;
            }
            if (brush is LinearGradientBrush linear)
            {
                var gradient = compositor.CreateLinearGradientBrush();
                owned.Add(gradient);
                gradient.StartPoint = new Vector2((float)linear.StartPoint.X, (float)linear.StartPoint.Y);
                gradient.EndPoint = new Vector2((float)linear.EndPoint.X, (float)linear.EndPoint.Y);
                gradient.MappingMode = linear.MappingMode == BrushMappingMode.Absolute ? CompositionMappingMode.Absolute : CompositionMappingMode.Relative;
                gradient.ExtendMode = CompositionGradientExtendMode.Clamp;
                foreach (var stop in linear.GradientStops)
                {
                    var copy = compositor.CreateColorGradientStop((float)stop.Offset, MultiplyOpacity(stop.Color, linear.Opacity));
                    owned.Add(copy); gradient.ColorStops.Add(copy);
                }
                return gradient;
            }
            throw new NotSupportedException("Provider frame requires its existing solid/linear brush.");
        }

        private static Color MultiplyOpacity(Color color, double opacity)
        {
            color.A = (byte)Math.Clamp(Math.Round(color.A * opacity), 0, 255);
            return color;
        }

        internal static bool OptionalFailure(Exception error) => error is COMException or InvalidOperationException or
            ArgumentException or NotSupportedException or NotImplementedException or InvalidCastException or TypeLoadException;

        private static void Safely(Action action)
        {
            try { action(); }
            catch (Exception error) when (OptionalFailure(error)) { Debug.WriteLine(error); }
        }

        private static void DisposeAll(List<CompositionObject> objects)
        {
            for (var index = objects.Count - 1; index >= 0; index--) Safely(objects[index].Dispose);
            objects.Clear();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (batch is not null)
            {
                if (completed is not null) Safely(() => batch.Completed -= completed);
                Safely(batch.Dispose); batch = null; completed = null;
            }
            if (revealClip is not null) Safely(() => revealClip.StopAnimation("Bottom"));
            if (geometry is not null) Safely(() => geometry.StopAnimation("Size"));
            if (glyphVisual is not null)
            {
                Safely(() => glyphVisual.StopAnimation("RotationAngleInDegrees"));
                Safely(() => { glyphVisual.RotationAngleInDegrees = savedGlyphRotation; glyphVisual.CenterPoint = savedGlyphCenter; glyphVisual.RotationAxis = savedGlyphAxis; });
            }
            Safely(() => { if (rootVisual.Clip?.Comment == clipTag) rootVisual.Clip = savedClip; });
            // This dedicated, non-interactive host is private to CardView.
            if (surface is not null) Safely(() => ElementCompositionPreview.SetElementChildVisual(host, null));
            if (inputShield is not null) Safely(() => layers.Children.Remove(inputShield));
            Safely(() => { owner.frame.Background = savedBackground; owner.frame.BorderBrush = savedBorder; owner.glow.BorderBrush = savedGlow; });
            DisposeAll(borderResources); DisposeAll(resources);
        }
    }
}
