using System.Text.Json.Nodes;

namespace HaloBattery.Core.Config;

/// <summary>
/// Which device types are turned off. Ordinary types are on until turned off in Settings
/// (<c>disabled_providers</c>). Opt-in types - experimental readers whose result the user has to
/// judge, such as the AirPods and Fast Pair earbud readers (#40), which listen to public
/// Bluetooth advertisements - stay off until turned on (<c>enabled_providers</c>). Both lists are
/// the setting names Python HaloBattery uses, so a profile means the same in either app.
/// A list that is not a JSON array, or an entry that is not a string, counts as nothing.
/// </summary>
public static class ProviderPolicy
{
    public const string DisabledKey = "disabled_providers", EnabledKey = "enabled_providers";

    /// <summary>Device types that stay off until the user turns them on.</summary>
    public static IReadOnlyList<string> OptIn { get; } = Array.AsReadOnly(new[]
    {
        "airpods",     // experimental: public advertisements; shown only while that model is connected here, but
                       // another pair of it nearby looks the same (#40). Still opt-in: see docs/protocols.md
        "fastpair",    // experimental, as airpods; Fast Pair advertisements do not even name the model
        "huawei_buds", // experimental: connects to the user's own FreeBuds, whose channel holds one app at a time (#663)
    });

    public static bool IsOptIn(string name) => OptIn.Contains(name, StringComparer.Ordinal);

    /// <summary>The types turned off in <paramref name="config"/>: those turned off in Settings,
    /// plus every opt-in type not turned on there.</summary>
    public static IReadOnlySet<string> Disabled(JsonObject config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var off = Names(config, DisabledKey);
        var on = Names(config, EnabledKey);
        foreach (string name in OptIn)
            if (!on.Contains(name)) off.Add(name);
        return off;
    }

    public static bool Enabled(JsonObject config, string name) => !Disabled(config).Contains(name);

    /// <summary>A copy of <paramref name="config"/> with one type turned on or off. An opt-in type
    /// is turned on by listing it in <c>enabled_providers</c> (and dropping a stray entry in
    /// <c>disabled_providers</c>); any other type by listing it in <c>disabled_providers</c>.
    /// Unknown entries of either list are kept.</summary>
    public static JsonObject WithProvider(JsonObject config, string name, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var next = (JsonObject)config.DeepClone();
        var off = Names(config, DisabledKey);
        if (IsOptIn(name))
        {
            var on = Names(config, EnabledKey);
            if (enabled) { on.Add(name); off.Remove(name); } else on.Remove(name);
            next[EnabledKey] = ToArray(on);
        }
        else if (enabled) off.Remove(name);
        else off.Add(name);
        next[DisabledKey] = ToArray(off);
        return next;
    }

    private static HashSet<string> Names(JsonObject config, string key) =>
        (config[key] as JsonArray)?.OfType<JsonValue>()
            .Select(value => value.TryGetValue<string>(out string? text) ? text : null)
            .OfType<string>().ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

    private static JsonArray ToArray(IEnumerable<string> names) =>
        new(names.Order(StringComparer.Ordinal).Select(name => (JsonNode?)JsonValue.Create(name)).ToArray());
}
