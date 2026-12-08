namespace HaloBattery.Tray.Shell;

/// <summary>One Windows preference per executable, with independent live owner windows.
/// This deliberately does not promise independent icon order across process/Explorer restarts.</summary>
internal static class TrayShellIdentity
{
    // VERSION_4 encodes the native UID in 16 bits. Python's full 0x48424D10 UID
    // used the legacy callback format; retain its low word for this new contract.
    // https://learn.microsoft.com/windows/win32/api/shellapi/ns-shellapi-notifyicondataw
    internal const uint SharedUid = 0x4D10;
    internal const string ApplicationTooltip = "HaloBattery";

    internal static bool TryNormalizeCallback(uint logicalId, nint nativeLParam, out nint logicalLParam)
    {
        uint packed = unchecked((uint)(nuint)nativeLParam);
        if (logicalId is 0 or > ushort.MaxValue || (packed >> 16) != SharedUid)
        { logicalLParam = 0; return false; }
        logicalLParam = (nint)((logicalId << 16) | (packed & 0xFFFF));
        return true;
    }
}
