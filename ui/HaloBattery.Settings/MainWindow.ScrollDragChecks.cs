using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private void MaybeStartScrollDragFixtureProbe()
    {
        var args = Environment.GetCommandLineArgs();
        int fixtureAt = Array.IndexOf(args, "--fixture-state");
        int outputAt = Array.IndexOf(args, "--scroll-drag-probe-output");
        if (fixtureAt < 0 || outputAt < 0 || fixtureAt + 1 >= args.Length || outputAt + 1 >= args.Length ||
            !FeatureVerificationGuard.Allowed) return;
        string prefix = Path.GetDirectoryName(Path.GetFullPath(args[fixtureAt + 1]))! + Path.DirectorySeparatorChar;
        string destination = Path.GetFullPath(args[outputAt + 1]);
        if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || Path.GetExtension(destination) != ".json")
            throw new InvalidDataException("Scroll probe output must stay inside its fixture directory.");
        DispatcherQueue.TryEnqueue(async () =>
        {
            var pages = new JsonArray();
            var result = new JsonObject
            {
                ["Exe"] = Environment.ProcessPath, ["Pid"] = Environment.ProcessId,
                ["ComputerUse"] = false, ["InputInjection"] = false, ["Activation"] = false,
                ["NativeThumbCaptureExercised"] = false, ["Pages"] = pages
            };
            try
            {
                for (int attempt = 0; attempt < 240 && (pagesInitializing || !root.IsLoaded || !AppWindow.IsVisible); attempt++)
                    await Task.Delay(25);
                RequireFeatureQa();
                if (!root.IsLoaded || !AppWindow.IsVisible || pagesInitializing) throw new TimeoutException("Settings did not load.");
                AppWindow.Resize(new(AppWindow.Size.Width, 700));
                await Task.Delay(100);
                foreach (string page in new[] { "general", "icons", "advanced", "about" })
                {
                    if (!State.Pages.Any(item => item.Id == page)) continue;
                    Navigate(page, false);
                    root.UpdateLayout();
                    await Task.Delay(50);
                    if (frame.Content is not Page { Content: ScrollViewer scroll } || scroll.ScrollableHeight <= 1) continue;
                    var bar = DescendantsForScrollProbe(scroll).OfType<ScrollBar>()
                        .First(item => item.Orientation == Orientation.Vertical && item.Visibility == Visibility.Visible);
                    // This tests native view-request coalescing, not real pointer
                    // capture. No extra Rendering listener may mask a stall.
                    for (int index = 0; index < 60; index++)
                    {
                        scroll.ChangeView(null, scroll.ScrollableHeight * (index % 2 == 0 ? .98 : .02), null, true);
                        if (index % 4 == 0) await Task.Delay(1);
                    }
                    double target = scroll.ScrollableHeight * .37;
                    scroll.ChangeView(null, target, null, true);
                    for (int attempt = 0; attempt < 50 && Math.Abs(scroll.VerticalOffset - target) > 1 / Scale; attempt++)
                        await Task.Delay(20);
                    if (Math.Abs(scroll.VerticalOffset - target) > 1 / Scale || Math.Abs(bar.Value - scroll.VerticalOffset) > 1 / Scale)
                        throw new InvalidOperationException("Native scroll value did not settle on " + page);
                    pages.Add((JsonNode)new JsonObject
                    {
                        ["Page"] = page, ["BurstRequests"] = 60, ["Target"] = target,
                        ["Offset"] = scroll.VerticalOffset, ["BarValue"] = bar.Value,
                        ["ClockDuringNativeRequests"] = scrollDragFrame is not null, ["Passed"] = true
                    });
                }
                if (pages.Count == 0) throw new InvalidOperationException("No page genuinely overflowed.");
                BeginSpotlightScrollDrag(913, false);
                if (scrollDragFrame is not null) throw new InvalidOperationException("Track-only input started a frame clock.");
                BeginSpotlightScrollDrag(913, true);
                long before = scrollDragFrameTicks;
                await Task.Delay(100);
                long activeTicks = scrollDragFrameTicks - before;
                if (activeTicks <= 0) throw new InvalidOperationException("Production drag clock did not tick.");
                EndSpotlightScrollDrag(914);
                if (scrollDragFrame is null) throw new InvalidOperationException("Foreign pointer ended the clock.");
                RequestEndSpotlightScrollDrag(913);
                long after = scrollDragFrameTicks;
                await Task.Delay(100);
                if (scrollDragFrame is not null || spotlightDragPointer is not null || scrollDragFrameTicks != after)
                    throw new InvalidOperationException("Production drag clock remained active after end.");
                result["SyntheticClockLifecyclePassed"] = true;
                result["SyntheticActiveClockTicks"] = activeTicks;
                result["IdleClockTicksAfterEnd"] = scrollDragFrameTicks - after;
                result["Passed"] = true;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                result["Passed"] = false; result["Error"] = error.ToString(); Environment.ExitCode = 1;
            }
            finally
            {
                ResetCardSpotlights();
                await File.WriteAllTextAsync(destination, result.ToJsonString());
                await ShutdownSettingsWindowAsync(); Application.Current.Exit();
            }
        });
    }

    private static IEnumerable<DependencyObject> DescendantsForScrollProbe(DependencyObject owner)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(owner); index++)
        {
            var child = VisualTreeHelper.GetChild(owner, index);
            yield return child;
            foreach (var descendant in DescendantsForScrollProbe(child)) yield return descendant;
        }
    }
}
