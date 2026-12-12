using HaloBattery.Core.Updates;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HaloBattery.Settings;

internal sealed partial class WhatsNewWindow
{
    private ChromeButton? gotItChrome, closeChrome, linkChrome;

    // Keep native Button/HyperlinkButton keyboard, capture and Invoke behavior;
    // the source draws its own face, so do not inherit Fluent's extra press scale.
    private sealed partial class ChromeButton : IDisposable
    {
        private readonly WhatsNewWindow owner;
        private readonly ButtonBase button;
        private readonly bool accent, keyboardFocusHover;
        private readonly Grid content = new();
        private readonly Border rim = new(), face = new();
        private readonly FrameworkElement label;
        internal FrameworkElement LabelElement => label;
        private readonly TextBlock? text, emboss;
        private readonly TranslateTransform labelShift = new(), embossShift = new();
        private readonly long pressedToken;
        private readonly long? focusToken;
        private bool hovered, disposed;
        private bool? paintedPressed;
        private WhatsNewButtonGeometry paintedGeometry;
        private string? diagnosticState;
        internal string State => diagnosticState ?? (button.IsPressed ? "pressed" :
            hovered || keyboardFocusHover && button.FocusState == FocusState.Keyboard ? "hover" : "normal");
        internal const int DepthDurationMs = 90;
        internal long DepthTransitions { get; private set; }
        internal string? LastDepthTransitionUtc { get; private set; }

