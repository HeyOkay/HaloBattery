using System.Runtime.InteropServices;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

/// <summary>Read the XAML task list boundary from Explorer. Its legacy
/// MSTaskListWClass proxy can end several buttons before the last pinned app.
/// All provider calls and releases stay on one MTA worker, off the tray pump.</summary>
internal static unsafe class WidgetTaskButtons
{
    // Native x64 UIAutomationClient.h ABI. No managed UI framework or RCWs.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal nint Text;
    }

    private static nint Method(nint obj, int slot) => (*(nint**)obj)[slot];
    private static void Release(nint obj)
    {
        if (obj != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Method(obj, 2))(obj);
    }

    internal static int? RightEdge(WidgetTaskbar bar) => QueryButtons(bar, 0, 0);

    internal static void CollapseOverflow(WidgetTaskbar bar)
    {
        nint overflow = bar.ActiveOverflow();
        if (overflow == 0) return;
        long started = Environment.TickCount64;
        _ = Task.Run(() =>
        {
            if (bar.ActiveOverflow() == overflow) QueryButtons(bar, overflow, started);
        });
    }

    private static int? QueryButtons(WidgetTaskbar bar, nint overflow, long started)
    {
        if (CoInitializeEx(0, 0) < 0) return null;
        nint client = 0, root = 0, condition = 0, matches = 0, button = 0, text = 0;
        try
        {
            Guid cls = new("ff48dba4-60ef-4201-aa87-54103eef594e");
            Guid iid = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
            if (CoCreateInstance(&cls, 0, 1, &iid, &client) < 0 || client == 0) return null;
            var fromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Method(client, 6);
            if (fromHandle(client, bar.Shell, &root) < 0 || root == 0) return null;

            text = Marshal.StringToBSTR(overflow == 0 ? "Taskbar.TaskListButtonAutomationPeer" : "SystemTray.NormalButton");
            var byProperty = (delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Method(client, 23);
            if (byProperty(client, 30012, new Variant { Type = 8, Text = text }, &condition) < 0 || condition == 0)
                return null;
            var findAll = (delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Method(root, 6);
            if (findAll(root, 4, condition, &matches) < 0 || matches == 0) return null;
            int count;
            var length = (delegate* unmanaged[Stdcall]<nint, int*, int>)Method(matches, 3);
            if (length(matches, &count) < 0 || count is < 1 or > 1024) return null;
            var get = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Method(matches, 4);
            // Explorer returns the strip in visual order. Skip overflowed peers
            // that have no on-screen rectangle.
            for (int i = count - 1; i >= 0; i--)
            {
                if (get(matches, i, &button) < 0 || button == 0) return null;
                RECT rect;
                var bounds = (delegate* unmanaged[Stdcall]<nint, RECT*, int>)Method(button, 43);
                if (bounds(button, &rect) >= 0 && rect.Width > 0 && rect.Right > 0 &&
                    rect.Top < bar.Top + bar.Height && rect.Bottom > bar.Top)
                {
                    if (overflow == 0) return Math.Min(bar.Right, rect.Right);
                    if (bar.IsOverflowAnchor(rect, Bounds(overflow)))
                    {
                        InvokeChevron(bar, button, overflow, started);
                        return null;
                    }
                }
                Release(button);
                button = 0;
            }
            return null;
        }
        finally
        {
            Release(button);
            Release(matches);
            Release(condition);
            Release(root);
            Release(client);
            if (text != 0) Marshal.FreeBSTR(text);
            CoUninitialize();
        }
    }

    // Explorer exposes the chevron as an Invoke button, not ExpandCollapse.
    // Never toggle it after a focus change or a slow provider call.
    private static void InvokeChevron(WidgetTaskbar bar, nint button, nint overflow, long started)
    {
        nint pattern = 0, id = 0;
        try
        {
            var automationId = (delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(button, 29);
            if (automationId(button, &id) < 0 || id == 0 || Marshal.PtrToStringBSTR(id) != "SystemTrayIcon") return;
            Guid iid = new("fb377fbe-8ea6-46d5-9c73-6499642d3059"); // IUIAutomationInvokePattern
            var getPattern = (delegate* unmanaged[Stdcall]<nint, int, Guid*, nint*, int>)Method(button, 14);
            if (getPattern(button, 10000, &iid, &pattern) < 0 || pattern == 0 ||
                Environment.TickCount64 - started > 250 || bar.ActiveOverflow() != overflow) return;
            ((delegate* unmanaged[Stdcall]<nint, int>)Method(pattern, 3))(pattern);
        }
        finally
        {
            Release(pattern);
            if (id != 0) Marshal.FreeBSTR(id);
        }
    }

    [DllImport("ole32")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32")] private static extern void CoUninitialize();
    [DllImport("ole32")] private static extern int CoCreateInstance(Guid* cls, nint outer, uint context, Guid* iid, nint* result);
}
