using System.Text.Json.Nodes;
namespace HaloBattery.Tray.Shell;

// Only the application actor reads mutable config. The polling worker reads this
// scalar snapshot, including while a durable commit clears/refills its JsonObject.
internal sealed class PollingSettingsSnapshot
{
    private int quietFullscreen = 1;
    internal bool QuietFullscreen => Volatile.Read(ref quietFullscreen) != 0;
    internal void Configure(JsonObject settings)
    {
        bool enabled = settings["quiet_fullscreen"] is JsonValue value && value.TryGetValue<bool>(out bool configured) ? configured : true;
        Volatile.Write(ref quietFullscreen, enabled ? 1 : 0);
    }
}
