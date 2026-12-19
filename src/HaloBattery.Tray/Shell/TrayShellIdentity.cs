namespace HaloBattery.Tray.Shell;

/// <summary>One Windows preference per executable, with independent live owner windows.
/// This deliberately does not promise independent icon order across process/Explorer restarts.
/// The opt-in separate mode (#447) gives each device its own wire UID instead: Windows keys an
/// icon's saved position and visibility by executable path and UID, so the icons then move and
/// hide independently, and each new one starts wherever Windows puts an unknown icon.</summary>
internal static class TrayShellIdentity
{
    // The no-devices placeholder and the widget's application icon are the application itself.
    internal const string ApplicationKey = "halobattery:idle";

    // VERSION_4 encodes the native UID in 16 bits. Python's full 0x48424D10 UID
    // used the legacy callback format; retain its low word for this new contract.
    // https://learn.microsoft.com/windows/win32/api/shellapi/ns-shellapi-notifyicondataw
    internal const uint SharedUid = 0x4D10;
    internal const string ApplicationTooltip = "HaloBattery";

    /// <summary>Stable across restarts for one device key, 0x8000..0xFFFF so it can never equal
    /// <see cref="SharedUid"/> or zero. Two devices that hash alike merely share one Windows
    /// preference, as every icon does in the default mode; their owner windows stay distinct.</summary>
    internal static uint DeviceUid(string key)
    {
        Span<byte> hash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("HaloBattery:" + key), hash);
        return 0x8000u | (((uint)hash[0] << 8 | hash[1]) & 0x7FFFu);
    }

    internal static uint WireUid(string key, bool separate) =>
        separate && !string.Equals(key, ApplicationKey, StringComparison.Ordinal) ? DeviceUid(key) : SharedUid;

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
