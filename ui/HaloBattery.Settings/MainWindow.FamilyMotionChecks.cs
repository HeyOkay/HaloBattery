using System.Text.Json.Nodes;
using HaloBattery.Settings.Controls;
using Windows.Foundation;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // Authenticated in-app QA: no input injection, activation, screen capture or
    // per-frame JSON sampling. The WGC recorder runs independently of this path.
    internal async Task<JsonObject> CheckFamilyMotionAsync(string action, string position, string pointer)
    {
        RequireFeatureQa();
        if (IsSettingsWindowHidden || closing || pageContentUnloaded)
            throw new InvalidOperationException("Visible Settings required.");
        if (State.Page != "advanced") Navigate("advanced", false);
        var card = cards.Single(item => item.Expandable && item.ViewportBoundMotion);
        var (content, scroll) = pageHosts.Single();
        Point HeaderPoint() => card.TransformToVisual(root).TransformPoint(new Point(card.ActualWidth - 80, 30));
        switch (action)
        {
            case "prepare":
                card.IsExpanded = position != "header";
                root.UpdateLayout();
                var top = card.TransformToVisual(content).TransformPoint(new Point()).Y;
                var offset = position switch
                {
                    "header" => top - 80,
                    "middle" => top + card.ActualHeight / 2,
                    "bottom" => scroll.ScrollableHeight,
                    _ => throw new ArgumentException("Unknown scroll position.")
                };
                scroll.ChangeView(null, Math.Clamp(offset, 0, scroll.ScrollableHeight), null, true);
                await Task.Delay(60);
                if (pointer == "none") ResetCardSpotlights();
                else if (pointer is "header" or "row")
                {
                    var point = pointer == "header" ? HeaderPoint()
                        : scroll.TransformToVisual(root).TransformPoint(new Point(scroll.ActualWidth - 120, scroll.ActualHeight / 2));
                    QueueCardSpotlight(point);
                    FlushCardSpotlights();
                }
                else throw new ArgumentException("Unknown pointer diagnostic.");
                break;
            case "toggle":
                card.Toggle();
                return new JsonObject { ["Accepted"] = true };
            case "stall":
                // Deliberately pause only this isolated application's UI thread
                // to prove compositor motion does not depend on UI callbacks.
                Thread.Sleep(120);
                return new JsonObject { ["StallMilliseconds"] = 120 };
            case "scroll":
                scroll.ChangeView(null, Math.Min(scroll.ScrollableHeight, scroll.VerticalOffset + 120), null, true);
                break;
            case "settle":
                var limit = System.Diagnostics.Stopwatch.StartNew();
                while (card.IsAnimating && limit.ElapsedMilliseconds < 3000) await Task.Delay(16);
                if (card.IsAnimating) throw new TimeoutException("Family motion did not settle.");
                root.UpdateLayout();
                break;
            case "snapshot": break;
            default: throw new ArgumentException("Unknown family motion action.");
        }
        var rect = card.TransformToVisual(root).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
        return new JsonObject
        {
            ["Hwnd"] = WinRT.Interop.WindowNative.GetWindowHandle(this).ToInt64(),
            ["Scale"] = Scale, ["Animating"] = card.IsAnimating, ["Expanded"] = card.IsExpanded,
            ["RevealedHeight"] = card.RevealedBodyHeight, ["NaturalHeight"] = card.NaturalBodyHeight,
            ["MotionHeight"] = card.MotionBodyHeight, ["Rows"] = card.BodyElements.Count(),
            ["AnimationKind"] = card.AnimationKind, ["LayoutHeight"] = card.LayoutBodyHeight,
            ["BodyHeightWrites"] = card.BodyHeightWriteCount, ["MotionError"] = card.LastCompositionMotionError,
            ["Offset"] = scroll.VerticalOffset, ["ScrollableHeight"] = scroll.ScrollableHeight,
            ["CardBounds"] = new JsonObject { ["X"] = rect.X, ["Y"] = rect.Y, ["Width"] = rect.Width, ["Height"] = rect.Height },
            ["Error"] = lastError
        };
    }
}
