using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Shell;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

internal sealed class TaskbarWidget : IDisposable
{
    private const string ClassName = "HaloBattery.OneRing";
    private const uint LayeredToolNoActivate = 0x80000 | 0x80 | 0x08000000;
    private static readonly WndProc Procedure = WindowProcedure;
    private static readonly EventProc OnForeground = (_, _, _, _, _, _, _) => instance?.OnFocusChange();
    private static TaskbarWidget? instance;
    private readonly nint foregroundHook;
    private readonly nint controller;
    private nint window, parent;
    private readonly WidgetClocks clocks;
    private readonly Action<Action> post;
    private bool measuring, measured;
    private double nextMeasure;
    private int? buttonsRight;
    private int free;
    private readonly WidgetGlyphs glyphs = new();
    private readonly WidgetMotion motion = new();
    private readonly WidgetTooltip tooltip;
    private readonly Func<DeviceStatus, WidgetIcon?> iconFor;
    private WidgetPopup popup;
    private readonly Action<string, TrayAnchor, TrayClickAction, bool> click;
    private readonly Action<string[]> saveOrder;
    private readonly bool noAnimation;
    private bool showAll;
    private int pointerX;
    private uint pressedButton;
    private readonly TrayClickPolicy clicks = new();
    private WidgetDrag? drag;
    private WidgetReorderMotion? reorder;
    private DeviceStatus[]? deferred;
    private DeviceStatus[] devices = [], ordered = [];
    private WidgetTaskbar? location;
    private WidgetLayout grid;
    private WidgetSurface? surface;
    private int sizeDip, count, strip, hover = -1, pressed = -1;
    private WidgetHighlight[] highlights = [];
    private double nextSample;
    private bool light, transparent, animate, visible, tracking, dirty = true;
    private int? previewSlot;
    private bool? previewLight;
    private long frames;
    private int chargeFrame = -1;
    // #962: the Diagnostics section, published for the tray thread.
    private WidgetLocateReport locateReport;
    private WidgetPlan lastPlan;
    private bool narrow;
    private readonly WidgetReportCache<(WidgetLocateOutcome, WidgetPlan, bool, WidgetWindowKind, bool, bool, int?)> report = new();
    private static double Now => Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency;

