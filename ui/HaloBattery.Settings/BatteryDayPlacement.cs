namespace HaloBattery.Settings;

// Pure physical-pixel placement shared with the console checks. Match
// halo.flyout.place_menu: the gap belongs to the taskbar edge, not the icon.
internal static class BatteryDayPlacement
{
    internal static (int X, int Y) Place(int centerX, int centerY, int width, int height,
        int[] work, int[]? taskbar, double scale = 1, double gapDip = 8)
    {
        if (work.Length != 4 || work[2] <= work[0] || work[3] <= work[1] || width < 0 || height < 0)
            throw new ArgumentException("Invalid popup working area or size");
        if (!double.IsFinite(scale) || scale < .5 || scale > 8) scale = 1;
        if (!double.IsFinite(gapDip) || gapDip < 0 || gapDip > 128) gapDip = 8;
        long gap = (long)Math.Round(gapDip * scale);
        long left = work[0], top = work[1], right = work[2], bottom = work[3];
        long x = (long)centerX - width / 2, y = (long)centerY - height - gap;
        if (taskbar is { Length: 4 } && taskbar[2] > taskbar[0] && taskbar[3] > taskbar[1])
        {
            long tl = taskbar[0], tt = taskbar[1], tr = taskbar[2], tb = taskbar[3];
            if (tr - tl > tb - tt)
                y = tt > top ? tt - height - gap : tb + gap;
            else
            {
                y = (long)centerY - height / 2;
                x = tl > left ? tl - width - gap : tr + gap;
            }
        }
        // A popup larger than the monitor cannot fit; pin that axis to its
        // usable origin rather than returning an invalid Math.Clamp interval.
        x = right - left < width + 2 * gap ? left : Math.Clamp(x, left + gap, right - width - gap);
        y = bottom - top < height ? top : Math.Clamp(y, top, bottom - height);
        return ((int)x, (int)y);
    }
}
