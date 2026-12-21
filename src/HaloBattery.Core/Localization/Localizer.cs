using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Localization;

public sealed record LanguageCatalog(string Code, string Name, JsonObject Messages, string PluralRule, IReadOnlyList<int> WindowsPrimaryIds, IReadOnlyList<int> WindowsLanguageIds, IReadOnlyList<string> PluralForms);
/// <summary>Explicit language renderer. Catalogs are extracted verbatim from Python literals.</summary>
public sealed class Localizer
{
    private static readonly Lazy<IReadOnlyDictionary<string, LanguageCatalog>> BuiltIn = new(LoadCatalogs);
    public IReadOnlyDictionary<string, LanguageCatalog> Languages { get; }

    public Localizer(IReadOnlyDictionary<string, LanguageCatalog>? languages = null) => Languages = languages ?? BuiltIn.Value;
    private static IReadOnlyDictionary<string, LanguageCatalog> LoadCatalogs()
    {
        var result = new Dictionary<string, LanguageCatalog>(StringComparer.Ordinal);
        var assembly = typeof(Localizer).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.Contains(".Localization.Catalogs.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var node = JsonNode.Parse(stream)!.AsObject();
            int[] Ids(string key) => node[key]!.AsArray().Select(n => n!.GetValue<int>()).ToArray();
            var code = node["code"]!.GetValue<string>();
            result.Add(code, new(code, node["name"]!.GetValue<string>(), node["messages"]!.AsObject(), node["plural_rule"]!.GetValue<string>(), Ids("windows_primary_ids"), Ids("windows_language_ids"), node["plural_forms"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray()));
        }

        if (result.Count != 12 || !result.ContainsKey("en"))
        {
            throw new InvalidOperationException("The twelve embedded locale catalogs are required.");
        }

        return result;
    }

    public Dictionary<string,string> LabelTemplates(string language)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        var selected=Languages.GetValueOrDefault(language)??Languages["en"];
        foreach(var pair in Languages["en"].Messages)
        {
            var value=selected.Messages[pair.Key]??pair.Value;
            if(value is JsonValue text && text.TryGetValue<string>(out string? template)) result[pair.Key]=template;
            else if(value is JsonObject plural) result[pair.Key]=(plural["other"]??plural["one"])?.GetValue<string>()??pair.Key;
        }
        return result;
    }

    public string DetectLanguage(int? windowsLanguageId)
    {
        if (windowsLanguageId is not int id || id <= 0 || id > 0xffff)
        {
            return "en";
        }

        foreach (var language in Languages.Values)
        {
            if (language.WindowsLanguageIds.Contains(id) || language.WindowsPrimaryIds.Contains(id & 0x3ff))
            {
                return language.Code;
            }
        }

        return "en";
    }

    public static string PluralForm(string rule, object? count)
    {
        bool IsNumber(object? n) => n is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal or BigInteger or bool;
        bool EqualsNumber(int n) => IsNumber(count) && (count switch
        {
            bool b => (b ? 1 : 0) == n,
            BigInteger big => big == n,
            _ => Convert.ToDouble(count, CultureInfo.InvariantCulture) == n,
        });
        if (rule == "other_only")
        {
            return "other";
        }

        if (rule == "_french_plural")
        {
            return EqualsNumber(0) || EqualsNumber(1) ? "one" : "other";
        }

        if (rule is not ("_east_slavic_plural" or "_polish_plural"))
        {
            return EqualsNumber(1) ? "one" : "other";
        }

        if (count is not (byte or sbyte or short or ushort or int or uint or long or ulong or BigInteger))
        {
            return "other";
        }

        var value = BigInteger.Abs(count is BigInteger b ? b : BigInteger.Parse(Convert.ToString(count, CultureInfo.InvariantCulture)!));
        var last = (int)(value % 10);
        var pair = (int)(value % 100);
        if (rule == "_polish_plural")
        {
            if (value == 1)
            {
                return "one";
            }
        }
        else if (last == 1 && pair != 11)
        {
            return "one";
        }

        return last is >= 2 and <= 4 && pair is not (>= 12 and <= 14) ? "few" : "many";
    }

    // A key the English catalog has; every other catalog falls back to it.
    private bool HasMessage(string key) => Languages["en"].Messages.ContainsKey(key) && Languages["en"].Messages[key] is not null;

    public string Translate(string key, string? language = "en", object? count = null, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        var fallback = Languages["en"];
        var selected = language is not null && Languages.TryGetValue(language, out var found) ? found : fallback;
        if (!selected.Messages.ContainsKey(key))
        {
            selected = fallback;
        }

        var message = selected.Messages[key] ?? throw new KeyNotFoundException(key);
        var values = parameters is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(parameters);
        if (message is JsonObject plural)
        {
            if (count is null)
            {
                throw new ArgumentException(key + " requires count", nameof(count));
            }

            var form = PluralForm(selected.PluralRule, count);
            message = plural[form] ?? fallback.Messages[key]![PluralForm(fallback.PluralRule, count)]!;
            values["count"] = count;
        }

        // Current catalogs use named fields only (validated by AST exporter/tests).
        // A single replacement pass keeps braces in supplied values as data.
        return Regex.Replace(message.GetValue<string>(), @"\{\{|\}\}|\{([A-Za-z_][A-Za-z0-9_]*)\}", match =>
        {
            if (match.Value == "{{")
            {
                return "{";
            }

            if (match.Value == "}}")
            {
                return "}";
            }

            var field = match.Groups[1].Value;
            return PythonText(values.TryGetValue(field, out var value) ? value : throw new KeyNotFoundException(field));
        });
    }

