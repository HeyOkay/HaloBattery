using HaloBattery.Settings;

internal static class DayDeactivationChecks
{
    internal static void Run()
    {
        static bool Check(int x, int y, bool held = true, int width = 24, int height = 24) =>
            BatteryDayDeactivation.CanDeferTrayDeactivation(x, y, held, -24, -48, width, height);
        if (!Check(-24, -48) || !Check(-1, -25) || Check(0, -25) || Check(-1, -24) ||
            Check(-25, -48) || Check(-24, -49) || Check(-1, -25, false) ||
            Check(-1, -25, width: 0) || Check(-1, -25, height: -1))
            throw new Exception("Tray deactivation boundary/button policy failed");
        if (!BatteryDayDeactivation.CanDeferTrayDeactivation(int.MaxValue, 0, true, int.MaxValue - 1, 0, 3, 1))
            throw new Exception("Tray deactivation rectangle overflowed");
        bool released = false;
        for (int heldTick = 0; heldTick < 10; heldTick++)
            if (BatteryDayDeactivation.CanCloseAfterGraceTick(true, ref released) || released)
                throw new Exception("Held tray press consumed the post-release grace interval");
        if (BatteryDayDeactivation.CanCloseAfterGraceTick(false, ref released) || !released ||
            !BatteryDayDeactivation.CanCloseAfterGraceTick(false, ref released))
            throw new Exception("Tray release must receive a complete subsequent grace interval");
        if (BatteryDayDeactivation.CanCloseAfterGraceTick(true, ref released) || released ||
            BatteryDayDeactivation.CanCloseAfterGraceTick(false, ref released))
            throw new Exception("A new held press must reset the release phase");
    }
}
