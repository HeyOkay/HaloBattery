using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;

namespace HaloBattery.Tray.Shell;

/// <summary>Source: halo_battery.pyw3246-3280,3567. Event-driven atomic status.json, never a polling or trim timer.</summary>
public sealed class StatusFileWriter(string path, Func<bool>? canWrite = null)
{
    private readonly string path = Path.GetFullPath(path);
    private readonly Func<bool> canWrite = canWrite ?? (() => true);
    public static JsonObject Build(string version, IEnumerable<DeviceStatus> statuses, JsonObject settings,
        Func<DeviceStatus, string> name, Func<DeviceStatus, string> kind, Func<DeviceStatus, int> low,
        Func<DeviceStatus, double?> secondsLeft, Func<DeviceStatus, string> englishDescription,
        DateTimeOffset now, bool running = true)
    {
        var devices = new JsonArray();
        foreach (var reported in statuses)
        {
            if ((settings["hidden"] as JsonObject)?.ContainsKey(reported.Key) == true) continue;
            var status = reported.WithPowerState(); // the same charging and full states as the tooltip (#569)
            double? seconds = status.Approx.Length > 0 || status.Charging || !status.Online || !status.ChargingKnown ? null : secondsLeft(status);
            long? wholeSeconds = seconds is double value && double.IsFinite(value) && value >= 0 && value < 9223372036854775808d ? (long)value : null;
            devices.Add((JsonNode)new JsonObject
            {
                ["key"] = status.Key, ["name"] = name(status), ["level"] = status.Level is >= 0 and <= 100 ? status.Level : null,
                ["charging"] = status.Charging, ["full"] = status.Full, ["charging_known"] = status.ChargingKnown, ["online"] = status.Online,
                ["asleep"] = status.Asleep, ["polling_stale"] = status.PollingStale, ["kind"] = kind(status),
                ["approx"] = status.Approx.Length > 0 ? status.Approx : null, ["low_alert_at"] = low(status),
                ["seconds_left"] = wholeSeconds, ["text"] = englishDescription(status)
            });
        }
        return new()
        {
            ["app"] = "Halo Battery", ["version"] = version, ["running"] = running,
            ["updated"] = now.LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            ["updated_unix"] = now.ToUnixTimeSeconds(), ["devices"] = devices
        };
    }
    public bool Write(JsonObject payload)
    {
        if (!canWrite()) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        try
        {
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(TolerantJson.Serialize(payload));
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { file.Write(bytes); file.Flush(true); }
            // External status consumers can briefly keep even a delete-shared reader
            // open while parsing. NTFS can refuse replacement with access denied in
            // that interval. Keep the fully flushed temp file and retry only the
            // atomic replacement, with a bounded 205 ms total wait (five attempts).
            ReadOnlySpan<int> retryDelays = [15, 30, 60, 100];
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(temporary, path, true);
                    break;
                }
                catch (Exception error) when ((error is IOException or UnauthorizedAccessException) && attempt < retryDelays.Length)
                {
                    Thread.Sleep(retryDelays[attempt]);
                }
            }
            return true;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public void Delete()
    {
        if (!canWrite()) return;
        if (File.Exists(path)) File.Delete(path);
    }
}
