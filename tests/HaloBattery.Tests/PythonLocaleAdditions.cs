using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;

namespace HaloBattery.Tests;

/// <summary>
/// Locale keys added by ported Python commits before the catalogs are synced from Python.
/// Each text is copied verbatim from halo/locales/*.py at the named commit. A key the embedded
/// catalog already has is left untouched, so this becomes a no-op once the catalogs carry it.
/// </summary>
internal static class PythonLocaleAdditions
{
    // halo/locales/*.py at 37b81e57 (#569).
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Keys =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["state.fully_charged"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["en"] = "{state}, fully charged",
                ["es"] = "{state}, carga completa",
                ["fr"] = "{state}, chargé à 100 %",
                ["ja"] = "{state}、充電完了",
                ["kk"] = "{state}, толық зарядталды",
                ["pl"] = "{state}, w pełni naładowany",
                ["pt"] = "{state}, totalmente carregado",
                ["ru"] = "{state}, полностью заряжен",
                ["uk"] = "{state}, повністю заряджено",
                ["zh-CN"] = "{state}，已充满",
                ["zh-TW"] = "{state}，已充滿",
            },
        };

    public static Localizer Localizer()
    {
        var builtIn = new Localizer().Languages;
        var languages = new Dictionary<string, LanguageCatalog>(StringComparer.Ordinal);
        foreach (var (code, catalog) in builtIn)
        {
            var messages = (JsonObject)catalog.Messages.DeepClone();
            foreach (var (key, texts) in Keys)
                if (!messages.ContainsKey(key) && texts.TryGetValue(code, out var text)) messages[key] = text;
            languages[code] = catalog with { Messages = messages };
        }
        return new Localizer(languages);
    }
}
