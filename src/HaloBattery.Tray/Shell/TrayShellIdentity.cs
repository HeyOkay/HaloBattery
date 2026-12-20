namespace HaloBattery.Tray.Shell;

/// <summary>One Windows preference per executable, with independent live owner windows.
/// This deliberately does not promise independent icon order across process/Explorer restarts.
/// The opt-in separate mode (#447) gives each device its own wire UID instead: Windows keys an
/// icon's saved position and visibility by executable path and UID, so the icons then move and
/// hide independently, and each new one starts wherever Windows puts an unknown icon.</summary>
internal static class TrayShellIdentity
{
    internal const string ApplicationKey = HaloBattery.Core.Presentation.TrayIconIdentity.ApplicationKey;

    internal const uint SharedUid = HaloBattery.Core.Presentation.TrayIconIdentity.SharedUid;
    internal const string ApplicationTooltip = "HaloBattery";

    // The derivation lives in Core so Diagnostics can print the same UID the Shell stores.
    internal static uint DeviceUid(string key) => HaloBattery.Core.Presentation.TrayIconIdentity.DeviceUid(key);
    internal static uint WireUid(string key, bool separate) => HaloBattery.Core.Presentation.TrayIconIdentity.WireUid(key, separate);

    internal static bool TryNormalizeCallback(uint logicalId, nint nativeLParam, out nint logicalLParam) =>
        TryNormalizeCallback(logicalId, SharedUid, nativeLParam, out logicalLParam);

    internal static bool TryNormalizeCallback(uint logicalId, uint wireUid, nint nativeLParam, out nint logicalLParam)
    {
        uint packed = unchecked((uint)(nuint)nativeLParam);
        if (logicalId is 0 or > ushort.MaxValue || (packed >> 16) != wireUid)
        { logicalLParam = 0; return false; }
        logicalLParam = (nint)((logicalId << 16) | (packed & 0xFFFF));
        return true;
    }
}
