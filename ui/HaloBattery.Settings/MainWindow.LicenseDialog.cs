using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private bool iconCatalogDialogOpen;
    private ContentDialog? activeCatalogDialog;
    private string? activeCatalogNoticeText;
    private Storyboard? licenseEntranceStoryboard;
    private VisualStateGroup? licenseEntranceStates;
    private FrameworkElement? licenseEntranceGate;
    private FrameworkElement? licenseEntranceLayout;
    private Border? licenseEntranceBackground;
    private ScaleTransform? licenseEntranceScale;
    private long licenseEntranceStarted;
    private bool licenseEntranceCompleted;
    private bool licenseNativeOpeningMatched;
    private string licenseOpeningError = "";
    private string licenseOpeningNativeGoal = "";
    private sealed record LicenseOpeningDefinition(Storyboard Storyboard,
        List<(string Target, string Property, DoubleAnimationUsingKeyFrames Close, DoubleAnimationUsingKeyFrames Open)> Tracks);
    private readonly Dictionary<string, LicenseOpeningDefinition> licenseOpeningDefinitions = new(StringComparer.Ordinal);
    private Visual? licenseOpeningOuterVisual;
    private bool licenseOpeningSawLoaded, licenseOpeningSawOpened, licenseOpeningReplayStarted, licenseOpeningGateReleased;
    private long licenseOpeningTraceStart;
    private readonly List<JsonObject> licenseOpeningPhases = [];
    private readonly List<(string Target, string Property, DoubleAnimationUsingKeyFrames Close, DoubleAnimationUsingKeyFrames Open)> licenseMotionTracks = [];

    private FrameworkElement LicenseBody(string notices)
    {
        var blocks = SettingsLicenseNotices.DisplayBlocks(notices);
        if (blocks.Length == 1)
        {
            var single = Text(notices, 12);
            single.IsTextSelectionEnabled = true;
            return single;
        }

        // One selectable TextBlock containing the whole bundle forces WinUI
        // to shape hundreds of thousands of characters on every layout pass.
        // Keep the dialog, native ScrollViewer and text style unchanged.
        var list = new ItemsRepeater
        {
            Layout = new StackLayout(),
            VerticalCacheLength = 1,
            ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock FontSize='12' TextWrapping='Wrap' IsTextSelectionEnabled='True'/></DataTemplate>")
        };
        list.ElementPrepared += (_, e) =>
        {
            var label = (TextBlock)e.Element;
            label.FontFamily = bodyFont;
            label.Foreground = TextBrush;
            label.Text = blocks[e.Index];
        };
        list.ItemsSource = blocks;
        return list;
    }

    private async Task ShowCatalogNotices(string notices)
    {
        if (closing || IsSettingsWindowHidden || pageContentUnloaded || root.XamlRoot is null || iconCatalogDialogOpen) return;
        iconCatalogDialogOpen = true;
        var text = LicenseBody(notices.Length > 0 ? notices : T("settings.iconify_no_licenses"));
        var dialog = new LicenseContentDialog { XamlRoot = root.XamlRoot, Title = T("settings.iconify_licenses"),
            CloseButtonText = T("settings.close"), Content = new ScrollViewer { Content = text, MaxHeight = 420 },
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light };
        // A virtualized first page may be narrower than the longest notice.
        // Keep the full-document width as blocks enter and leave the viewport.
        if (text is ItemsRepeater)
            dialog.Resources["ContentDialogMinWidth"] = 548d; // WinUI ContentDialogMaxWidth
        activeCatalogDialog = dialog;
        licenseEntranceCompleted = false;
        licenseEntranceStarted = 0;
        licenseOpeningError = "";
        licenseOpeningNativeGoal = "";
        licenseNativeOpeningMatched = false;
        licenseOpeningSawLoaded = licenseOpeningSawOpened = licenseOpeningReplayStarted = licenseOpeningGateReleased = false;
        licenseOpeningTraceStart = Stopwatch.GetTimestamp();
        licenseOpeningPhases.Clear();
        bool starting = false, started = false, failed = false, queued = false;
        // A constant outer gate only; the native inverse VSM remains the sole
        // animation. Template Container opacity is never changed by this code.
        licenseOpeningOuterVisual = ElementCompositionPreview.GetElementVisual(dialog);
        licenseOpeningOuterVisual.Opacity = 0;
        TraceLicenseOpening("OuterGateOn");
        bool TryPrepare()
        {
            try
            {
                dialog.ApplyTemplate();
                if (!licenseNativeOpeningMatched || !ReferenceEquals(dialog.TemplatePart("Container"), licenseEntranceGate))
                    PrepareLicenseOpening(dialog);
                licenseOpeningError = "";
                TraceLicenseOpening("Prepare");
                return true;
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                licenseOpeningError = error.Message;
                TraceLicenseOpening("PreparePending");
                Debug.WriteLine(error);
                return false;
            }
        }
        void EntranceCompleted(object? sender, VisualStateChangedEventArgs args)
        {
            if (ReferenceEquals(activeCatalogDialog, dialog) && licenseOpeningReplayStarted && args.NewState?.Name == licenseOpeningNativeGoal)
            {
                licenseEntranceCompleted = true;
                TraceLicenseOpening("TransitionCompleted");
            }
        }
        void TryStart()
        {
            if (starting || started || failed || !ReferenceEquals(activeCatalogDialog, dialog)) return;
            if (!licenseOpeningSawLoaded || !licenseOpeningSawOpened)
            { TraceLicenseOpening("WaitingForJoin"); return; }
            if (closing || IsSettingsWindowHidden) { StopLicenseEntrance(); return; }
            starting = true;
            try
            {
                if (!AnimationsEnabled)
                {
                    started = true;
                    licenseEntranceCompleted = true;
                    TraceLicenseOpening("AnimationsDisabled");
                    return;
                }
                if (!TryPrepare() || licenseEntranceStoryboard is null || licenseEntranceStates is null)
                {
                    failed = true;
                    licenseNativeOpeningMatched = false;
                    TraceLicenseOpening("VisibleFallbackMissingParts");
                    return;
                }
                // UpdateLayout may synchronously cause another Loaded callback.
                // The starting guard prevents a second replay from that callback.
                dialog.UpdateLayout();
                TraceLicenseOpening("LayoutReady");
                licenseOpeningNativeGoal = licenseEntranceStates.CurrentState?.Name ?? "";
                if (!licenseOpeningDefinitions.TryGetValue(licenseOpeningNativeGoal, out var nativeOpening))
                    throw new InvalidOperationException("The native dialog showing mode is not ready.");
                licenseEntranceStoryboard = nativeOpening.Storyboard;
                licenseMotionTracks.Clear();
                licenseMotionTracks.AddRange(nativeOpening.Tracks);
                licenseEntranceStates.CurrentStateChanged += EntranceCompleted;
                started = true;
                licenseOpeningReplayStarted = true;
                licenseEntranceStarted = Stopwatch.GetTimestamp();
                TraceLicenseOpening("Replay");
                // Only visual states are replayed; ContentDialog stays logically
                // open, and VSM owns both native open/close clocks.
                string alternate = licenseOpeningNativeGoal == "DialogShowing" ? "DialogShowingWithoutSmokeLayer" : "DialogShowing";
                if (!VisualStateManager.GoToState(dialog, alternate, false) ||
                    !VisualStateManager.GoToState(dialog, licenseOpeningNativeGoal, true))
                {
                    failed = true;
                    licenseOpeningError = "The native license opening state could not be replayed.";
                    licenseNativeOpeningMatched = false;
                    TraceLicenseOpening("VisibleFallbackReplayFailed");
                }
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                failed = true;
                licenseOpeningError = error.Message;
                licenseNativeOpeningMatched = false;
                TraceLicenseOpening("VisibleFallbackException");
                Debug.WriteLine(error);
            }
            finally
            {
                starting = false;
                try
                {
                    if (failed && !closing && !IsSettingsWindowHidden)
                    {
                        // Explicit fallback has no transition. Never mutate the
                        // native close clock or leave a logically open modal hidden.
                        if (licenseEntranceStates is { } states) states.CurrentStateChanged -= EntranceCompleted;
                        if (licenseOpeningDefinitions.ContainsKey(licenseOpeningNativeGoal))
                            VisualStateManager.GoToState(dialog, licenseOpeningNativeGoal, false);
                        if (licenseEntranceLayout is { } visibleRoot) visibleRoot.Visibility = Visibility.Visible;
                        TraceLicenseOpening("VisibleFallbackReleased");
                    }
                }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
                { licenseOpeningError = error.Message; TraceLicenseOpening("FallbackStateError"); }
                finally
                {
                    // Every ready attempt releases the gate, even a failed fallback.
                    // Preparing later can never make it transparent again.
                    StopLicenseEntrance();
                }
            }
        }
        void QueueStart()
        {
            if (queued || starting || started || failed) return;
            if (!licenseOpeningSawLoaded || !licenseOpeningSawOpened)
            { TraceLicenseOpening("WaitingForJoin"); return; }
            // One UI turn after native Loaded finalization, not a timer. Native
            // ContentDialog can choose WithoutSmokeLayer after our Loaded handler.
            queued = true;
            TraceLicenseOpening("ReplayQueued");
            if (!dialog.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                queued = false;
                TraceLicenseOpening("ReplayQueueRun");
                TryStart();
            }))
            {
                queued = false;
                failed = true;
                licenseOpeningError = "The license dialog UI queue is unavailable.";
                TraceLicenseOpening("VisibleFallbackQueueUnavailable");
                StopLicenseEntrance();
            }
        }
        void Loaded(object sender, RoutedEventArgs args)
        {
            licenseOpeningSawLoaded = true;
            TraceLicenseOpening("Loaded");
            QueueStart();
        }
        void Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            licenseOpeningSawOpened = true;
            licenseOpeningSawLoaded |= dialog.IsLoaded;
            TraceLicenseOpening("Opened");
            QueueStart();
        }
        void Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            failed = true;
            if (licenseEntranceStates is { } states) states.CurrentStateChanged -= EntranceCompleted;
            TraceLicenseOpening("Closing");
            StopLicenseEntrance();
        }
        // Pre-prepare is opportunistic only; readiness is joined from both real
        // events. Missing pre-show parts never count as a completed entrance.
        if (AnimationsEnabled) TryPrepare();
        dialog.Loaded += Loaded;
        dialog.Opened += Opened;
        dialog.Closing += Closing;
        if (FeatureVerificationGuard.Allowed) activeCatalogNoticeText = notices;
        try { await dialog.ShowAsync(); }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or InvalidOperationException) { Debug.WriteLine(error); }
        finally
        {
            dialog.Loaded -= Loaded;
            dialog.Opened -= Opened;
            dialog.Closing -= Closing;
            if (licenseEntranceStates is { } states) states.CurrentStateChanged -= EntranceCompleted;
            if (ReferenceEquals(activeCatalogDialog, dialog))
            {
                StopLicenseEntrance();
                TraceLicenseOpening("Closed");
                activeCatalogDialog = null;
                activeCatalogNoticeText = null;
                iconCatalogDialogOpen = false;
                licenseEntranceStoryboard = null;
                licenseEntranceStates = null;
                licenseEntranceGate = null;
                licenseEntranceLayout = null;
                licenseEntranceBackground = null;
                licenseEntranceScale = null;
                licenseOpeningOuterVisual = null;
                licenseMotionTracks.Clear();
                licenseOpeningDefinitions.Clear();
            }
            dialog.Content = null;
        }
    }

    private void TraceLicenseOpening(string phase)
    {
        if (!FeatureVerificationGuard.Allowed || licenseOpeningPhases.Count >= 32) return;
        licenseOpeningPhases.Add(new JsonObject
        {
            ["Phase"] = phase, ["Milliseconds"] = Stopwatch.GetElapsedTime(licenseOpeningTraceStart).TotalMilliseconds,
            ["Loaded"] = licenseOpeningSawLoaded, ["Opened"] = licenseOpeningSawOpened,
            ["ReplayStarted"] = licenseOpeningReplayStarted, ["Completed"] = licenseEntranceCompleted,
            ["NativeGoal"] = licenseOpeningNativeGoal, ["CurrentState"] = licenseEntranceStates?.CurrentState?.Name,
            ["GateReleased"] = licenseOpeningGateReleased, ["OuterOpacityReported"] = licenseOpeningOuterVisual?.Opacity,
            ["ContainerWidth"] = licenseEntranceGate?.ActualWidth, ["ContainerHeight"] = licenseEntranceGate?.ActualHeight,
            ["BackgroundWidth"] = licenseEntranceBackground?.ActualWidth, ["BackgroundHeight"] = licenseEntranceBackground?.ActualHeight,
            ["Error"] = licenseOpeningError
        });
    }

    private JsonArray LicenseOpeningPhaseSnapshot()
    {
        var result = new JsonArray();
        foreach (var phase in licenseOpeningPhases) result.Add((JsonNode)phase.DeepClone());
        return result;
    }

    private void PrepareLicenseOpening(LicenseContentDialog dialog)
    {
        var container = dialog.TemplatePart("Container") as FrameworkElement;
        var layout = dialog.TemplatePart("LayoutRoot") as FrameworkElement;
        var background = dialog.TemplatePart("BackgroundElement") as Border;
        var group = container is null ? null : VisualStateManager.GetVisualStateGroups(container)
            .FirstOrDefault(item => item.Name == "DialogShowingStates");
        var hidden = group?.Transitions.FirstOrDefault(item => item.To == "DialogHidden")?.Storyboard;
        if (hidden is null || group is null || container is null || layout is null || background?.RenderTransform is not ScaleTransform scale ||
            !group.States.Any(state => state.Name == "DialogShowing") || !group.States.Any(state => state.Name == "DialogShowingWithoutSmokeLayer"))
            throw new InvalidOperationException("The native license dialog animation template was not found.");
        // Each transition owns a separate clone. Both derive from the same
        // untouched native close, and neither changes native smoke-mode choice.
        var smoke = BuildInverseLicenseOpening(hidden, layout, scale);
        var noSmoke = BuildInverseLicenseOpening(hidden, layout, scale);
        var showing = group.Transitions.FirstOrDefault(item => item.To == "DialogShowing");
        var withoutSmoke = group.Transitions.FirstOrDefault(item => item.To == "DialogShowingWithoutSmokeLayer");
        if (showing is null) { showing = new VisualTransition { To = "DialogShowing" }; group.Transitions.Add(showing); }
        if (withoutSmoke is null) { withoutSmoke = new VisualTransition { To = "DialogShowingWithoutSmokeLayer" }; group.Transitions.Add(withoutSmoke); }
        showing.Storyboard = smoke.Storyboard;
        withoutSmoke.Storyboard = noSmoke.Storyboard;
        licenseOpeningDefinitions.Clear();
        licenseOpeningDefinitions.Add("DialogShowing", smoke);
        licenseOpeningDefinitions.Add("DialogShowingWithoutSmokeLayer", noSmoke);
        licenseMotionTracks.Clear();
        licenseMotionTracks.AddRange(smoke.Tracks);
        licenseEntranceStoryboard = smoke.Storyboard;
        licenseEntranceStates = group;
        licenseEntranceLayout = layout;
        licenseEntranceBackground = background;
        licenseEntranceScale = scale;
        licenseEntranceGate = container;
        licenseNativeOpeningMatched = true;
    }

    private static LicenseOpeningDefinition BuildInverseLicenseOpening(Storyboard hidden, FrameworkElement layout, ScaleTransform scale)
    {
        var opening = new Storyboard();
        var visibility = new ObjectAnimationUsingKeyFrames();
        visibility.KeyFrames.Add(new DiscreteObjectKeyFrame { KeyTime = TimeSpan.Zero, Value = Visibility.Visible });
        Storyboard.SetTarget(visibility, layout);
        Storyboard.SetTargetProperty(visibility, "Visibility");
        opening.Children.Add(visibility);
        var tracks = new List<(string Target, string Property, DoubleAnimationUsingKeyFrames Close, DoubleAnimationUsingKeyFrames Open)>();
        foreach (var closing in hidden.Children.OfType<DoubleAnimationUsingKeyFrames>())
        {
            string target = Storyboard.GetTargetName(closing), property = Storyboard.GetTargetProperty(closing);
            DependencyObject? destination = (target, property) switch
            {
                ("ScaleTransform", "ScaleX" or "ScaleY") => scale,
                ("LayoutRoot", "Opacity") => layout,
                _ => null
            };
            if (destination is null) continue;
            if (closing.KeyFrames.Count < 2) throw new InvalidOperationException("The native closing keyframes are incomplete.");
            var reversed = new DoubleAnimationUsingKeyFrames { BeginTime = closing.BeginTime, Duration = closing.Duration,
                SpeedRatio = closing.SpeedRatio, FillBehavior = closing.FillBehavior };
            double first = closing.KeyFrames[0].Value, last = closing.KeyFrames[closing.KeyFrames.Count - 1].Value;
            foreach (var frame in closing.KeyFrames)
            {
                double value = LicenseDialogMotionPolicy.ReverseValue(frame.Value, first, last);
                DoubleKeyFrame copy = frame switch
                {
                    DiscreteDoubleKeyFrame => new DiscreteDoubleKeyFrame(),
                    LinearDoubleKeyFrame => new LinearDoubleKeyFrame(),
                    SplineDoubleKeyFrame spline => new SplineDoubleKeyFrame { KeySpline = new KeySpline {
                        ControlPoint1 = spline.KeySpline.ControlPoint1, ControlPoint2 = spline.KeySpline.ControlPoint2 } },
                    _ => throw new InvalidOperationException("Unsupported native closing interpolation.")
                };
                copy.KeyTime = frame.KeyTime; copy.Value = value;
                reversed.KeyFrames.Add(copy);
            }
            Storyboard.SetTarget(reversed, destination);
            Storyboard.SetTargetProperty(reversed, property);
            opening.Children.Add(reversed);
            tracks.Add((target, property, closing, reversed));
        }
        if (tracks.Count != 3 || tracks.Count(track => track.Target == "ScaleTransform") != 2 || tracks.Count(track => track.Property == "Opacity") != 1)
            throw new InvalidOperationException("The native closing scale/opacity tracks are incomplete.");
        return new LicenseOpeningDefinition(opening, tracks);
    }

    private JsonObject LicenseTemplatePartsSnapshot() => new()
    {
        ["Resolver"] = "ContentDialog.GetTemplateChild",
        ["ContainerName"] = licenseEntranceGate?.Name,
        ["LayoutRootName"] = licenseEntranceLayout?.Name,
        ["BackgroundName"] = licenseEntranceBackground?.Name,
        ["LayoutRootIsDirectContainerChild"] = licenseEntranceLayout is { } layout &&
            ReferenceEquals(VisualTreeHelper.GetParent(layout), licenseEntranceGate),
        ["BackgroundIsDirectLayoutChild"] = licenseEntranceBackground is { } background &&
            ReferenceEquals(VisualTreeHelper.GetParent(background), licenseEntranceLayout),
        ["BackgroundUsesScaleTarget"] = licenseEntranceBackground is { } panel &&
            ReferenceEquals(panel.RenderTransform, licenseEntranceScale),
        ["ContainerActualWidth"] = licenseEntranceGate?.ActualWidth,
        ["ContainerActualHeight"] = licenseEntranceGate?.ActualHeight,
        ["LayoutRootActualWidth"] = licenseEntranceLayout?.ActualWidth,
        ["LayoutRootActualHeight"] = licenseEntranceLayout?.ActualHeight,
        ["BackgroundActualWidth"] = licenseEntranceBackground?.ActualWidth,
        ["BackgroundActualHeight"] = licenseEntranceBackground?.ActualHeight,
        ["ContainerOpacityReported"] = licenseEntranceGate?.Opacity,
        ["LayoutRootVisibility"] = licenseEntranceLayout?.Visibility.ToString()
    };

    private JsonArray LicenseMotionSnapshot()
    {
        var result = new JsonArray();
        foreach (var track in licenseMotionTracks)
        {
            JsonArray Frames(DoubleAnimationUsingKeyFrames animation)
            {
                var frames = new JsonArray();
                foreach (var frame in animation.KeyFrames)
                {
                    var entry = new JsonObject { ["Milliseconds"] = frame.KeyTime.TimeSpan.TotalMilliseconds,
                        ["Value"] = frame.Value, ["Interpolation"] = frame is SplineDoubleKeyFrame ? "Spline" : frame is LinearDoubleKeyFrame ? "Linear" : "Discrete" };
                    if (frame is SplineDoubleKeyFrame spline)
                    {
                        entry["ControlPoint1"] = $"{spline.KeySpline.ControlPoint1.X:R},{spline.KeySpline.ControlPoint1.Y:R}";
                        entry["ControlPoint2"] = $"{spline.KeySpline.ControlPoint2.X:R},{spline.KeySpline.ControlPoint2.Y:R}";
                    }
                    frames.Add((JsonNode)entry);
                }
                return frames;
            }
            result.Add((JsonNode)new JsonObject { ["Target"] = track.Target, ["Property"] = track.Property,
                ["NativeClose"] = Frames(track.Close), ["InverseOpen"] = Frames(track.Open) });
        }
        return result;
    }

    private void StopLicenseEntrance()
    {
        // VSM owns the open/close clocks. Never stop or replace the close clock.
        if (licenseOpeningOuterVisual is { } gate) gate.Opacity = 1;
        if (!licenseOpeningGateReleased)
        {
            licenseOpeningGateReleased = true;
            TraceLicenseOpening("GateReleased");
        }
    }

    private void CloseCatalogNotices()
    {
        StopLicenseEntrance();
        activeCatalogDialog?.Hide();
        activeCatalogNoticeText = null;
    }
}
