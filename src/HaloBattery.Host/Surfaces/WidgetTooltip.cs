using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Tray.Diagnostics;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

// Explorer fades the old tip at its original anchor while the next hover matures.
internal sealed class WidgetTooltipMotion
{
    internal const int FadeMs = 175;
    private double due, started, origin;
    internal int Target { get; private set; } = -1;
    internal int Showing { get; private set; } = -1;
    internal byte Alpha { get; private set; }
    internal bool Moving { get; private set; }

    internal bool ReadyToShow(double now, int target, int delay = 0) =>
        target >= 0 && Showing != target && (target == Target ? now >= due : delay == 0);

    internal void Update(double now, int target, int delay, bool animate, bool shellTipVisible = false)
    {
        if (Target != target)
        {
            bool reversing = Showing == Target || Showing == target;
            Target = target;
            due = now + delay;
            // Crossing another ring must not restart an exit already in progress.
            if (Showing >= 0 && reversing)
            {
                started = now;
                origin = Alpha / 255d;
            }
        }

        if (Showing != target && Showing >= 0)
        {
            double remaining = animate ? origin - (now - started) / FadeMs : 0;
            Alpha = (byte)Math.Round(Math.Max(0, remaining) * 255);
            Moving = Alpha != 0;
            if (Moving) return;
            Showing = -1;
        }
        if (target < 0 || Showing < 0 && (now < due || shellTipVisible)) { Moving = false; return; }
        if (Showing < 0)
        {
            Showing = target;
            started = now;
            origin = 0;
        }
        double progress = animate ? origin + (now - started) / FadeMs : 1;
        Alpha = (byte)Math.Round(Math.Min(1, progress) * 255);
        Moving = Alpha < 255;
    }

    internal void Reset()
    {
        Showing = Target = -1;
        Moving = false;
        Alpha = 0;
    }
}

internal sealed class WidgetTooltip(nint owner, Func<DeviceStatus?, string> textFor) : IDisposable
{
    private const uint AddTool = 0x400 + 50, UpdateText = 0x400 + 57;
    private const uint TrackActivate = 0x400 + 17, TrackPosition = 0x400 + 18, SetMaxWidth = 0x400 + 24;

    [StructLayout(LayoutKind.Sequential)]
    private struct ToolInfo
    {
        internal uint Size, Flags;
        internal nint Window;
        internal nuint Id;
        internal RECT Rect;
        internal nint Instance, Text, Param, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommonControls { internal uint Size, Classes; }

    [DllImport("comctl32", ExactSpelling = true)]
    private static extern bool InitCommonControlsEx(ref CommonControls controls);

    private readonly WidgetTooltipMotion motion = new();
    private nint buffer;
    private uint dpi;
    private bool pendingReveal;
    private int displayed = -1;
    private bool dirty;
    internal bool Moving => motion.Moving;
    internal byte Opacity => motion.Alpha;
    internal string? Text { get; private set; }
    private nint window;
    internal nint Handle => Text is null ? 0 : window;

    private WidgetTooltipStyle style;
    private bool acrylic;

    internal void RefreshStyle(bool light, bool transparent)
    {
        var next = WidgetTooltipStyle.Current(light, transparent);
        if (style == next) return;
        Clear();
        Release();
        style = next;
    }

    internal nint OnNotify(nint data)
    {
        if (!acrylic || buffer == 0) return 0;
        return style.OnNotify(window, buffer, data, ref acrylic);
    }

    internal void Invalidate() => dirty = true;

    // Only whole-window opacity changes during a fade.
    internal void Update(double now, int index, DeviceStatus? device, WidgetTaskbar bar, int pitch, bool animate)
    {
        int delay = index >= 0 && index != motion.Target ? MouseHoverDelay() : 0;
        byte previous = motion.Alpha;
        // Check only while waiting for the first visible frame. Explorer's
        // XAML tooltip can outlive its hover, especially on the input switch.
        bool waiting = motion.ReadyToShow(now, index, delay) && bar.HasTrayTip();
        motion.Update(now, index, delay, animate, waiting);
        if (motion.Showing < 0)
        {
            Hide();
            return;
        }

        bool changed = displayed != motion.Showing;
        if (motion.Showing == index && (changed || dirty))
        {
            dirty = false;
            string text = textFor(device);
            if (changed || Text != text)
            {
                int center = bar.Right - index * pitch - pitch / 2;
                if (!Show(text, center, bar, WorkArea(center, bar.Top)))
                {
                    TrayTrace.Log("One Ring: system tooltip unavailable");
                    Release();
                    return;
                }
            }
            displayed = index;
        }
        if (Handle == 0 || !pendingReveal && previous == motion.Alpha) return;
        // A newly activated control spends its zero-alpha frame cloaked. Start
        // presenting only on the next fade tick, or immediately for reduced motion.
        if (!SetLayeredWindowAttributes(window, 0, motion.Alpha, 2) ||
            pendingReveal && motion.Alpha > 0 && !SetCloaked(window, false))
        {
            TrayTrace.Log("One Ring: could not present system tooltip");
            Release();
            return;
        }
        if (motion.Alpha > 0) pendingReveal = false;
    }

