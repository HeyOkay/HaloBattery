using HaloBattery.Settings;

internal static class DayPlacementChecks
{
    internal static void Run()
    {
        static void Check((int X, int Y) actual, int x, int y, string description)
        {
            if (actual != (x, y)) throw new Exception($"Day placement {description}: {actual}, expected ({x}, {y})");
        }
        // All rectangles are LTRB physical pixels, just like flyout.place_menu.
        // An icon can sit at different heights in the same taskbar: only its
        // horizontal center controls a horizontal-bar popup's placement.
        int[] bottom = [0, 1040, 1920, 1080], bottomWork = [0, 0, 1920, 1040];
        Check(BatteryDayPlacement.Place(1710, 1060, 450, 300, bottomWork, bottom, 1.25), 1460, 730, "bottom 125%");
        Check(BatteryDayPlacement.Place(1710, 1045, 450, 300, bottomWork, bottom, 1.25), 1460, 730, "bottom icon inset");
        Check(BatteryDayPlacement.Place(1710, 20, 450, 300, [0, 40, 1920, 1080], [0, 0, 1920, 40], 1.25), 1460, 50, "top");
        Check(BatteryDayPlacement.Place(20, 900, 450, 300, [40, 0, 1920, 1080], [0, 0, 40, 1080], 1.25), 50, 750, "left");
        Check(BatteryDayPlacement.Place(1900, 900, 450, 300, [0, 0, 1880, 1080], [1880, 0, 1920, 1080], 1.25), 1420, 750, "right");
        Check(BatteryDayPlacement.Place(-210, -20, 450, 300, [-1920, -1080, 0, -40], [-1920, -40, 0, 0], 1.5), -462, -352, "negative monitor clamp");
        Check(BatteryDayPlacement.Place(1710, 1060, 450, 300, bottomWork, bottom, 1.5), 1458, 728, "150% gap");
        Check(BatteryDayPlacement.Place(1710, 1060, 450, 300, bottomWork, bottom, 2), 1454, 724, "200% edge clamp");
        Check(BatteryDayPlacement.Place(1710, 1060, 450, 300, [0, 0, 1920, 1080], [], 1.25), 1460, 750, "unknown taskbar uses icon center");
        Check(BatteryDayPlacement.Place(5, 20, 450, 300, bottomWork, bottom, 1.25), 10, 730, "left edge clamp");
        Check(BatteryDayPlacement.Place(10, 10, 450, 300, [0, 0, 200, 200], [], 1.25), 0, 0, "oversize pins usable origin");
        Check(BatteryDayPlacement.Place(int.MaxValue, 5, 450, 300, [int.MaxValue - 1000, -500, int.MaxValue, 0], [], 1), int.MaxValue - 458, -303, "coordinate overflow guard");
    }
}