    internal TaskbarWidget(TrayOptions options, Action<Action> post, Func<DeviceStatus, WidgetIcon?> iconFor,
        Func<DeviceStatus?, string> tooltipFor,
        Action<string, TrayAnchor, TrayClickAction, bool> click, Action<string[]> saveOrder)
    {
        this.post = post;
        sizeDip = options.WidgetSizeDip;
        noAnimation = options.NoAnimation;
        this.iconFor = iconFor;
        this.click = click;
        this.saveOrder = saveOrder;
        clocks = new(post, () => Frame(Now), StackChild, () => GetForegroundWindow() == parent, () => Now);
        var cls = NativeSurfaceCursor.WindowClass(ClassName, Procedure, 0);
        if (RegisterClassW(ref cls) == 0 && Marshal.GetLastWin32Error() != 1410) throw new Win32Exception();
        // A hidden controller keeps the refresh timer alive across Explorer restarts.
        controller = CreateWindowExW(LayeredToolNoActivate, ClassName, "One Ring Controller",
            0x80000000, 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0);
        if (controller == 0) throw new Win32Exception();
        tooltip = new(controller, tooltipFor);
        instance = this;
        foregroundHook = SetWinEventHook(3, 3, 0, OnForeground, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
        if (SetTimer(controller, 1, 200, 0) == 0) { Dispose(); throw new Win32Exception(); }
    }

    internal void Update(IReadOnlyList<DeviceStatus> statuses, int sizeDip, string animation,
        bool showAll, IReadOnlyList<string> order)
    {
        var next = WidgetLayout.Order(statuses, showAll ? order : null);
        motion.Animation = WidgetMotion.ParseAnimation(animation);
        // A poll finishing while the button is down must not move its target.
        if (pressed >= 0 && this.showAll == showAll && this.sizeDip == sizeDip)
        {
            deferred = next;
            return;
        }

        CancelPress();
        if (this.showAll != showAll)
        {
            clicks.Reset();
            reorder = null;
            motion.ResetArrivals();
            motion.Update(Now, false, false, false, false, count);
            Array.Clear(highlights);
            tooltip.Clear();
            nextSample = 0;
        }
        this.showAll = showAll;
        this.sizeDip = sizeDip;
        deferred = next;
        Refresh();
    }

    private void MeasureButtons(WidgetTaskbar bar, double now)
    {
        if (measuring || now < nextMeasure) return;
        measuring = true;
        nextMeasure = now + (motion.Expanded && !showAll ? 1000 : 5000);
        _ = Task.Run(() =>
        {
            int? edge = null;
            try { edge = WidgetTaskButtons.RightEdge(bar); }
            catch (Exception error) { TrayTrace.Log("Taskbar buttons: " + error.Message); }
            post(() =>
            {
                measuring = false;
                if (instance != this || location != bar || measured && edge == buttonsRight) return;
                measured = true;
                buttonsRight = edge;
                nextSample = 0;
                Refresh();
            });
        });
    }

    private void OnFocusChange()
    {
        if (!visible || window == controller) return;
        post(() =>
        {
            if (instance != this || !visible || window == controller || location is not { } bar) return;
            clocks.Focus(() => NativeAnimationClock.RefreshRateAt(bar.Right, bar.Top).UsedHz);
        });
    }

    // Follow Explorer during focus transitions without repainting the rings.
    private bool StackChild()
    {
        if (visible && window != controller && location is { } bar)
            bar.StackChild(window);
        return visible;
    }

    private void Attach(WidgetTaskbar bar)
    {
        if (parent == bar.Shell && window != 0) return;
        CancelPress();
        if (window != 0 && window != controller) DestroyWindow(window);
        if (window == controller && visible) ShowWindow(controller, 0);
        Track(false);
        visible = tracking = false;
        parent = bar.Shell;
        // WS_CHILD | WS_CLIPSIBLINGS. Only the widget is a child. Explorer's
        // controls are untouched and receive no parent notifications.
        window = CreateWindowExW(LayeredToolNoActivate | 0x0004, ClassName, "HaloBattery One Ring",
            0x44000000, 0, 0, 1, 1, parent, 0, GetModuleHandleW(null), 0);
        if (window == 0) window = controller; // Fallback when child creation is blocked.
        dirty = true;
    }

    private void Refresh()
    {
        RefreshLayout();
        Describe(Now);
    }

    // #962 review: formatted on the caller's thread from what this thread
    // last published, with its age on the same clock; no call into this thread.
    internal IReadOnlyList<string> Report => report.Lines(Now);

    // #962: the Diagnostics "Taskbar widget" section, rebuilt on this thread
    // from what the last refresh computed: at once when the outcome changes,
    // otherwise at most every 2 s, and not at all while the widget rests on a
    // parked auto-hide bar. Every call still records the check (review).
    private void Describe(double now)
    {
        var kind = window == 0 ? WidgetWindowKind.None
            : window == controller ? WidgetWindowKind.TopLevel : WidgetWindowKind.Child;
        var key = (locateReport.Outcome, lastPlan, narrow, kind, visible, measured, buttonsRight);
        bool resting = lastPlan == WidgetPlan.Rest;
        if (!report.Due(key, resting, now)) return;
        var (classic, above) = WidgetTaskbar.Inspect(kind == WidgetWindowKind.Child ? window : 0);
        report.Publish(key, new WidgetDiagnosis(locateReport, lastPlan, narrow, kind, visible,
            kind == WidgetWindowKind.None ? default : Bounds(window), classic, above, measured, buttonsRight).Lines(), resting, now);
    }

    private void RefreshLayout()
    {
        DeviceStatus[]? previous = null;
        if (pressed < 0 && deferred is not null)
        {
            previous = devices;
            devices = ordered = deferred;
            deferred = null;
            tooltip.Invalidate();
            dirty = true;
        }
        double now = Now;
        var located = WidgetTaskbar.Locate(out var state, out locateReport);
        var plan = located is { } held
            ? WidgetTaskbar.Plan(state, window != controller, visible, location == held)
            : WidgetPlan.Hide;
        lastPlan = plan;
        narrow = false;
        bool revealed = state == WidgetBarState.Revealed;
        if (plan == WidgetPlan.Rest)
        {
            // #955 review: the bar is parked off screen. Keep the rendered
            // child attached, but stop the charging pulse, hover, the
            // animation and stacking clocks until the bar moves again. A
            // list applied above is never observed here, so end the arrival
            // preview too: the first frame after the reveal draws `ordered`.
            CancelPress();
            tooltip.Clear();
            Track(false);
            clocks.Rest();
            motion.Rest(now, count, showAll);
            devices = ordered;
            reorder = null;
            hover = -1;
            dirty = true;
            return;
        }
        bool restack = clocks.Wake();
        if (plan == WidgetPlan.Hide) located = null;
        if (located is not { } bar)
        {
            CancelPress();
            tooltip.Clear();
            if (visible) ShowWindow(window, 0);
            visible = false;
            Track(false);
            location = null;
            reorder = null;
            clocks.Animation.Stop();
            motion.ResetArrivals();
            devices = ordered;
            motion.Update(now, false, false, false, false, count);
            hover = -1;
            Array.Clear(highlights);
            return;
        }

        Attach(bar);
        if (location != bar)
        {
            measured = false;
            buttonsRight = null;
            nextMeasure = 0;
        }
        // Explorer's buttons and backdrop are only read on a fully revealed bar.
        if (revealed) MeasureButtons(bar, now);
        var layout = WidgetLayout.Measure(sizeDip, bar.Dpi, bar.Height);
        narrow = bar.Right < layout.Pitch;
        if (bar.Right < layout.Pitch)
        {
            CancelPress();
            tooltip.Clear();
            Track(false);
            clocks.Animation.Stop();
            // #955 review: like a parked bar, this skips ObserveDevices for a
            // list applied above; don't let an old preview outlive it, nor a
            // reorder that never saw the new keys.
            motion.Rest(now, count, showAll);
            devices = ordered;
            reorder = null;
            location = null;
            ShowWindow(window, 0);
            visible = false;
            return;
        }
        count = Math.Clamp(devices.Length, 1, bar.Right / layout.Pitch);
        if (highlights.Length != count) Array.Resize(ref highlights, count);
        int width = Math.Min(bar.Right, count * layout.Pitch + layout.Fade);
        if (location != bar || grid != layout || surface?.Width != width)
        {
            CancelPress();
            if (surface?.Width != width || surface.Height != bar.Height)
            {
                var next = new WidgetSurface(width, bar.Height);
                surface?.Dispose();
                surface = next;
            }
            tooltip.Clear();
            reorder = null;
            grid = layout;
            location = bar;
            strip = grid.Pitch;
            dirty = true;
            nextSample = 0;
        }
        if (revealed && now >= nextSample)
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            bool wasLight = light;
            int previousFree = free;
            light = previewLight ?? key?.GetValue("SystemUsesLightTheme") is 1;
            transparent = key?.GetValue("EnableTransparency") is not 0;
            animate = !noAnimation && AnimationsEnabled();
            // The permanent strip needs a clean texture before its first paint.
            free = previewLight.HasValue || showAll && !measured ? 0
                : !measured ? width : bar.Right - (buttonsRight ?? bar.Right);
            if (free < width)
                surface!.Sample(bar.Right - width, bar.Top, light, transparent, previewLight.HasValue,
                    grid.Inset, !visible || motion.Progress == 0 && !motion.Expanded);
            nextSample = now + (transparent ? 1000 : 3000);
            tooltip.RefreshStyle(light, transparent);
            dirty |= free < width || previousFree != free || light != wasLight;
        }
        if (previous is not null)
        {
            now = Now;
            bool added = motion.ObserveDevices(now, previous, devices, count, showAll, animate);
            if (added && showAll && animate && previous.Length > 0 && reorder is null)
            {
                // Start existing neighbors from their old positions as a saved slot fills.
                reorder = new();
                reorder.Update(now, previous, previous.Length, grid.Pitch, null);
            }
        }
        if (window == controller) bar.Stack(window);
        else bar.StackChild(window);
        Frame(now);
        if (!visible)
        {
            SetWindowPos(window, 0, 0, 0, 0, 0, 0x0057); // SHOWWINDOW, NOACTIVATE, preserve Z and bounds
            visible = true;
        }
        // Resume the Explorer follow a parked bar cut short or skipped.
        if (restack)
            clocks.Focus(() => NativeAnimationClock.RefreshRateAt(bar.Right, bar.Top).UsedHz);
    }

