using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HaloBattery.Core.Updates;

/// <summary>
/// Opt-in automatic update admission and retry policy. Port of halo/updates.py
/// auto_update_due/defer_auto_update (HeyOkay/HaloBattery 7e2fd0b2, #631).
/// Config key names are Python's, so a migrated profile keeps its state:
/// <c>update_check</c>, <c>update_auto</c> and <c>update_auto_failure</c>
/// (<c>{"version": "1.19.0", "retry_at": 10900, "blocked": false}</c>).
/// Malformed persisted state never admits a retry; a newer target replaces it.
/// </summary>
public static partial class AutoUpdatePolicy
{
    public const string CheckKey = "update_check";
    public const string AutoKey = "update_auto";
    public const string FailureKey = "update_auto_failure";
    /// <summary>Back off a failed background download (updates.py AUTO_RETRY_EVERY).</summary>
    public const double RetryEverySeconds = 3 * 3600;

    /// <summary>Python auto_update_due(cfg, version, now) over a whole settings object.</summary>
    public static bool IsDue(JsonObject? config, string? version, double now) =>
        config is not null && IsDue(IsTrue(config[CheckKey]), IsTrue(config[AutoKey]),
            config.ContainsKey(FailureKey), config[FailureKey], version, now);

    /// <summary>Both flags must be an explicit true; <paramref name="hasFailure"/> is key presence.</summary>
    public static bool IsDue(bool checkEnabled, bool autoEnabled, bool hasFailure, JsonNode? failure, string? version, double now)
    {
        if (!checkEnabled || !autoEnabled || !ValidVersion(version) || !ValidTime(now)) return false;
        if (!hasFailure) return true;
        if (failure is not JsonObject record || !TryText(record["version"], out string failed) || !ValidVersion(failed)) return false;
        // A newer target may replace even a blocked or malformed older attempt.
        if (IsNewer(version!, failed)) return true;
        if (IsNewer(failed, version!)) return false;
        return record["blocked"] is JsonValue blocked && blocked.GetValueKind() == JsonValueKind.False
            && TryTime(record["retry_at"], out double retry) && now >= retry;
    }

    /// <summary>
    /// Python defer_auto_update: a transient backoff (three hours) or, when
    /// <paramref name="permanent"/>, a block of this target until a manual retry or newer release.
    /// </summary>
    public static JsonObject CreateFailure(string? version, double now, bool permanent = false)
    {
        if (!ValidVersion(version) || !ValidTime(now)) throw new ArgumentException("Invalid automatic update failure.");
        double retry = permanent ? now : now + RetryEverySeconds;
        if (!ValidTime(retry)) throw new ArgumentException("Invalid automatic update retry time.");
        return new JsonObject { ["version"] = version, ["retry_at"] = retry, ["blocked"] = permanent };
    }

    public static void Defer(JsonObject config, string? version, double now, bool permanent = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        config[FailureKey] = CreateFailure(version, now, permanent);
    }

    /// <summary>updates.py _valid_auto_version: a string of at most 64 characters that parse_version accepts.</summary>
    public static bool ValidVersion(string? value) => value is { Length: <= 64 } && TryParse(value, out _);

    /// <summary>updates.py is_newer: zero-padded numeric component comparison.</summary>
    public static bool IsNewer(string latest, string current)
    {
        if (!TryParse(latest, out var a) || !TryParse(current, out var b)) return false;
        for (int index = 0; index < Math.Max(a.Length, b.Length); index++)
        {
            int order = Compare(index < a.Length ? a[index] : "0", index < b.Length ? b[index] : "0");
            if (order != 0) return order > 0;
        }
        return false;
    }

    // updates.py parse_version: r"^\s*v?(\d+(?:\.\d+)*)\s*$" (re.match, so "$" also matches before a final newline,
    // as .NET "$" does). Components are arbitrary-size integers, compared without leading zeros.
    private static bool TryParse(string? text, out string[] parts)
    {
        parts = [];
        if (text is null) return false;
        var match = VersionPattern().Match(text);
        if (!match.Success) return false;
        parts = match.Groups[1].Value.Split('.').Select(Normalize).ToArray();
        return true;
    }
    private static string Normalize(string digits)
    {
        var ascii = new string(digits.Select(c => (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c))).ToArray());
        string trimmed = ascii.TrimStart('0');
        return trimmed.Length == 0 ? "0" : trimmed;
    }
    private static int Compare(string left, string right) =>
        left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);

    // updates.py _valid_update_time: an int/float (never a bool), >= 0 and finite.
    private static bool ValidTime(double value) => value >= 0 && double.IsFinite(value);
    private static bool TryTime(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue number && number.GetValueKind() == JsonValueKind.Number
            && number.TryGetValue(out value) && ValidTime(value);
    }
    private static bool TryText(JsonNode? node, out string value)
    {
        value = "";
        if (node is not JsonValue text || text.GetValueKind() != JsonValueKind.String || !text.TryGetValue(out string? result) || result is null) return false;
        value = result; return true;
    }
    private static bool IsTrue(JsonNode? node) => node is JsonValue flag && flag.GetValueKind() == JsonValueKind.True;

    [GeneratedRegex(@"^\s*v?(\d+(?:\.\d+)*)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
