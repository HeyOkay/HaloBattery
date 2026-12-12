using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Presentation;

/// <summary>Python halo_battery.pyw badge_for: infer presentation without changing provider metadata.</summary>
public static class DevicePresentationKind
{
    private static readonly string[] MicrophoneWords = ["microphone", " mic", "mic "];
    private static readonly string[] HeadsetWords =
        ["blackshark", "kraken", "barracuda", "nari", "thresher", "headset",
         "headphone", "earbud", "buds", "hammerhead", "airpods"];

    public static string Automatic(DeviceStatus status)
    {
        if (status.Kind is "headset" or "mouse" or "gamepad" or "keyboard" or "microphone" or
            "speaker" or "webcam" or "health" or "smart_home" or "watch" or "display" or "tracker" or "phone")
            return status.Kind;

        // Use the provider's original name; a user rename must not change the device badge.
        string name = status.Name.ToLowerInvariant();
        if (MicrophoneWords.Any(word => name.Contains(word, StringComparison.Ordinal))) return "microphone";
        if (HeadsetWords.Any(word => name.Contains(word, StringComparison.Ordinal))) return "headset";
        if (status.Source == "playstation") return name.Contains("dualsense", StringComparison.Ordinal) ? "dualsense" : "dualshock";
        if (status.Source == "xinput") return "gamepad";
        if (status.Source == "bluetooth") return "bluetooth";
        return "mouse";
    }
}
