namespace HaloBattery.Core.Presentation;

public readonly record struct PopupWorkArea(int X, int Y, int Width, int Height);
public readonly record struct PopupPlacement(int X, int Y, int Width, int Height);
public enum TrayTaskbarEdge { Left, Top, Right, Bottom }

/// <summary>One physical-pixel geometry contract for tray menus and the battery card.
/// The work-area boundary adjoining the taskbar is authoritative; icon coordinates
/// center the popup only along the parallel axis. No HWND or prior popup state.</summary>
public static class TrayPopupPlacement
{
    public const double DefaultGapDip = 12;

    public static PopupPlacement AtEdge(int centerX, int centerY, int width, int height,
        PopupWorkArea work, TrayTaskbarEdge edge, uint dpi)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (dpi == 0) throw new ArgumentOutOfRangeException(nameof(dpi));
        if (!Enum.IsDefined(edge)) throw new ArgumentOutOfRangeException(nameof(edge));
        long right = (long)work.X + work.Width, bottom = (long)work.Y + work.Height;
        if (work.Width <= 0 || work.Height <= 0 || right > int.MaxValue || bottom > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(work), "Work area must be a nonempty representable Win32 RECT.");

        long gap = (long)Math.Round(DefaultGapDip * dpi / 96d, MidpointRounding.AwayFromZero);
        // If a tiny work area cannot contain both full insets, reduce them symmetrically
        // and preserve at least one usable pixel rather than escaping the work area.
        long insetX = Math.Min(gap, ((long)work.Width - 1) / 2);
        long insetY = Math.Min(gap, ((long)work.Height - 1) / 2);
        long left = (long)work.X + insetX, top = (long)work.Y + insetY;
        right -= insetX; bottom -= insetY;
        width = (int)Math.Min(width, right - left);
        height = (int)Math.Min(height, bottom - top);
        long x = (long)centerX - width / 2, y = (long)centerY - height / 2;
        switch (edge)
        {
            case TrayTaskbarEdge.Left: x = left; break;
            case TrayTaskbarEdge.Top: y = top; break;
            case TrayTaskbarEdge.Right: x = right - width; break;
            case TrayTaskbarEdge.Bottom: y = bottom - height; break;
        }
        return new((int)Math.Clamp(x, left, right - width), (int)Math.Clamp(y, top, bottom - height), width, height);
    }
}
