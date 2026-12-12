using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;

namespace HaloBattery.Core.History;

/// <summary>Active-use least-squares estimator, matching halo/history.py. All transactions share a reentrant lock.</summary>
public sealed class BatteryHistory(string? path = null, IClock? clock = null, Func<bool>? canWrite = null)
{
    public const double MaxGap = 600, MinSpan = 1800, ForgetAfter = 60 * 86400, SaveEvery = 300;
    public const int ResetRise = 3, MinDrop = 3, MaxSamples = 400;
    private readonly object gate = new();
    private readonly IClock time = clock ?? new SystemClock();
    // Standalone hosts own their profile; Settings supplies a live Tray-ownership policy.
    private readonly Func<bool> writeAllowed = canWrite ?? (() => true);
    private readonly Dictionary<string, Entry> devices = new(StringComparer.Ordinal);
    private bool dirty;
    private double saved;
    public string? Path { get; } = path;

    public bool Dirty
    {
        get
        {
            lock (gate)
            {
                return dirty;
            }
        }
    }

    private sealed class Entry
    {
        public double Use, Seen;
        public double? Last;
        public List<(double Use, BigInteger Level)> Samples = [];
    }

    public void Load()
    {
        lock (gate)
        {
            if (string.IsNullOrEmpty(Path))
            {
                return;
            }

            try
            {
                // StreamReader would detect UTF-16 BOMs or replace malformed bytes.
                // Python opens history as strict UTF-8; decode raw bytes explicitly.
                var text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(Path));
                LoadJson(text);
            }
            catch (Exception e)when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException or ArgumentException)
            {
            }
        }
    }

    public void LoadJson(string text)
    {
        lock (gate)
        {
            var now = time.UnixSeconds;
            // Preserve numeric token identity until the field-specific policy runs:
            // nonfinite use defaults to zero, but explicit JSON null is malformed.
            var root = TolerantJson.ParseNumericDocument(text);
            if (root is not JsonObject obj || obj["devices"] is not JsonObject source)
            {
                return;
            }

            foreach (var (key, node) in source)
            {
                if (node is not JsonObject d)
                {
                    continue;
                }

                if (!Number(d["use"], d.ContainsKey("use") ? null : 0, out var use) || !Number(d["seen"], d.ContainsKey("seen") ? null : now, out var seen))
                {
                    continue;
                }

                if (!double.IsFinite(seen) || now - seen >= ForgetAfter)
                {
                    continue;
                }

                // Approved v2 sanitation: poisoned active time defaults to zero;
                // invalid sample times/levels reject the entry, never poison ETA.
                if (!double.IsFinite(use))
                {
                    use = 0;
                }

                var entry = new Entry

                {
                    Use = use,
                    Seen = seen,
                    Last = null

                };
                JsonArray? samples;
                if (!d.ContainsKey("samples"))
                {
                    samples = new JsonArray();
                }
                else
                {
                    samples = d["samples"] as JsonArray;
                }

                if (samples is null)
                {
                    continue;
                }

                bool valid = true;
                foreach (var item in samples)
                {
                    if (item is not JsonArray pair || pair.Count != 2 || !Number(pair[0], null, out var u) || !double.IsFinite(u) || !Integer(pair[1], out var level))
                    {
                        valid = false;
                        break;
                    }

                    entry.Samples.Add((u, level));
                }

                if (!valid)
                {
                    continue; // Conversion before truncation, like Python.
                }

                if (entry.Samples.Count > MaxSamples)
                {
                    entry.Samples.RemoveRange(0, entry.Samples.Count - MaxSamples);
                }

                devices[key] = entry; // Merge, not clear; load never marks dirty.
            }
        }
    }

    private static bool Number(JsonNode? n, double? missing, out double value)
    {
        value = missing ?? 0;
        if (n is not JsonValue v)
        {
            return missing.HasValue;
        }

        if (v.TryGetValue<bool>(out var b))
        {
            value = b ? 1 : 0;
            return true;
        }

        if (v.TryGetValue<double>(out value))
        {
            return true;
        }

        return v.TryGetValue<string>(out var s) && double.TryParse(NormalizeDigits(s), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    // Python int/float accept Unicode decimal digits and underscores between
    // digits. Invalid underscore placement remains invalid after normalization.
    private static string NormalizeDigits(string text)
    {
        var normalized = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.DecimalDigitNumber)
            {
                normalized.Append((int)Rune.GetNumericValue(rune));
            }
            else
            {
                normalized.Append(rune.ToString());
            }
        }

        return Regex.Replace(normalized.ToString(), @"(?<=[0-9])_(?=[0-9])", "");
    }

    private static bool Integer(JsonNode? node, out BigInteger value)
    {
        value = BigInteger.Zero;
        if (node is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<string>(out var text))
            {
                return BigInteger.TryParse(NormalizeDigits(text), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }

            if (jsonValue.TryGetValue<JsonElement>(out var element) && element.ValueKind == JsonValueKind.Number)
            {
                var raw = element.GetRawText();
                if (raw.IndexOfAny(['.', 'e', 'E']) < 0)
                {
                    return BigInteger.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
                }
            }
        }

        if (!Number(node, null, out var number) || !double.IsFinite(number))
        {
            return false;
        }

        value = new BigInteger(number); // Python int(float) truncates toward zero.
        return true;
    }

    public JsonObject SnapshotJson()
    {
        lock (gate)
        {
            var result = new JsonObject();
            foreach (var (key, d) in devices)
            {
                var samples = new JsonArray();
                foreach (var (u, level) in d.Samples)
                {
                    samples.Add((JsonNode)new JsonArray(JsonValue.Create(u), JsonNode.Parse(level.ToString(CultureInfo.InvariantCulture))));
                }

                result[key] = new JsonObject

                {
                    ["use"] = d.Use,
                    ["last"] = d.Last,
                    ["seen"] = d.Seen,
                    ["samples"] = samples

                };
            }

            return new JsonObject
            {
                ["devices"] = result
            };
        }
    }

    public void Save(bool force = false)
    {
        lock (gate)
        {
            if (string.IsNullOrEmpty(Path) || !dirty || !writeAllowed())
            {
                return;
            }

            var now = time.UnixSeconds;
            if (!force && now - saved < SaveEvery)
            {
                return;
            }

            try
            {
                File.WriteAllText(Path + ".tmp", TolerantJson.Serialize(SnapshotJson()), new System.Text.UTF8Encoding(false));
                File.Move(Path + ".tmp", Path, true);
                dirty = false;
                saved = now;
            }
            catch (Exception e)when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public bool MigrateDeviceKeys(IReadOnlyDictionary<string, string> aliases)
    {
        lock (gate)
        {
            var changed = false;
            foreach (var (oldKey, newKey) in aliases)
            {
                if (oldKey == newKey || !devices.Remove(oldKey, out var previous))
                {
                    continue;
                }

                if (!devices.ContainsKey(newKey))
                {
                    previous.Last = null;
                    devices[newKey] = previous;
                }

                changed = true;
            }

            dirty |= changed;
            return changed;
        }
    }

    public void Record(string key, int? level, bool charging, bool online, double now, bool coarse = false)
    {
        lock (gate)
        {
            if (coarse || level is null || !double.IsFinite(now))
            {
                return;
            }

            if (!devices.TryGetValue(key, out var d))
            {
                devices[key] = d = new Entry();
            }

            d.Seen = now;
            if (charging)
            {
                if (d.Samples.Count > 0 || d.Use != 0)
                {
                    Reset(d);
                }

                d.Last = null;
                return;
            }

            if (!online)
            {
                d.Last = null;
                return;
            }

            if (d.Last is double last)
            {
                d.Use += Math.Clamp(now - last, 0, MaxGap);
                dirty = true;
            }

            d.Last = now;
            if (d.Samples.Count > 0 && level.Value >= d.Samples[^1].Level + ResetRise)
            {
                Reset(d);
            }

            if (d.Samples.Count == 0 || level.Value < d.Samples[^1].Level)
            {
                d.Samples.Add((d.Use, level.Value));
                if (d.Samples.Count > MaxSamples)
                {
                    d.Samples.RemoveRange(0, d.Samples.Count - MaxSamples);
                }

                dirty = true;
            }
        }
    }

    private void Reset(Entry d)
    {
        d.Use = 0;
        d.Samples.Clear();
        dirty = true;
    }

    public double? Rate(string key)
    {
        lock (gate)
        {
            if (!devices.TryGetValue(key, out var d) || d.Samples.Count < 2)
            {
                return null;
            }

            var points = d.Samples.ToList();
            var lastLevel = points[^1].Level;
            if (d.Use > points[^1].Use)
            {
                points.Add((d.Use, lastLevel));
            }

            if (points[^1].Use - points[0].Use < MinSpan || points[0].Level - lastLevel < MinDrop)
            {
                return null;
            }

            var meanT = points.Average(p => p.Use);
            // Sum levels as integers before converting, matching Python's sum.
            var levelSum = points.Aggregate(BigInteger.Zero, (sum, p) => sum + p.Level);
            var meanL = (double)levelSum / points.Count;
            if (!double.IsFinite(meanL))
            {
                // Avoid intermediate overflow when the average itself is finite.
                var quotient = BigInteger.DivRem(levelSum, points.Count, out var remainder);
                meanL = (double)quotient + (double)remainder / points.Count;
                if (!double.IsFinite(meanL))
                {
                    return null;
                }
            }

            var variance = points.Sum(p => (p.Use - meanT) * (p.Use - meanT));
            if (variance <= 0 || !double.IsFinite(variance))
            {
                return null;
            }

            var slope = points.Sum(p => (p.Use - meanT) * ((double)p.Level - meanL)) / variance;
            return double.IsFinite(slope) && slope < 0 ? -slope : null;
        }
    }

    public double? SecondsLeft(string key, int? level)
    {
        lock (gate)
        {
            var r = Rate(key);
            return r is null || level is null ? null : level.Value / r.Value;
        }
    }

    public IReadOnlyList<string> Report()
    {
        lock (gate)
        {
            var lines = new List<string>();
            foreach (var (key, d) in devices.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var r = Rate(key);
                var estimate = r is null ? "no estimate yet" : (r.Value * 3600).ToString("F2", CultureInfo.InvariantCulture) + " %/h of use";
                lines.Add($"[{key}] {d.Samples.Count} sample(s), {(d.Use / 3600).ToString("F1", CultureInfo.InvariantCulture)} h of use since the last charge, {estimate}");
            }

            return lines.Count == 0 ? ["(no history yet)"] : lines;
        }
    }
}
