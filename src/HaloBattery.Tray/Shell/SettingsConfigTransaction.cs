using System.Text.Json.Nodes;
namespace HaloBattery.Tray.Shell;

/// <summary>Single application actor transaction. A rejected durable save never changes live config.</summary>
public static class SettingsConfigTransaction
{
    public static bool TryCommit(JsonObject authoritative, JsonObject candidate, Func<JsonObject, bool> save)
    {
        ArgumentNullException.ThrowIfNull(authoritative); ArgumentNullException.ThrowIfNull(candidate); ArgumentNullException.ThrowIfNull(save);
        var next = (JsonObject)candidate.DeepClone();
        if (!save(next)) return false;
        authoritative.Clear();
        foreach (var pair in next) authoritative[pair.Key] = pair.Value?.DeepClone();
        return true;
    }
}
