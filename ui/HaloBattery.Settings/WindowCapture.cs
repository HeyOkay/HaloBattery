namespace HaloBattery.Settings;

// Keep callers available without shipping the verification-only WGC implementation.
internal static class WindowCapture
{
    internal static Task CaptureForSyntheticRunAsync(nint ownWindow, string pngPath)
    {
#if HALO_BATTERY_VERIFICATION
        return FixtureWindowCapture.CaptureAsync(ownWindow, pngPath);
#else
        return Task.FromException(new NotSupportedException("Window capture requires a verification build."));
#endif
    }
}