    private static bool PythonTruthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        System.Collections.ICollection c => c.Count > 0,
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0,
        BigInteger b => b != 0,
        _ => true,
    };
    public static string PythonText(object? value) => value switch
    {
        null => "None",
        bool b => b ? "True" : "False",
        double d => FloatText(d),
        float f => FloatText(f),
        IFormattable v => v.ToString(null, CultureInfo.InvariantCulture) ?? "",
        _ => value.ToString() ?? "",
    };
    private static string FloatText(double d)
    {
        if (double.IsNaN(d))
        {
            return "nan";
        }

        if (double.IsPositiveInfinity(d))
        {
            return "inf";
        }

        if (double.IsNegativeInfinity(d))
        {
            return "-inf";
        }

        var text = d.ToString("R", CultureInfo.InvariantCulture).Replace('E', 'e');
        return text.Contains('.') || text.Contains('e') ? text : text + ".0";
    }

    public string FormatLeft(double seconds, string? language = "en")
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }

        if (seconds <= 0)
        {
            return Translate("duration.none", language);
        }

        var hours = seconds / 3600;
        if (hours < 1)
        {
            return Translate("duration.less_hour", language);
        }

        return Translate(hours < 48 ? "duration.hours" : "duration.days", language, new BigInteger(Math.Round(hours < 48 ? hours : hours / 24, MidpointRounding.ToEven)));
    }

    public static string Tooltip(string text)
    {
        var limit = Math.Min(127, text.Length);
        var result = new StringBuilder();
        for (int i = 0; i < limit; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < limit && char.IsLowSurrogate(text[i + 1]))
                {
                    result.Append(c).Append(text[++i]);
                }
            }
            else if (!char.IsLowSurrogate(c))
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }

    public string Describe(DeviceStatus status, string? name = null, string left = "", string language = "en") => Translate("device.description", language, parameters: new Dictionary<string, object?>
    {
        ["name"] = string.IsNullOrEmpty(name) ? status.Name : name,
        ["state"] = DeviceState(status, left, language)
    });
    public string DeviceState(DeviceStatus s, string left = "", string language = "en")
    {
        string Render(string key, string? state = null) => Translate(key, language, parameters: new Dictionary<string, object?>
        {
            ["level"] = s.Level,
            ["state"] = state,
            ["left"] = left
        });
        if (s.Source == "phone_link" && s.UiMessage == "state.phone_link_last_reported" && s.Level is >= 0 and <= 100)
        {
            return Render("state.phone_link_last_reported");
        }

        if (s.PollingStale)
        {
            return Render(s.Level is null ? "state.poll_unavailable" : "state.poll_stale");
        }

        if (s.PollingPaused)
        {
            return Render(s.Level is null ? "state.not_reported" : "state.level");
        }

        if (s.Approx.Length > 0)
        {
            var result = s.Approx;
            if (language != "en" && s.UiMessage.Length > 0)
            {
                var parameters = s.UiParams is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(s.UiParams);
                if (parameters.TryGetValue("grade", out var grade))
                {
                    // #730: a step name without a "level.<name>" key keeps its own word instead of
                    // throwing; a throw here emptied the whole taskbar widget, not just this device.
                    parameters["grade"] = HasMessage("level." + grade) ? Translate("level." + grade, language) : grade;
                }

                result = Translate(s.UiMessage, language, parameters: parameters);
                foreach (var (flag, key) in new[]
                {
                    ("bluetooth", "state.over_bluetooth"),
                    ("charging", "state.charging"),
                    ("last_known", "state.last_known")
                }

                )
                {
                    if (parameters.TryGetValue(flag, out var value) && PythonTruthy(value))
                    {
                        result = Render(key, result);
                    }
                }
            }

            return result;
        }

        if (s.Level is null)
        {
            return Render("state.no_link");
        }

        var text = Render("state.level");
        if (s.Full)
        {
            text = Render("state.fully_charged", text);
        }
        else if (s.Charging)
        {
            text = Render("state.charging", text);
        }
        else if (!s.ChargingKnown)
        {
            text = Render("state.charging_unknown", text);
        }

        if (!s.Online)
        {
            text = Render("state.asleep", text);
        }
        else if (left.Length > 0 && !s.Charging && s.ChargingKnown)
        {
            text = Render("state.time_left", text);
        }

        return text;
    }
}
