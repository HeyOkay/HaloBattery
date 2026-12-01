namespace HaloBattery.Settings;

// Pure bounds policy, shared with the no-WinUI console tests. Alt-Tab must not
// defer merely because the pointer happens to be over the selected tray icon.
internal static class BatteryDayDeactivation
{
    internal static bool CanDeferTrayDeactivation(int pointerX, int pointerY, bool leftButtonDown,
        int anchorX, int anchorY, int anchorWidth, int anchorHeight) =>
        leftButtonDown && anchorWidth > 0 && anchorHeight > 0 &&
        pointerX >= anchorX && pointerY >= anchorY &&
        (long)pointerX < (long)anchorX + anchorWidth && (long)pointerY < (long)anchorY + anchorHeight;

    // The parent delays a single click from mouse-UP, not mouse-down. A long
    // press must never consume that waiting interval before release is seen.
    internal static bool CanCloseAfterGraceTick(bool leftButtonDown, ref bool releaseObserved)
    {
        if (leftButtonDown) { releaseObserved = false; return false; }
        if (!releaseObserved) { releaseObserved = true; return false; }
        return true;
    }
}
