namespace HaloBattery.Tray.Lifecycle;

/// <summary>
/// Port of halo/device_events.py (#569): which Windows broadcasts mean "poll now". A receiver,
/// a cable, a Bluetooth radio or a wake-up is polled at once instead of at the next interval;
/// the poll interval remains the fallback. Pure, so the mapping is testable without a window.
/// </summary>
public static class DeviceEvents
{
    public const uint WM_DEVICECHANGE = 0x0219;
    public const uint WM_POWERBROADCAST = 0x0218;
    public const uint DBT_DEVICEARRIVAL = 0x8000;
    public const uint DBT_DEVICEREMOVECOMPLETE = 0x8004;
    public const uint DBT_DEVNODES_CHANGED = 0x0007;
    public const uint PBT_APMSUSPEND = 0x0004;
    public const uint PBT_APMRESUMESUSPEND = 0x0007;
    public const uint PBT_APMRESUMEAUTOMATIC = 0x0012;

    public const string Device = "device";
    public const string Resume = "resume";

    // Interface classes worth a notification: every HID collection, every USB device node
    // (a receiver's audio/consumer interfaces included) and the Bluetooth radio itself
    // (GUID_BTHPORT_DEVICE_INTERFACE in bthdef.h: a dongle plugged in, the radio turned on or
    // off). Whether a paired device connecting is reported depends on its driver; the poll
    // remains the fallback for that.
    public static readonly Guid Hid = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    public static readonly Guid Usb = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");
    public static readonly Guid BthPort = new("0850302A-B344-4FDA-9BE9-90576B8D46F0");
    public static IReadOnlyList<Guid> Interfaces { get; } = [Hid, Usb, BthPort];

    /// <summary>After the last device message.</summary>
    public static readonly TimeSpan DeviceDelay = TimeSpan.FromSeconds(1.2);
    /// <summary>After resume: devices need a moment to answer.</summary>
    public static readonly TimeSpan ResumeDelay = TimeSpan.FromSeconds(3.0);

    /// <summary>The reason to poll for a window message, or null when it is not ours.</summary>
    public static string? Classify(uint message, nuint wParam)
    {
        if (message == WM_POWERBROADCAST)
            return wParam is PBT_APMRESUMESUSPEND or PBT_APMRESUMEAUTOMATIC ? Resume : null;
        if (message == WM_DEVICECHANGE && wParam is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE or DBT_DEVNODES_CHANGED)
            return Device;
        return null;
    }
}
