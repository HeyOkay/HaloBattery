using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private (bool Settled, string Reason, double NativeMaxKeyTimeMilliseconds) LicenseReportedEntranceStatus()
    {
        RequireFeatureQa();
        double nativeMaximum = 0;
        foreach (var track in licenseMotionTracks)
            foreach (var frame in track.Open.KeyFrames)
                nativeMaximum = Math.Max(nativeMaximum, frame.KeyTime.TimeSpan.TotalMilliseconds);
        if (licenseEntranceCompleted) return (true, "NativeVsmEventOrAnimationsDisabled", nativeMaximum);
        if (!licenseNativeOpeningMatched || licenseOpeningError.Length != 0 || !licenseOpeningSawLoaded ||
            !licenseOpeningSawOpened || !licenseOpeningReplayStarted || !licenseOpeningGateReleased || licenseEntranceStarted == 0)
            return (false, "PendingReadinessOrExplicitError", nativeMaximum);
        bool endpoints = licenseEntranceLayout is { Visibility: Microsoft.UI.Xaml.Visibility.Visible } layout &&
            Math.Abs(layout.Opacity - 1) <= 0.001 && licenseEntranceScale is { } scale &&
            Math.Abs(scale.ScaleX - 1) <= 0.001 && Math.Abs(scale.ScaleY - 1) <= 0.001 &&
            licenseEntranceBackground is { ActualWidth: > 0, ActualHeight: > 0 } &&
            licenseOpeningOuterVisual is { } outer && Math.Abs(outer.Opacity - 1) <= 0.001;
        bool elapsed = licenseMotionTracks.Count == 3 && Stopwatch.GetElapsedTime(licenseEntranceStarted).TotalMilliseconds >= nativeMaximum;
        return elapsed && endpoints ? (true, "ElapsedNativeKeyTimesAndReportedEndpointsNotPixels", nativeMaximum)
            : (false, "PendingNativeElapsedOrReportedEndpoints", nativeMaximum);
    }

    private JsonObject SettingsAnimationSnapshot()
    {
        var expander = cards.FirstOrDefault(card => card.Expandable);
        var reportedEntrance = LicenseReportedEntranceStatus();
        return new JsonObject
        {
            ["ExpanderAnimating"] = expander?.IsAnimating,
            ["ExpanderExpanded"] = expander?.IsExpanded,
            ["ExpanderBodyHeight"] = expander?.RevealedBodyHeight,
            ["ExpanderNaturalHeight"] = expander?.NaturalBodyHeight,
            ["ExpanderMotionHeight"] = expander?.MotionBodyHeight,
            ["ExpanderDispatchMilliseconds"] = expander?.LastToggleMilliseconds,
            ["LicenseContentLoaded"] = activeCatalogDialog?.IsLoaded == true,
            ["LicenseEntranceActive"] = licenseEntranceStoryboard is not null && licenseEntranceStarted != 0 && !reportedEntrance.Settled,
            ["LicenseEntranceEventObservedRaw"] = licenseEntranceCompleted && licenseOpeningReplayStarted,
            ["LicenseEntranceQaSettledReported"] = reportedEntrance.Settled,
            ["LicenseEntranceQaSettledReason"] = reportedEntrance.Reason,
            ["LicenseNativeMaxKeyTimeMilliseconds"] = reportedEntrance.NativeMaxKeyTimeMilliseconds,
            ["LicenseCurrentStateName"] = licenseEntranceStates?.CurrentState?.Name,
            ["LicenseNativeGoal"] = licenseOpeningNativeGoal,
            ["LicenseNativeOpeningMatched"] = licenseNativeOpeningMatched,
            ["LicenseOpeningError"] = licenseOpeningError,
            ["LicenseNativeMotionTracks"] = LicenseMotionSnapshot(),
            ["LicenseTemplateParts"] = LicenseTemplatePartsSnapshot(),
            ["LicenseOpeningPhases"] = LicenseOpeningPhaseSnapshot(),
            ["LicenseOpeningSawLoaded"] = licenseOpeningSawLoaded,
            ["LicenseOpeningSawOpened"] = licenseOpeningSawOpened,
            ["LicenseOpeningReplayStarted"] = licenseOpeningReplayStarted,
            ["LicenseOpeningGateReleased"] = licenseOpeningGateReleased,
            ["LicenseOuterOpacityReported"] = licenseOpeningOuterVisual?.Opacity,
            ["LicenseLayoutOpacityReported"] = licenseEntranceLayout?.Opacity,
            ["LicenseScaleXReported"] = licenseEntranceScale?.ScaleX,
            ["LicenseScaleYReported"] = licenseEntranceScale?.ScaleY,
            ["LicenseEntranceCompleted"] = licenseEntranceCompleted,
            ["LicenseEntranceElapsedMilliseconds"] = licenseEntranceStarted == 0 ? null : Stopwatch.GetElapsedTime(licenseEntranceStarted).TotalMilliseconds
        };
    }

    // Nonce-isolated, semantic actions only: no activation, pointer, keyboard,
    // screen capture or forced collection. Callback timing is not presented FPS.
    internal async Task<JsonObject> VerifySettingsAnimationsAsync(string scope)
    {
        RequireFeatureQa();
        if (scope is not ("all" or "expander" or "licenses")) throw new ArgumentException("Unknown animation scope.");
        if (IsSettingsWindowHidden || pageContentUnloaded || closing) throw new InvalidOperationException("Settings must be open.");
        var phases = new JsonArray();
        async Task<JsonObject> Sample(string phase, Func<bool> pending, Action start)
        {
            var frames = new JsonArray();
            var clock = Stopwatch.StartNew();
            var dispatch = new List<double>();
            EventHandler<object> rendering = (_, _) =>
            {
                if (frames.Count >= 180) return;
                var frame = SettingsAnimationSnapshot();
                frame["Milliseconds"] = clock.Elapsed.TotalMilliseconds;
                frames.Add((JsonNode)frame);
            };
            CompositionTarget.Rendering += rendering;
            try
            {
                start();
                do
                {
                    var before = clock.Elapsed.TotalMilliseconds;
                    await Task.Delay(16);
                    dispatch.Add(Math.Max(0, clock.Elapsed.TotalMilliseconds - before - 16));
                } while (pending() && clock.ElapsedMilliseconds < 7000);
                if (pending()) throw new TimeoutException(phase);
                return new JsonObject
                {
                    ["Phase"] = phase, ["ElapsedMilliseconds"] = clock.Elapsed.TotalMilliseconds,
                    ["MaxDispatcherDelayMilliseconds"] = dispatch.Count > 0 ? dispatch.Max() : 0,
                    ["Frames"] = frames, ["Final"] = SettingsAnimationSnapshot(),
                    ["Note"] = "XAML callbacks and native XAML storyboard values/events, not screen-presented FPS or pixels."
                };
            }
            finally { CompositionTarget.Rendering -= rendering; }
        }
        if (scope is "all" or "expander")
        {
            Navigate("advanced", false);
            await Task.Delay(100);
            root.UpdateLayout();
            var card = cards.Single(item => item.Expandable);
            bool original = card.IsExpanded;
            var (content, scroll) = pageHosts.Single();
            try
            {
                card.IsExpanded = false;
                root.UpdateLayout();
                var top = card.TransformToVisual(content).TransformPoint(new Point()).Y;
                scroll.ChangeView(null, Math.Clamp(top - 80, 0, scroll.ScrollableHeight), null, true);
                await Task.Delay(50);
                phases.Add((JsonNode)await Sample("expand", () => card.IsAnimating, card.Toggle));
                phases.Add((JsonNode)await Sample("collapse", () => card.IsAnimating, card.Toggle));
            }
            finally { card.IsExpanded = original; }
        }
        if (scope is "all" or "licenses")
        {
            if (iconCatalogDialogOpen) throw new InvalidOperationException("Close the existing license dialog first.");
            var waiting = Stopwatch.StartNew();
            bool opened = false;
            var opening = await Sample("licenses-open", () =>
            {
                opened |= iconCatalogDialogOpen;
                return !opened || !LicenseReportedEntranceStatus().Settled;
            }, RequestAllIconLicenses);
            if (!opened || !iconCatalogDialogOpen || waiting.ElapsedMilliseconds >= 7000)
                throw new InvalidOperationException("License dialog did not reach its reported QA entrance endpoint.");
            phases.Add((JsonNode)opening);
            phases.Add((JsonNode)await Sample("licenses-close", () => iconCatalogDialogOpen, CloseCatalogNotices));
        }
        return new JsonObject { ["Scope"] = scope, ["Providers"] = State.Providers.Count,
            ["AnimationsEnabled"] = AnimationsEnabled, ["Phases"] = phases, ["Final"] = SettingsAnimationSnapshot() };
    }
}