    private unsafe bool Show(string text, int center, WidgetTaskbar bar, RECT work)
    {
        if (window != 0 && dpi != bar.Dpi) Release();
        bool first = window == 0;
        bool activating = Text is null;
        if (first)
        {
            dpi = bar.Dpi;
            var controls = new CommonControls { Size = (uint)sizeof(CommonControls), Classes = 4 }; // ICC_BAR_CLASSES
            if (!InitCommonControlsEx(ref controls)) return false;
            // Layered, topmost and non-activating. Disable the control's own effects
            // so that it cannot run a second animation beneath the window fade.
            const uint styles = 0x80000000 | 1 | 2 | 0x10 | 0x20; // POPUP, ALWAYSTIP, NOPREFIX, NOANIMATE, NOFADE
            window = CreateWindowExW(0x08080088, "tooltips_class32", "", styles,
                center, bar.Top, 0, 0, owner, 0, GetModuleHandleW(null), 0);
            if (window == 0) return false;
            acrylic = style.Apply(window, dpi);
            SendMessageW(window, SetMaxWidth, 0, Math.Min(work.Width, (int)(320 * bar.Dpi / 96)));
        }

        // Common Controls can restore full opacity while activating a tracking
        // tooltip. Keep the entire layout pass out of the compositor.
        if (!SetCloaked(window, true)) return false;

        // Keep the UTF-16 string alive until the control has replaced or released it.
        nint previous = buffer;
        buffer = Marshal.StringToHGlobalUni(text);
        var tool = new ToolInfo
        {
            Size = (uint)sizeof(ToolInfo), Flags = 0x20 | 0x80, // TTF_TRACK | TTF_ABSOLUTE
            Window = owner, Id = 1, Text = buffer
        };
        nint result = SendMessageW(window, first ? AddTool : UpdateText, 0, (nint)(&tool));
        Marshal.FreeHGlobal(previous);
        if (first && result == 0) return false;
        if (activating) SendMessageW(window, TrackActivate, 1, (nint)(&tool));

        // The text has its final size only after activation.
        var actual = Bounds(window);
        var origin = Position(bar, center, work, actual.Width, actual.Height);
        SendMessageW(window, TrackPosition, 0, (origin.X & 0xffff) | (origin.Y << 16));
        pendingReveal = true;
        Text = text;
        return true;
    }

    internal static POINT Position(WidgetTaskbar bar, int center, RECT work, int width, int height)
    {
        int gap = (int)Math.Round(12 * bar.Dpi / 96d);
        int y = bar.Top - gap - height;
        if (y < work.Top) y = bar.Top + bar.Height + gap;
        return new(Math.Clamp(center - width / 2, work.Left, Math.Max(work.Left, work.Right - width)),
            Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height)));
    }

    internal void Clear()
    {
        motion.Reset();
        Hide();
    }

    // Keep the themed control for the next ring. Deactivate before updating
    // its text so the previous name never flashes at the new location.
    private unsafe void Hide()
    {
        if (Text is null) return;
        SetCloaked(window, true);
        SetLayeredWindowAttributes(window, 0, 0, 2);
        var tool = new ToolInfo { Size = (uint)sizeof(ToolInfo), Window = owner, Id = 1 };
        SendMessageW(window, TrackActivate, 0, (nint)(&tool));
        displayed = -1;
        Text = null;
    }

    private void Release()
    {
        acrylic = false;
        if (window != 0) DestroyWindow(window);
        window = 0;
        displayed = -1;
        Marshal.FreeHGlobal(buffer);
        buffer = 0;
        Text = null;
    }

    public void Dispose() => Release();
}
