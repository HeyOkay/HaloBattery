using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // CLI-only native test. It bypasses tray admission via existing fixture mode,
    // so it can test this UI while a normal tray copy remains untouched. It never
    // uses input, activation, screen capture, providers or a real user profile.
    private void MaybeStartToolTipFixtureProbe()
    {
        var args = Environment.GetCommandLineArgs();
        int fixtureAt = Array.IndexOf(args, "--fixture-state");
        int outputAt = Array.IndexOf(args, "--tooltip-probe-output");
        if (fixtureAt < 0 || outputAt < 0 || fixtureAt + 1 >= args.Length || outputAt + 1 >= args.Length ||
            !FeatureVerificationGuard.Allowed) return;
        string fixture = Path.GetFullPath(args[fixtureAt + 1]);
        string destination = Path.GetFullPath(args[outputAt + 1]);
        string prefix = Path.GetDirectoryName(fixture)! + Path.DirectorySeparatorChar;
        if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || Path.GetExtension(destination) != ".json")
            throw new InvalidDataException("Tooltip probe output must be a JSON file inside its fixture directory.");
        DispatcherQueue.TryEnqueue(async () =>
        {
            var checks = new JsonArray();
            var result = new JsonObject
            {
                ["Pid"] = Environment.ProcessId, ["Exe"] = Environment.ProcessPath,
                ["ComputerUse"] = false, ["InputInjection"] = false, ["ScreenCapture"] = false,
                ["ConfiguredDelayMs"] = SettingsToolTipPolicy.HoverDelayMilliseconds, ["Checks"] = checks
            };
            try
            {
                for (int attempt = 0; attempt < 240 && (pagesInitializing || !root.IsLoaded || !AppWindow.IsVisible); attempt++)
                    await Task.Delay(25);
                RequireToolTipCheckWindow();
                await CheckToolTipsForFeatureAsync(new() { ["action"] = "rail", ["expanded"] = false });
                var targets = State.Pages.Select(page => "nav:" + page.Id)
                    .Concat(new[] { "footer:kofi", "footer:discord", "rail:toggle" });
                foreach (string target in targets)
                {
                    var elapsed = System.Diagnostics.Stopwatch.StartNew();
                    var state = await CheckToolTipsForFeatureAsync(new() { ["action"] = "hover", ["target"] = target });
                    var selected = state["Selected"]!.AsObject();
                    var bounds = selected["TipBoundsRootDIP"]!.AsObject();
                    if (selected["TipOpen"]?.GetValue<bool>() != true || bounds["Measured"]?.GetValue<bool>() != true)
                        throw new InvalidOperationException("Native hover did not create an arranged tooltip: " + selected.ToJsonString());
                    var icon = selected["GlyphBoundsRootDIP"]!.AsObject();
                    var button = selected["OwnerBoundsRootDIP"]!.AsObject();
                    double centreError = (bounds["CenterY"]!.GetValue<double>() - icon["CenterY"]!.GetValue<double>()) * Scale;
                    double gap = (bounds["X"]!.GetValue<double>() - button["X"]!.GetValue<double>() - button["Width"]!.GetValue<double>()) * Scale;
                    if (selected["TipOpen"]?.GetValue<bool>() != true || selected["Placement"]?.GetValue<string>() != "Right" ||
                        selected["NativeAutomaticTipOnButton"]?.GetValue<bool>() != false ||
                        bounds["Measured"]?.GetValue<bool>() != true || Math.Abs(centreError) > 1.01 || Math.Abs(gap - 4 * Scale) > 1.01)
                        throw new InvalidOperationException("Fixed-anchor hover check failed: " + target + "; " + selected.ToJsonString());
                    checks.Add((JsonNode)new JsonObject
                    {
                        ["Target"] = target, ["Language"] = State.Language, ["Scale"] = Scale,
                        ["CentreErrorPhysicalPx"] = centreError, ["ButtonGapPhysicalPx"] = gap,
                        ["HoverAndSettleElapsedMs"] = elapsed.Elapsed.TotalMilliseconds,
                        ["Selected"] = selected.DeepClone(), ["Passed"] = true
                    });
                    await CheckToolTipsForFeatureAsync(new() { ["action"] = "leave", ["target"] = target });
                    if (SettingsTip(ResolveToolTipCheckTarget(target).Owner)?.IsOpen == true)
                        throw new InvalidOperationException("Tooltip remained open after leave: " + target);
                }
                var cancelOwner = ResolveToolTipCheckTarget("nav:devices").Owner;
                var registration = controlToolTips.GetValue(cancelOwner, _ => throw new InvalidOperationException("Missing registration"));
                var pending = registration.BeginHoverAsync();
                registration.CancelHover();
                await pending;
                if (SettingsTip(cancelOwner)?.IsOpen == true) throw new InvalidOperationException("Cancelled hover reopened.");
                var expandedState = await CheckToolTipsForFeatureAsync(new() { ["action"] = "rail", ["expanded"] = true });
                if (expandedState["Navigation"]!.AsArray().Any(item => item!["HasTip"]!.GetValue<bool>()))
                    throw new InvalidOperationException("Expanded navigation has a redundant tooltip.");
                var toggle = await CheckToolTipsForFeatureAsync(new() { ["action"] = "hover", ["target"] = "rail:toggle" });
                if (toggle["Selected"]!["TipOpen"]?.GetValue<bool>() != true || toggle["Selected"]!["Placement"]?.GetValue<string>() != "Right")
                    throw new InvalidOperationException("Collapse navigation tooltip failed.");
                registration.CancelHover();
                activeRailToolTip?.CancelHover();
                await CheckToolTipDismissalForFixtureAsync(result);
                result["Passed"] = true;
                result["ExpandedLabelsAbsent"] = true;
                result["ToggleBothStates"] = true;
                result["CancelledHoverStaysClosed"] = true;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                result["Passed"] = false;
                result["Error"] = error.ToString();
                Environment.ExitCode = 1;
            }
            finally
            {
                await File.WriteAllTextAsync(destination, result.ToJsonString());
                activeRailToolTip?.CancelHover();
                await ShutdownSettingsWindowAsync();
                Application.Current.Exit();
            }
        });
    }

    private async Task CheckToolTipDismissalForFixtureAsync(JsonObject result)
    {
        // Exercise production lifetime methods, not OS input injection. Geometry
        // tests alone cannot detect a manual tooltip stranded after a missed exit.
        await CheckToolTipsForFeatureAsync(new() { ["action"] = "rail", ["expanded"] = false });
        var owner = ResolveToolTipCheckTarget("nav:devices").Owner;
        var registration = controlToolTips.GetValue(owner, _ => throw new InvalidOperationException("Missing registration"));
        var tip = SettingsTip(owner)!;
        var checks = new JsonArray();
        async Task Open()
        {
            await registration.BeginHoverAsync();
            if (!tip.IsOpen) throw new InvalidOperationException("Dismissal test could not reopen tooltip.");
        }
        void Closed(string name)
        {
            if (tip.IsOpen || activeRailToolTip is not null) throw new InvalidOperationException("Tooltip remained active: " + name);
            checks.Add((JsonNode)new JsonObject { ["Case"] = name, ["Passed"] = true });
        }
        await Open();
        registration.ObservePointer(new Point(owner.ActualWidth / 2, owner.ActualHeight / 2));
        if (!tip.IsOpen) throw new InvalidOperationException("Motion inside owner dismissed tooltip.");
        registration.ObservePointer(new Point(owner.ActualWidth + 1, owner.ActualHeight / 2));
        Closed("root-motion-outside-without-owner-exit");
        // Re-enter before the previous native close transition finishes.
        await Open();
        DismissRailToolTip();
        Closed("root-input-dismissal");
        var pending = registration.BeginHoverAsync();
        DismissRailToolTip();
        await pending;
        Closed("root-exit-cancels-pending-entry");
        await Open();
        var nativeClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNativeClosed(object sender, RoutedEventArgs args) => nativeClosed.TrySetResult();
        tip.Closed += OnNativeClosed;
        try
        {
            tip.IsOpen = false;
            await nativeClosed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally { tip.Closed -= OnNativeClosed; }
        Closed("native-close-retires-entry-session");
        await Open();
        if (!tip.IsOpen) throw new InvalidOperationException("Native close blocked a later entry.");
        registration.CancelHover();
        Closed("reopen-after-native-close");
        result["DismissalChecks"] = checks;
        result["PointerExitAuthoritative"] = true;
        result["PhysicalPointerInputUsed"] = false;
    }

    // Explicit isolated-profile QA only. No input, activation, focus, external
    // HWND target, URLs, provider commands, or production tooltip changes.
    internal async Task<JsonObject> CheckToolTipsForFeatureAsync(JsonObject req)
    {
        RequireToolTipCheckWindow();
        string action = req["action"]?.GetValue<string>() ?? "snapshot";
        if (action is not ("snapshot" or "rail" or "show" or "hide" or "hover" or "leave"))
            throw new ArgumentException("Unknown tooltip check action.");
        bool? desiredRail = action == "rail"
            ? req["expanded"]?.GetValue<bool>() ?? throw new ArgumentException("Rail requires expanded.") : null;
        string? page = req["page"]?.GetValue<string>();
        if (page is not null && !State.Pages.Any(item => item.Id == page))
            throw new ArgumentException("Unknown Settings page.");
        string? target = req["target"]?.GetValue<string>();
        if (action is "show" or "hover" or "leave" && target is null) throw new ArgumentException("Opening requires an allowlisted target.");
        // Validate target syntax/catalog admission before any requested navigation.
        if (target is not null) ValidateToolTipCheckTarget(target);
        if (page is not null && page != current)
        {
            Navigate(page, false);
            root.UpdateLayout();
            await Task.Delay(50);
            RequireToolTipCheckWindow();
        }
        if (action == "rail")
        {
            if (expanded != desiredRail!.Value) ToggleRail();
            await Task.Delay(350);
            RequireToolTipCheckWindow();
            root.UpdateLayout();
        }
        root.UpdateLayout();
        var nativeBefore = ToolTipCheckNativeWindows();
        bool opened = false;
        if (action == "show")
        {
            CloseToolTipsForCheck();
            var owner = ResolveToolTipCheckTarget(target!).Owner;
            // Expanded navigation deliberately has no attached tip. Never
            // synthesize one, enable one, or change its placement for this QA.
            if (SettingsTip(owner) is ToolTip tip && tip.IsEnabled && owner.IsLoaded)
            {
                tip.IsOpen = true;
                opened = true;
                await Task.Delay(150);
                RequireToolTipCheckWindow();
                root.UpdateLayout();
            }
        }
        else if (action == "hover")
        {
            CloseToolTipsForCheck();
            var owner = ResolveToolTipCheckTarget(target!).Owner;
            if (!controlToolTips.TryGetValue(owner, out var registration)) throw new InvalidOperationException("No tooltip registration.");
            // Same delayed/cancellable path used by the real PointerEntered.
            // No synthetic pointer, focus or ToolTip.IsOpen shortcut.
            await registration.BeginHoverAsync();
            await Task.Delay(50);
            RequireToolTipCheckWindow();
            opened = SettingsTip(owner)?.IsOpen == true;
        }
        else if (action == "leave")
        {
            var owner = ResolveToolTipCheckTarget(target!).Owner;
            if (controlToolTips.TryGetValue(owner, out var registration)) registration.CancelHover();
            await Task.Delay(50);
        }
        else if (action == "hide")
        {
            if (target is null) CloseToolTipsForCheck();
            else if (SettingsTip(ResolveToolTipCheckTarget(target).Owner) is ToolTip tip) tip.IsOpen = false;
            await Task.Delay(150);
            RequireToolTipCheckWindow();
        }
        var navigation = new JsonArray();
        foreach (var id in navigationPageIds)
            if (navigationGlyphs.TryGetValue(id, out var item))
                navigation.Add((JsonNode)ToolTipCheckItem("nav:" + id, item.Button, item.Glyph));
        var footer = new JsonArray();
        for (int i = 0; i < Math.Min(2, linkButtons.Count); i++)
            footer.Add((JsonNode)ToolTipCheckItem(i == 0 ? "footer:kofi" : "footer:discord", linkButtons[i].Button, linkButtons[i].Glyph));
        var controls = new JsonArray();
        foreach (var control in ToolTipCheckControls().Take(256))
            controls.Add((JsonNode)ToolTipCheckItem("control", control, null));
        var settingsHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var origin = new ToolTipQaPoint();
        bool originRead = ToolTipQaClientToScreen(settingsHandle, ref origin);
        int originError = originRead ? 0 : Marshal.GetLastWin32Error();
        JsonObject? selected = null;
        if (target is not null)
        {
            var item = ResolveToolTipCheckTarget(target);
            selected = ToolTipCheckItem(target, item.Owner, item.Glyph);
        }
        return new()
        {
            ["Action"] = action, ["RequestedTarget"] = target, ["RequestedOpenAttempted"] = opened,
            ["Pid"] = Environment.ProcessId, ["Hwnd"] = settingsHandle.ToInt64(), ["Scale"] = Scale,
            ["Language"] = State.Language, ["Page"] = current, ["Expanded"] = expanded,
            ["Navigation"] = navigation, ["Footer"] = footer, ["Controls"] = controls, ["Selected"] = selected,
            ["NavigationToggle"] = hamburger is { Content: FrameworkElement toggleGlyph } ? ToolTipCheckItem("rail:toggle", hamburger, toggleGlyph) : null,
            ["HoverDelayMilliseconds"] = SettingsToolTipPolicy.HoverDelayMilliseconds,
            ["ClientOriginScreenPixels"] = originRead ? new JsonObject { ["X"] = origin.X, ["Y"] = origin.Y } : null,
            ["ClientOriginError"] = originRead ? null : "ClientToScreen failed: " + originError,
            ["NativeWindowsBefore"] = nativeBefore, ["NativeWindows"] = ToolTipCheckNativeWindows(),
            ["GeometryNote"] = "DIP transforms and own-PID visible HWND screen pixels are separate measurements. A failed popup-to-root transform is recorded, never a centering pass. Native popup classification requires matching actual bounds/capture."
        };
    }

    private void RequireToolTipCheckWindow()
    {
        RequireFeatureQa();
        if (IsClosingSettings || IsSettingsWindowHidden || pageContentUnloaded || !AppWindow.IsVisible)
            throw new InvalidOperationException("Settings must be visible for tooltip checks.");
    }

    private void ValidateToolTipCheckTarget(string target)
    {
        if (target.StartsWith("nav:", StringComparison.Ordinal) && State.Pages.Any(page => page.Id == target[4..])) return;
        if (target is "footer:kofi" or "footer:discord") return;
        if (target == "rail:toggle") return;
        if (target.StartsWith("control:", StringComparison.Ordinal) && State.Labels.ContainsKey(target[8..])) return;
        throw new ArgumentException("Target must be nav:<page>, footer:kofi/discord, or control:<existing label key>.");
    }

    private (FrameworkElement Owner, FrameworkElement? Glyph) ResolveToolTipCheckTarget(string target)
    {
        ValidateToolTipCheckTarget(target);
        if (target == "rail:toggle" && hamburger is { Content: FrameworkElement toggleGlyph }) return (hamburger, toggleGlyph);
        if (target.StartsWith("nav:", StringComparison.Ordinal) && navigationGlyphs.TryGetValue(target[4..], out var navItem))
            return (navItem.Button, navItem.Glyph);
        if (target.StartsWith("footer:", StringComparison.Ordinal))
        {
            int index = target == "footer:kofi" ? 0 : 1;
            if (index >= linkButtons.Count) throw new InvalidOperationException("Footer is not loaded.");
            return (linkButtons[index].Button, linkButtons[index].Glyph);
        }
        if (target.StartsWith("control:", StringComparison.Ordinal))
        {
            var matches = ToolTipCheckControls().Where(control => AutomationProperties.GetName(control) == State.Labels[target[8..]])
                .Take(2).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Expected exactly one current named control for " + target);
            return (matches[0], null);
        }
        throw new InvalidOperationException("Navigation target is not loaded.");
    }

    private void CloseToolTipsForCheck()
    {
        var owners = ToolTipCheckControls().Concat(linkButtons.Select(item => (FrameworkElement)item.Button))
            .Concat(navigationGlyphs.Values.Select(item => (FrameworkElement)item.Button)).Distinct();
        foreach (var owner in owners)
        {
            if (controlToolTips.TryGetValue(owner, out var registration)) registration.CancelHover();
            else if (ToolTipService.GetToolTip(owner) is ToolTip tip) tip.IsOpen = false;
        }
    }

    private IEnumerable<FrameworkElement> ToolTipCheckControls()
    {
        foreach (var control in SettingsParityControls()) yield return control;
        // The existing parity iterator intentionally omits editors. Include only
        // named TextBoxes for coverage; never edit their text or request focus.
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        for (int visited = 0; pending.TryDequeue(out var node) && visited < 8192; visited++)
        {
            if (node is TextBox or GridViewItem) yield return (FrameworkElement)node;
            for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                pending.Enqueue(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i));
        }
    }

    private JsonObject ToolTipCheckItem(string id, FrameworkElement owner, FrameworkElement? glyph)
    {
        var tip = SettingsTip(owner);
        var result = new JsonObject
        {
            ["Target"] = id, ["AutomationName"] = AutomationProperties.GetName(owner),
            ["ControlType"] = owner.GetType().Name, ["ContentText"] = owner is ContentControl { Content: string label } ? label : null,
            ["OwnerLoaded"] = owner.IsLoaded, ["OwnerVisible"] = owner.Visibility == Visibility.Visible,
            ["OwnerActualSize"] = new JsonObject { ["Width"] = owner.ActualWidth, ["Height"] = owner.ActualHeight },
            ["OwnerBoundsRootDIP"] = ToolTipCheckBounds(owner, root),
            ["GlyphBoundsOwnerDIP"] = glyph is null ? null : ToolTipCheckBounds(glyph, owner),
            ["GlyphBoundsRootDIP"] = glyph is null ? null : ToolTipCheckBounds(glyph, root),
            ["HasTip"] = tip is not null, ["TipContent"] = tip?.Content as string,
            ["TipEnabled"] = tip?.IsEnabled, ["TipOpen"] = tip?.IsOpen,
            ["Placement"] = tip?.Placement.ToString(), ["PlacementRect"] = tip?.PlacementRect is Rect rect ? ToolTipCheckRect(rect) : null,
            ["HorizontalOffset"] = tip?.HorizontalOffset, ["VerticalOffset"] = tip?.VerticalOffset,
            ["TipCornerRadius"] = tip?.CornerRadius.TopLeft, ["TipFontFamily"] = tip?.FontFamily.Source,
            ["NativeAutomaticTipOnButton"] = ToolTipService.GetToolTip(owner) is ToolTip,
            ["NonInteractiveAnchorLoaded"] = controlToolTips.TryGetValue(owner, out var registration) && registration.AnchorLoaded,
            ["TipActualSize"] = tip is null ? null : new JsonObject { ["Width"] = tip.ActualWidth, ["Height"] = tip.ActualHeight },
            ["TipBoundsRootDIP"] = tip is { IsOpen: true } ? ToolTipCheckBounds(tip, root) : new JsonObject { ["Measured"] = false, ["Error"] = "Tooltip is absent or closed." }
        };
        return result;
    }

    private static JsonObject ToolTipCheckRect(Rect r) => new()
    {
        ["X"] = r.X, ["Y"] = r.Y, ["Width"] = r.Width, ["Height"] = r.Height,
        ["CenterX"] = r.X + r.Width / 2, ["CenterY"] = r.Y + r.Height / 2
    };

    private static JsonObject ToolTipCheckBounds(FrameworkElement element, UIElement relativeTo)
    {
        try
        {
            if (!element.IsLoaded || element.ActualWidth <= 0 || element.ActualHeight <= 0)
                return new() { ["Measured"] = false, ["Error"] = "Element is not arranged/loaded." };
            var bounds = element.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            var result = ToolTipCheckRect(bounds);
            result["Measured"] = true;
            return result;
        }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        {
            string message = error.GetType().Name + ": " + error.Message;
            return new() { ["Measured"] = false, ["Error"] = message.Length > 256 ? message[..256] : message };
        }
    }

    private static JsonObject ToolTipCheckNativeWindows()
    {
        var windows = new JsonArray();
        string? error = null;
        bool truncated = false;
        ToolTipQaEnumProc callback = (handle, _) =>
        {
            try
            {
                uint thread = ToolTipQaGetWindowThreadProcessId(handle, out uint pid);
                if (pid != (uint)Environment.ProcessId || !ToolTipQaIsWindowVisible(handle)) return true;
                if (windows.Count >= 128) { truncated = true; return false; }
                var name = new StringBuilder(256);
                int length = ToolTipQaGetClassName(handle, name, name.Capacity);
                bool measured = ToolTipQaGetWindowRect(handle, out var rect);
                string className = name.ToString();
                windows.Add((JsonNode)new JsonObject
                {
                    ["Hwnd"] = handle.ToInt64(), ["Pid"] = pid, ["ThreadId"] = thread,
                    ["ClassName"] = className, ["ClassRead"] = length > 0,
                    ["PopupClassHintOnly"] = className.Contains("Popup", StringComparison.OrdinalIgnoreCase) || className.Contains("ToolTip", StringComparison.OrdinalIgnoreCase),
                    ["BoundsMeasured"] = measured,
                    ["BoundsScreenPixels"] = measured ? ToolTipCheckRect(new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)) : null
                });
                return true;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException and not StackOverflowException)
            { error = failure.GetType().Name; return false; }
        };
        bool enumerated = ToolTipQaEnumWindows(callback, 0);
        if (!enumerated && !truncated && error is null) error = "EnumWindows failed: " + Marshal.GetLastWin32Error();
        return new() { ["Windows"] = windows, ["Truncated"] = truncated, ["Error"] = error, ["OwnPidOnly"] = true };
    }

    [StructLayout(LayoutKind.Sequential)] private struct ToolTipQaRect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct ToolTipQaPoint { internal int X, Y; }
    [return: MarshalAs(UnmanagedType.Bool)] private delegate bool ToolTipQaEnumProc(nint handle, nint parameter);
    [DllImport("user32.dll", EntryPoint = "EnumWindows", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ToolTipQaEnumWindows(ToolTipQaEnumProc callback, nint parameter);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint ToolTipQaGetWindowThreadProcessId(nint handle, out uint pid);
    [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ToolTipQaIsWindowVisible(nint handle);
    [DllImport("user32.dll", EntryPoint = "GetWindowRect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ToolTipQaGetWindowRect(nint handle, out ToolTipQaRect rect);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ToolTipQaGetClassName(nint handle, StringBuilder name, int maximum);
    [DllImport("user32.dll", EntryPoint = "ClientToScreen", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ToolTipQaClientToScreen(nint handle, ref ToolTipQaPoint point);
}