    internal void SetPopup(WidgetPopup next)
    {
        popup = next;
        dirty = true;
        Frame(Now);
    }

    private bool IsHighlighted(int slot) => slot == HighlightedSlot ||
        (slot < devices.Length && popup.Highlights(devices[slot].Key));

    // A held button only lights up while the pointer is over its original slot.
    private int HighlightedSlot => drag is { Active: true } ? drag.Target
        : pressed < 0 || pressed == hover ? hover : -1;

    private void Frame(double now)
    {
        // Pointer and popup messages reach a resting child too; the next
        // refresh tick that sees the bar move draws again.
        if (window == 0 || clocks.Resting || location is not { } bar || surface is null) return;
        GetCursorPos(out var cursor);
        int x = bar.Right - 1 - cursor.X, y = cursor.Y - bar.Top;
        if (previewSlot is int slot)
        {
            x = slot < 0 ? -1000 : slot * grid.Pitch + grid.Pitch / 2;
            y = grid.Height / 2;
        }
        pointerX = x;
        int hit = grid.Hit(x, y, showAll ? grid.Pitch * count : strip);
        bool over = hit >= 0 && (previewSlot.HasValue || WindowFromPoint(cursor) == window);
        double before = motion.Progress;
        if (over && !motion.Expanded) nextMeasure = 0;
        bool blocked = popup.Pinned;
        dirty |= motion.Arriving || motion.RevealingMore; // Include the final, fully visible frame.
        motion.Update(now, over, grid.Safe(x, y, strip), blocked, animate, count, showAll);
        var displayed = motion.PreviewOrder ?? ordered;
        if (devices != displayed)
        {
            devices = displayed;
            tooltip.Invalidate();
            dirty = true;
        }
        if (!over) hit = -1;
        if (hit != hover)
        {
            if (hover < 0 && hit >= 0 && !previewSlot.HasValue)
            {
                var leave = new TRACKMOUSEEVENT { Size = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), Flags = 2, Window = window };
                TrackMouseEvent(ref leave);
            }
            hover = hit;
            dirty = true;
        }
        if (pressed >= 0 && (!over || drag is not null && (blocked || !previewSlot.HasValue && GetKeyState(0x1B) < 0)))
            CancelPress();
        else if (drag is not null)
            dirty |= drag.Move(x, hover, Math.Max(1, grid.Radius));
        if (showAll && animate && drag is { Active: true }) reorder ??= new();
        if (reorder is not null)
        {
            bool wasMoving = reorder.Moving;
            reorder.Update(now, devices, count, grid.Pitch, drag);
            dirty |= wasMoving || reorder.Moving || !animate;
            if (!animate || !reorder.Moving && drag is not { Active: true }) reorder = null;
        }
        if (blocked || pressed >= 0 || hover >= count) tooltip.Clear();
        else tooltip.Update(now, hover, hover >= 0 && hover < devices.Length ? devices[hover] : null,
            bar, grid.Pitch, animate);
        bool fading = false;
        for (int i = 0; i < count; i++)
        {
            dirty |= highlights[i].Update(now, IsHighlighted(i), i == pressed, light, animate);
            fading |= highlights[i].Moving;
        }
        // Only a visible, charging glyph needs the 30 Hz timer. A hidden
        // device must not keep One Ring rendering while it is collapsed.
        bool pulse = false;
        if (animate)
            for (int i = 0; i < devices.Length && i < count && motion.Reveal(i) > 0; i++)
                if (iconFor(devices[i])?.Pulses == true) { pulse = true; break; }
        int frame = pulse ? (int)(now % (1000 * IconRenderer.ChargingPeriodSeconds) *
            IconRenderer.ChargingFrames / (1000 * IconRenderer.ChargingPeriodSeconds)) : -1;
        dirty |= chargeFrame != frame;
        chargeFrame = frame;
        if (dirty || before != motion.Progress)
        {
            Render(bar, surface);
            dirty = false;
        }
        if (motion.Moving || fading || tooltip.Moving || reorder is { Moving: true })
        {
            if (!clocks.Animation.IsActive)
            {
                clocks.Animation.Begin(NativeAnimationClock.RefreshRateAt(bar.Right, bar.Top).UsedHz);
                clocks.Animation.ScheduleNext();
            }
        }
        else clocks.Animation.Stop();
        Track(pulse || !showAll && motion.Expanded || hover >= 0);
    }

    private void Track(bool active)
    {
        if (tracking == active) return;
        tracking = active;
        if (active) SetTimer(window, 2, 32, 0);
        else KillTimer(window, 2);
    }

    private void Render(WidgetTaskbar bar, WidgetSurface target)
    {
        // Highlights and hit targets stay anchored while the glyphs move.
        strip = motion.VisibleSlots(count) * grid.Pitch;
        int width = count == 1 || motion.Progress == 0 ? grid.Pitch
            : motion.PairOnly ? Math.Min(target.Width, 2 * grid.Pitch + grid.Fade) : target.Width;
        target.Background(strip, grid.Pitch, count, free, light, motion);
        int lifted = reorder?.TopSlot ?? (drag is { Active: true } ? drag.Target : -1);
        for (int i = count - 1; i >= 0; i--)
        {
            var reveal = motion.Sample(i);
            if (reveal.Opacity <= 0) continue;
            float slot = i == lifted && i == HighlightedSlot ? VisualSlot(i) : i;
            target.Pill(target.Width - (slot + .5f) * grid.Pitch, grid, light,
                highlights[i].Fill, IsHighlighted(i), reveal.Opacity);
        }
        // Paint all highlights before moving glyphs. The lifted device remains
        // above its neighbors while the last part of the drop settles.
        for (int i = count - 1; i >= 0; i--)
            if (i != lifted) DrawSlot(i);
        if (lifted >= 0) DrawSlot(lifted);

        void DrawSlot(int slot)
        {
            var device = DeviceAt(slot);
            var reveal = motion.Sample(slot, device?.Key);
            if (reveal.Opacity <= 0) return;
            float cx = target.Width - (slot + .5f) * grid.Pitch;
            float scale = bar.Height / 60f;
            // Keep the base bitmap pixel-aligned, then apply a fractional
            // translation through the same linear sampler used by Slide.
            if (showAll)
                reveal = reveal with { X = reveal.X + (slot - VisualSlot(slot)) * grid.Pitch / scale };
            var icon = device is null ? null : iconFor(device);
            if (previewLight is bool theme && icon is not null)
                icon = icon with { Options = icon.Options with { LightTaskbar = theme } };
            glyphs.DrawButton(target.Canvas, device, cx, grid, light, reveal,
                drag is not { Active: true } && pressed == slot && hover == slot, sizeDip,
                icon, Math.Max(0, chargeFrame) / (double)IconRenderer.ChargingFrames);
        }
        var origin = new POINT(bar.Right - width, bar.Top);
        // The child's place inside the taskbar is fixed; map from the bar's
        // actual top, which differs from bar.Top while an auto-hide bar slides.
        if (window != controller)
        {
            origin.Y = Bounds(bar.Shell).Top;
            MapWindowPoints(0, bar.Shell, ref origin, 1);
        }
        target.Present(window, origin.X, origin.Y, width);
        frames++;
    }

    private DeviceStatus? DeviceAt(int slot) => WidgetSlots.At(devices, slot, drag);

    private float VisualSlot(int slot) => WidgetSlots.Visual(slot, devices, count, grid.Pitch, reorder, drag);

    // The popup thread only reads the published HWND and active strip width.
    // The transparent sampling margin belongs to Explorer.
    internal bool IsAnchor(int x, int y)
    {
        nint hwnd = Volatile.Read(ref window);
        if (hwnd == 0 || WindowFromPoint(new(x, y)) != hwnd) return false;
        var bounds = Bounds(hwnd);
        return x >= bounds.Right - Volatile.Read(ref strip) && bounds.Contains(x, y);
    }

    private void Activate(int index, TrayClickAction action, bool user)
    {
        if (location is not { } bar || index < 0 || index >= count) return;
        tooltip.Clear();
        int right = bar.Right - index * grid.Pitch;
        var anchor = new TrayAnchor(right - grid.Pitch, bar.Top, right, bar.Top + bar.Height);
        if (devices.Length == 0) click("halobattery:idle", anchor, TrayClickAction.ContextMenu, user);
        else click(devices[index].Key, anchor, action, user);
    }

    private static nint WindowProcedure(nint hwnd, uint msg, nuint wp, nint lp)
    {
        try
        {
            if (instance is { } widget && (widget.window == hwnd || widget.controller == hwnd))
            {
                switch (msg)
                {
                    case 0x0082: // WM_NCDESTROY
                        if (hwnd == widget.window)
                        {
                            widget.CancelPress();
                            widget.tooltip.Clear();
                            widget.window = 0;
                            widget.visible = widget.tracking = false;
                        }
                        break;
                    case 0x004E when hwnd == widget.controller: // WM_NOTIFY
                        return widget.tooltip.OnNotify(lp);
                    case 0x0021: return 3; // MA_NOACTIVATE
                    case 0x0084: // Let Explorer handle the feathered margin.
                        if (widget.location is { } bar && (short)lp < bar.Right - widget.strip) return -1;
                        return 1;
                    case 0x0113:
                        if (wp == 1) widget.Refresh();
                        else widget.Frame(Now);
                        return 0;
                    case 0x001A: case 0x031A: case 0x007E: case 0x02E0:
                        widget.nextSample = 0;
                        break;
                    case 0x02A3: // WM_MOUSELEAVE, without waiting for the tracking timer.
                        if (hwnd == widget.window) widget.Frame(Now);
                        return 0;
                    case 0x001F: // WM_CANCELMODE
                    case 0x0215: // WM_CAPTURECHANGED
                        if (hwnd == widget.window && widget.drag is not null) widget.CancelPress();
                        break;
                    case 0x0200: case 0x0201: case 0x0202: case 0x0204: case 0x0205:
                        widget.Pointer(msg);
                        return 0;
                }
            }
        }
        catch (Exception error) { TrayTrace.Log("Widget window: " + error); }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

    private void CancelPress(bool completed = false)
    {
        if (pressed < 0 && drag is null) return;
        if (!completed) clicks.Reset();
        bool release = drag is not null && window != 0 && GetCapture() == window;
        drag = null;
        pressed = -1;
        pressedButton = 0;
        dirty = true;
        if (release) ReleaseCapture();
    }

    private void Pointer(uint message, bool user = true)
    {
        if (user && previewSlot.HasValue) return;
        long eventTime = message == 0x0202 && user && InSendMessageEx(0) == 0
            ? TrayClickPolicy.UnwrapMessageTime(GetMessageTime(), Environment.TickCount64)
            : Environment.TickCount64;
        Frame(Now);
        if (message == 0x0200) return;
        if (message is 0x0201 or 0x0204)
        {
            if (pressed >= 0) { CancelPress(); return; }
            if (hover < 0) return;
            if (user && location is { } bar)
            {
                if (window != controller && GetForegroundWindow() == bar.Shell && WidgetTaskbar.InputPicker() != 0)
                    SetFocus(window);
                WidgetTaskButtons.CollapseOverflow(bar);
            }
            pressed = hover;
            pressedButton = message;
            if (message == 0x0204) clicks.Reset();
            // The open flyout pins the strip. Don't arm a drag that Frame
            // would immediately cancel, taking the pending click with it.
            if (message == 0x0201 && showAll && count > 1 && !popup.Pinned)
            {
                drag = new(pressed, pointerX);
                if (user) SetCapture(window);
            }
            dirty = true;
            Frame(Now);
            return;
        }

        bool sameButton = message == pressedButton + 1;
        bool activate = sameButton && hover >= 0 && pressed == hover && drag is not { Active: true };
        var order = sameButton ? drag?.Drop(devices, count) : null;
        string? key = pressed >= 0 && pressed < devices.Length ? devices[pressed].Key : null;
        // Release before saving: the tray can synchronously publish a new snapshot.
        CancelPress(completed: activate);
        if (order is not null)
        {
            try { saveOrder(order); }
            catch (IOException error) { TrayTrace.Log("Widget order: " + error.Message); }
        }
        if (instance != this) return;
        Refresh();
        if (!activate || hover < 0 || hover >= count ||
            (devices.Length == 0 ? key is not null : DeviceAt(hover)?.Key != key))
        {
            clicks.Reset();
            return;
        }
        var action = message == 0x0205 || key is null ? TrayClickAction.ContextMenu
            : clicks.Handle(key, message, eventTime, GetDoubleClickTime());
        if (action != TrayClickAction.None) Activate(hover, action, user);
    }

    [DllImport("user32")] private static extern uint GetDoubleClickTime();
    [DllImport("user32")] private static extern int GetMessageTime();
    [DllImport("user32")] private static extern uint InSendMessageEx(nint reserved);
    [DllImport("user32")] private static extern nint GetCapture();
    [DllImport("user32")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32")] private static extern bool ReleaseCapture();
    [DllImport("user32")] private static extern nint WindowFromPoint(POINT point);

    // Semantic input from the isolated demo pipe. No OS pointer or focus changes.
    internal void Preview(int? slot, bool? theme, string? action)
    {
        if (action == "cancel" || !slot.HasValue || !previewSlot.HasValue) CancelPress();
        previewSlot = slot;
        previewLight = theme;
        nextSample = 0;
        Refresh();
        if (action is "day" or "menu" && hover >= 0)
            Activate(hover, action == "menu" ? TrayClickAction.ContextMenu : TrayClickAction.Flyout, false);
        if (action == "click")
        {
            Pointer(0x0201, false);
            Pointer(0x0202, false);
        }
        if (!showAll || !slot.HasValue) return;
        if (action == "drag-start") Pointer(0x0201, false);
        if (action == "drag-move") Pointer(0x0200, false);
        if (action == "drop") Pointer(0x0202, false);
    }

    internal JsonObject Snapshot() => new()
    {
        ["Visible"] = visible, ["Hwnd"] = window.ToInt64(), ["Right"] = location?.Right,
        ["Top"] = location?.Top, ["Height"] = grid.Height, ["Pitch"] = grid.Pitch, ["Glyph"] = grid.Glyph,
        ["ButtonsRight"] = buttonsRight, ["Free"] = free, ["Pill"] = grid.PillWidth,
        ["Dip"] = sizeDip, ["Count"] = count, ["Strip"] = strip, ["Hover"] = hover,
        ["Tooltip"] = tooltip.Text, ["TooltipHwnd"] = tooltip.Handle.ToInt64(), ["TooltipAlpha"] = tooltip.Opacity,
        ["Animation"] = motion.Animation.ToString(), ["ShowAll"] = showAll,
        ["Dragging"] = drag is { Active: true }, ["DragTarget"] = drag?.Target ?? -1,
        // #955 review: Count and the per-slot arrays describe the last laid-out
        // frame; while the bar is parked the list can already be shorter.
        ["Opacities"] = new JsonArray(WidgetSlots.Opacities(motion, devices, count, drag).Select(o => (JsonNode?)JsonValue.Create(o)).ToArray()),
        ["HighlightFills"] = new JsonArray(highlights.Select(h => (JsonNode?)JsonValue.Create(h.Fill)).ToArray()),
        ["Reordering"] = reorder is { Moving: true },
        ["VisualSlots"] = new JsonArray(Enumerable.Range(0, count).Select(i => (JsonNode?)JsonValue.Create(VisualSlot(i))).ToArray()),
        ["ChargeFrame"] = chargeFrame,
        ["Progress"] = motion.Progress, ["Frames"] = frames, ["Resting"] = clocks.Resting,
        ["PulseTimer"] = tracking, ["AnimationClock"] = clocks.Animation.IsActive,
        ["StackingClock"] = clocks.Stacking, ["Sampled"] = surface is not null && free < surface.Width && surface.Sampled,
        ["Light"] = light, ["Transparent"] = transparent, ["Animations"] = animate,
        ["Keys"] = new JsonArray(devices.Select(d => (JsonNode?)JsonValue.Create(d.Key)).ToArray())
    };

    public void Dispose()
    {
        instance = null;
        CancelPress();
        if (foregroundHook != 0) UnhookWinEvent(foregroundHook);
        tooltip.Dispose();
        clocks.Dispose();
        if (window != 0 && window != controller) DestroyWindow(window);
        DestroyWindow(controller);
        surface?.Dispose();
        glyphs.Dispose();
    }
}
