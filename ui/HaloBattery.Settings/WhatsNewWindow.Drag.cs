using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace HaloBattery.Settings;

internal sealed partial class WhatsNewWindow
{
    private const nuint DragSubclassId = 0x48425744;
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint DragSubclassProc(nint window, uint message, nint w, nint l, nuint id, nuint data);
    private DragSubclassProc? dragCallback;
    private bool nativeDragging, userPositioned;
    private RectInt32 captionRect, captionCloseRect;
    private InputNonClientPointerSource? captionSource;
    private RectInt32[] captionRegions = [];
    private bool captionRegionApplied;
    private string captionRegionError = "";

    private void InstallDragging()
    {
        dragCallback = DragWindowProc;
        if (!SetDragSubclass(hwnd, dragCallback, DragSubclassId, 0))
        {
            dragCallback = null;
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }
    private void RemoveDragging()
    {
        try { captionSource?.ClearRegionRects(NonClientRegionKind.Caption); }
        catch (Exception exception) { UiEventLog.Write("What's New caption retirement failed", exception); }
        captionSource = null; captionRegionApplied = false;
        if (dragCallback is not { } callback) return;
        RemoveDragSubclass(hwnd, callback, DragSubclassId); dragCallback = null;
    }
    private nint DragWindowProc(nint window, uint message, nint w, nint l, nuint id, nuint data)
    {
        try
        {
            // Caption routing belongs to InputNonClientPointerSource so the
            // XAML input-site child participates. This HWND hook only observes
            // the actual native move lifecycle, never overrides hit testing.
            if (message == 0x0231) nativeDragging = true; // WM_ENTERSIZEMOVE.
            else if (message == 0x0216 && nativeDragging) userPositioned = true; // WM_MOVING.
            else if (message == 0x0232) // WM_EXITSIZEMOVE.
            {
                nativeDragging = false;
                if (!IsClosed && userPositioned) RefreshDraggedWindow();
            }
        }
        catch (Exception exception) { UiEventLog.Write("What's New native dragging failed", exception); }
        return DefDragSubclass(window, message, w, l);
    }
    private void UpdateDragRegion()
    {
        if (IsClosed || header.XamlRoot is null || header.ActualHeight <= 0) return;
        captionRect = ClientElementBounds(header);
        // The source lifts the eyebrow four DIP above the Canvas origin.
        // Include that actual noninteractive ink in the same header region.
        var eyebrowRect = ClientElementBounds(eyebrow);
        int headerBottom = captionRect.Y + captionRect.Height;
        captionRect.Y = Math.Min(captionRect.Y, eyebrowRect.Y);
        captionRect.Height = headerBottom - captionRect.Y;
        captionCloseRect = ClientElementBounds(closeButton);
        // Same official mechanism as MainWindow.UpdateDragRegion. Rectangles
        // are physical client pixels; remove the close target geometrically
        // rather than allowing a caption region to steal its pointer input.
        int left = Math.Max(captionRect.X, captionCloseRect.X), top = Math.Max(captionRect.Y, captionCloseRect.Y);
        int right = Math.Min(captionRect.X + captionRect.Width, captionCloseRect.X + captionCloseRect.Width);
        int bottom = Math.Min(captionRect.Y + captionRect.Height, captionCloseRect.Y + captionCloseRect.Height);
        var regions = new List<RectInt32>(4);
        void Add(int x, int y, int width, int height) { if (width > 0 && height > 0) regions.Add(new(x, y, width, height)); }
        if (right <= left || bottom <= top) Add(captionRect.X, captionRect.Y, captionRect.Width, captionRect.Height);
        else
        {
            Add(captionRect.X, captionRect.Y, captionRect.Width, top - captionRect.Y);
            Add(captionRect.X, bottom, captionRect.Width, captionRect.Y + captionRect.Height - bottom);
            Add(captionRect.X, top, left - captionRect.X, bottom - top);
            Add(right, top, captionRect.X + captionRect.Width - right, bottom - top);
        }
        captionRegions = regions.ToArray(); captionRegionApplied = false;
        try
        {
            captionSource ??= InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            captionSource.SetRegionRects(NonClientRegionKind.Caption, captionRegions);
            static IEnumerable<RectInt32> Ordered(IEnumerable<RectInt32> source) => source.OrderBy(r => r.X)
                .ThenBy(r => r.Y).ThenBy(r => r.Width).ThenBy(r => r.Height);
            captionRegionApplied = captionRegions.Length > 0 &&
                Ordered(captionSource.GetRegionRects(NonClientRegionKind.Caption)).SequenceEqual(Ordered(captionRegions));
            captionRegionError = captionRegionApplied ? "" : "Caption regions did not match their native readback.";
        }
        catch (Exception exception)
        {
            captionRegionError = exception.Message;
            UiEventLog.Write("What's New caption registration failed", exception);
        }
    }
    private RectInt32 ClientElementBounds(FrameworkElement element)
    {
        var point = element.TransformToVisual(windowRoot).TransformPoint(new(0, 0));
        double dpi = element.XamlRoot?.RasterizationScale ?? scale;
        return new((int)Math.Round(point.X * dpi), (int)Math.Round(point.Y * dpi),
            (int)Math.Round(element.ActualWidth * dpi), (int)Math.Round(element.ActualHeight * dpi));
    }
    private void RefreshDraggedWindow()
    {
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
        var screen = display.OuterBounds; var work = display.WorkArea;
        screenBounds = new(screen.X, screen.Y, screen.Width, screen.Height);
        workBounds = new(work.X, work.Y, work.Width, work.Height);
        scale = root.XamlRoot?.RasterizationScale ?? scale;
        surface?.SetScale(scale);
        RefreshPreviews();
        surface?.SetWorkAreaClip(CustomMenuNative.Bounds(hwnd), work, scale, hwnd);
        UpdateDragRegion();
    }
    internal void MoveDiagnosticBy(int dx, int dy)
    {
        RequireFeatureDiagnostics();
        if (IsClosed) throw new InvalidOperationException("What's New is closed.");
        var window = CustomMenuNative.Bounds(hwnd);
        userPositioned = true;
        AppWindow.Move(new(checked(window.X + dx), checked(window.Y + dy)));
        RefreshDraggedWindow();
    }
    [DllImport("comctl32.dll", EntryPoint = "SetWindowSubclass", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetDragSubclass(nint window, DragSubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll", EntryPoint = "RemoveWindowSubclass", ExactSpelling = true)]
    private static extern bool RemoveDragSubclass(nint window, DragSubclassProc callback, nuint id);
    [DllImport("comctl32.dll", EntryPoint = "DefSubclassProc", ExactSpelling = true)]
    private static extern nint DefDragSubclass(nint window, uint message, nint w, nint l);
}
