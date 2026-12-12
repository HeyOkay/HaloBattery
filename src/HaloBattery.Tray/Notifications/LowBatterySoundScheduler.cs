using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Tray.Notifications;

/// <summary>halo_battery.pyw1352-1384,2978-3010. Invoked only for fresh observations.
/// The sound preference is intentionally independent of Notify and quiet/fullscreen toast policy.</summary>
public sealed class LowBatterySoundScheduler(Action<string> play)
{
    public const double RepeatSeconds = 300;
    private readonly Dictionary<string, double> last = new(StringComparer.Ordinal);
    public void Process(DeviceStatus status, int low, bool enabled, double monotonicSeconds)
    {
        if (!status.ChargingKnown || !status.Online || status.PollingPaused || status.PollingStale ||
            status.Level is not int level || level is < 0 or > 100 || low <= 0) return;
        if (status.Charging || level > low + 5) { last.Remove(status.Key); return; }
        if (!enabled) { last.Remove(status.Key); return; }
        if (level > low || !double.IsFinite(monotonicSeconds)) return;
        if (last.TryGetValue(status.Key, out double previous) && monotonicSeconds - previous < RepeatSeconds) return;
        last[status.Key] = monotonicSeconds;
        play(level <= 5 ? "critical" : "low");
    }
    public void Forget(string key) => last.Remove(key);
}

internal static partial class NativeLowBatterySound
{
    internal static void Play(string kind)
    {
        if (!OperatingSystem.IsWindows()) return;
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media",
            kind == "critical" ? "Windows Battery Critical.wav" : "Windows Battery Low.wav");
        // Source uses the built-in Windows WAV asynchronously, falling back to
        // SystemHand/SystemExclamation. No audio asset is downloaded or bundled.
        if (File.Exists(file) && PlaySound(file, 0, 0x00020003)) return; // SND_FILENAME|SND_ASYNC|SND_NODEFAULT
        _ = MessageBeep(kind == "critical" ? 0x10u : 0x30u);
    }
    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(string sound, nint module, uint flags);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);
}