        internal ChromeButton(WhatsNewWindow owner, ButtonBase button, FrameworkElement label, bool accent, TextBlock? text = null)
        {
            this.owner = owner; this.button = button; this.label = label; this.accent = accent; this.text = text;
            keyboardFocusHover = ReferenceEquals(button, owner.fullNotes);
            label.RenderTransform = labelShift;
            ElementCompositionPreview.SetIsTranslationEnabled(rim, true);
            ElementCompositionPreview.SetIsTranslationEnabled(label, true);
            button.Padding = new(0); button.BorderThickness = new(0);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            button.Template = (ControlTemplate)XamlReader.Load($$"""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                 TargetType="{{(button is HyperlinkButton ? "HyperlinkButton" : "Button")}}">
                    <ContentPresenter Background="Transparent" Content="{TemplateBinding Content}"
                        HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch"/>
                </ControlTemplate>
                """);
            content.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            rim.IsHitTestVisible = face.IsHitTestVisible = label.IsHitTestVisible = false;
            rim.Child = face; content.Children.Add(rim);
            if (accent && text is not null)
            {
                emboss = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontWeight = text.FontWeight,
                    FontSize = text.FontSize, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                content.Children.Add(emboss);
                emboss.RenderTransform = embossShift;
                ElementCompositionPreview.SetIsTranslationEnabled(emboss, true);
            }
            content.Children.Add(label); button.Content = content;
            button.PointerEntered += OnEntered; button.PointerExited += OnExited;
            if (keyboardFocusHover)
                focusToken = button.RegisterPropertyChangedCallback(Control.FocusStateProperty, OnFocusChanged);
            pressedToken = button.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, OnPressed);
            Paint();
        }
        private void OnEntered(object sender, PointerRoutedEventArgs args) { hovered = true; Paint(); }
        private void OnExited(object sender, PointerRoutedEventArgs args) { hovered = false; Paint(); }
        private void OnPressed(DependencyObject sender, DependencyProperty property) => Paint();
        private void OnFocusChanged(DependencyObject sender, DependencyProperty property) => Paint();
        internal void SetDiagnosticState(string state)
        {
            if (state is not ("normal" or "hover" or "pressed" or "actual")) throw new ArgumentOutOfRangeException(nameof(state));
            diagnosticState = state == "actual" ? null : state; Paint();
        }
        internal void Paint()
        {
            if (disposed) return;
            string state = State; bool pressed = state == "pressed", hover = state == "hover";
            double dpi = owner.card.XamlRoot?.RasterizationScale ?? owner.scale;
            var geometry = WhatsNewChrome.Geometry(dpi, pressed);
            var source = owner.buttonFace.Color;
            WhatsNewRgb rgb = new(source.R, source.G, source.B);
            if (!accent)
            {
                // Python composites hover over its own acrylic tint before
                // drawing an opaque, gently outlined chip.
                var tint = owner.IsLightTheme() ? new WhatsNewRgb(243, 243, 243) : new WhatsNewRgb(28, 28, 28);
                rgb = WhatsNewChrome.Mix(tint, owner.IsLightTheme() ? new(0, 0, 0) : new(255, 255, 255),
                    owner.IsLightTheme() ? 15d / 255 : 20d / 255);
            }
            var bevel = accent ? WhatsNewChrome.Accent(rgb, hover, pressed) : WhatsNewChrome.Chip(rgb, owner.IsLightTheme(), pressed);
            rim.Visibility = accent || state != "normal" ? Visibility.Visible : Visibility.Collapsed;
            rim.Margin = new(geometry.Inset); rim.CornerRadius = new(geometry.Radius);
            face.Margin = new(geometry.Rim); face.CornerRadius = new(Math.Max(.25, geometry.Radius - geometry.Rim));
            face.Background = Gradient(bevel.FaceTop, bevel.FaceBottom);
            var edge = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
            edge.GradientStops.Add(new() { Color = ColorOf(bevel.RimTop), Offset = 0 });
            if (!accent)
            {
                edge.GradientStops.Add(new() { Color = ColorOf(bevel.RimMiddle), Offset = 1d / 12 });
                edge.GradientStops.Add(new() { Color = ColorOf(bevel.RimMiddle), Offset = 11d / 12 });
            }
            edge.GradientStops.Add(new() { Color = ColorOf(bevel.RimBottom), Offset = 1 }); rim.Background = edge;
            labelShift.Y = geometry.TextShift;
            if (accent && text is not null && emboss is not null)
            {
                text.Foreground = new SolidColorBrush(ColorOf(bevel.Text));
                emboss.Foreground = new SolidColorBrush(ColorOf(bevel.Emboss));
                embossShift.Y = geometry.TextShift + Math.Round(dpi) / dpi;
            }
            else if (ReferenceEquals(button, owner.closeButton))
                ((FontIcon)label).Foreground = hover ? owner.ink : owner.muted;
            ApplyDepthTransition(geometry, pressed);
        }
        private void ApplyDepthTransition(WhatsNewButtonGeometry geometry, bool pressed)
        {
            var before = paintedGeometry;
            bool changed = paintedPressed.HasValue && paintedPressed.Value != pressed;
            paintedPressed = pressed; paintedGeometry = geometry;
            // Python paints these two geometries instantly. The requested short
            // GPU interpolation is local to this button, ending at those exact
            // source margins/radii and text positions, without relayout ticks.
            if (!content.IsLoaded) return;
            if (!owner.AnimationsEnabled())
            {
                StopDepthAnimations(); return;
            }
            if (!changed) return;
            double width = content.ActualWidth, height = content.ActualHeight;
            if (width <= 2 * Math.Max(before.Inset, geometry.Inset) + 1 ||
                height <= 2 * Math.Max(before.Inset, geometry.Inset) + 1) return;
            var visual = ElementCompositionPreview.GetElementVisual(rim);
            visual.CenterPoint = Vector3.Zero;
            var ratio = new Vector3((float)((width - 2 * before.Inset) / (width - 2 * geometry.Inset)),
                (float)((height - 2 * before.Inset) / (height - 2 * geometry.Inset)), 1);
            AnimateVector(visual, "Scale", ratio, Vector3.One, multiply: true);
            float delta = (float)(before.Inset - geometry.Inset);
            AnimateVector(visual, "Translation", new(delta, delta, 0), Vector3.Zero, multiply: false);
            float shift = (float)(before.TextShift - geometry.TextShift);
            AnimateVector(ElementCompositionPreview.GetElementVisual(label), "Translation", new(0, shift, 0), Vector3.Zero, multiply: false);
            if (emboss is not null)
                AnimateVector(ElementCompositionPreview.GetElementVisual(emboss), "Translation", new(0, shift, 0), Vector3.Zero, multiply: false);
            DepthTransitions++; LastDepthTransitionUtc = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        }
        private static void AnimateVector(Visual visual, string property, Vector3 rebase, Vector3 target, bool multiply)
        {
            var compositor = visual.Compositor;
            using var easing = compositor.CreateCubicBezierEasingFunction(new(0, 0), new(0, 1));
            using var animation = compositor.CreateVector3KeyFrameAnimation();
            animation.Duration = TimeSpan.FromMilliseconds(DepthDurationMs);
            animation.SetVector3Parameter("Rebase", rebase);
            // StartingValue preserves continuity when a new press/release
            // interrupts an in-flight transition after its layout rebase.
            animation.InsertExpressionKeyFrame(0, multiply ? "this.StartingValue * Rebase" : "this.StartingValue + Rebase");
            animation.InsertKeyFrame(1, target, easing);
            visual.StartAnimation(property, animation);
        }
        private void StopDepthAnimations()
        {
            void Reset(FrameworkElement element, bool scale)
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                visual.StopAnimation("Translation"); visual.Properties.InsertVector3("Translation", Vector3.Zero);
                if (scale) { visual.StopAnimation("Scale"); visual.Scale = Vector3.One; }
            }
            Reset(rim, true); Reset(label, false); if (emboss is not null) Reset(emboss, false);
        }
        private static Color ColorOf(WhatsNewRgb color) => Color.FromArgb(255, color.R, color.G, color.B);
        private static LinearGradientBrush Gradient(WhatsNewRgb top, WhatsNewRgb bottom)
        {
            var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
            brush.GradientStops.Add(new() { Color = ColorOf(top), Offset = 0 });
            brush.GradientStops.Add(new() { Color = ColorOf(bottom), Offset = 1 }); return brush;
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            button.PointerEntered -= OnEntered; button.PointerExited -= OnExited;
            if (focusToken is { } focus)
                button.UnregisterPropertyChangedCallback(Control.FocusStateProperty, focus);
            button.UnregisterPropertyChangedCallback(ButtonBase.IsPressedProperty, pressedToken);
            StopDepthAnimations();
        }
    }

    internal void SetDiagnosticChromeState(string target, string state)
    {
        RequireFeatureDiagnostics();
        if (IsClosed) throw new InvalidOperationException("What's New is closed.");
        (target switch { "got-it" => gotItChrome, "close" => closeChrome, "link" => linkChrome,
            _ => throw new ArgumentOutOfRangeException(nameof(target)) })!.SetDiagnosticState(state);
    }
}
