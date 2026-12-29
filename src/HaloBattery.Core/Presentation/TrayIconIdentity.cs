using System.Security.Cryptography;
using System.Text;

namespace HaloBattery.Core.Presentation;

/// <summary>The wire UID a tray icon registers under. Windows keys an icon's saved position and
/// visibility by executable path and UID, so these values are the identity a user's choices are
/// stored against: changing the derivation makes Windows forget them.</summary>
public static class TrayIconIdentity
{
    // VERSION_4 encodes the native UID in 16 bits. Python's full 0x48424D10 UID
    // used the legacy callback format; retain its low word for this new contract.
    // https://learn.microsoft.com/windows/win32/api/shellapi/ns-shellapi-notifyicondataw
    public const uint SharedUid = 0x4D10;
    // The no-devices placeholder and the widget's application icon are the application itself.
    public const string ApplicationKey = "halobattery:idle";

    /// <summary>Stable across restarts and machines for one device key, 0x8000..0xFFFF so it can
    /// never equal <see cref="SharedUid"/> or zero. Two devices that hash alike merely share one
    /// Windows preference, as every icon does in the default mode.</summary>
    public static uint DeviceUid(string key)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes("HaloBattery:" + key), hash);
        return 0x8000u | (((uint)hash[0] << 8 | hash[1]) & 0x7FFFu);
    }

    public static uint WireUid(string key, bool separate) =>
        separate && !string.Equals(key, ApplicationKey, StringComparison.Ordinal) ? DeviceUid(key) : SharedUid;
}
