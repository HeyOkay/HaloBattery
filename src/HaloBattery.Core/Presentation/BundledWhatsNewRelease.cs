using System.Collections.ObjectModel;
using System.Xml;
using System.Xml.Linq;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Metadata;

namespace HaloBattery.Core.Updates;

/// <summary>The curated summary has an explicit release identity for every supported language.</summary>
internal sealed class BundledWhatsNewRelease
{
    internal const string ResourceName = "HaloBattery.WhatsNewRelease.xml";
    private static readonly Lazy<BundledWhatsNewRelease> Bundled = new(Load);
    internal static BundledWhatsNewRelease Current => Bundled.Value;
    internal string Version { get; }
    internal string ChangelogSectionSha256 { get; }
    internal IReadOnlyDictionary<string, IReadOnlyList<WhatsNewSection>> Sections { get; }

    private BundledWhatsNewRelease(string version, string hash,
        Dictionary<string, IReadOnlyList<WhatsNewSection>> sections)
    {
        Version = version; ChangelogSectionSha256 = hash;
        Sections = new ReadOnlyDictionary<string, IReadOnlyList<WhatsNewSection>>(sections);
    }

    private static BundledWhatsNewRelease Load()
    {
        using var stream = typeof(BundledWhatsNewRelease).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("The bundled What's new manifest is missing.");
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 131072
        });
        return Parse(XDocument.Load(reader), ApplicationVersion.Current, new Localizer());
    }

    internal static BundledWhatsNewRelease Parse(XDocument document, string expectedVersion, Localizer localizer)
    {
        static InvalidDataException Invalid() => new("What's new must identify the current release and contain complete localized sections.");
        static string Attribute(XElement element, string name) => (string?)element.Attribute(name) ?? "";
        var root = document.Root;
        if (document.DocumentType is not null || root?.Name != "WhatsNewRelease" || Attribute(root, "version") != expectedVersion) throw Invalid();
        string hash = Attribute(root, "changelogSectionSha256");
        if (hash.Length != 64 || hash.Any(c => !Uri.IsHexDigit(c))) throw Invalid();
        if (root.Elements().Count() != 2 || root.Elements("Sections").Count() != 1 || root.Elements("Locales").Count() != 1) throw Invalid();
        var definitions = root.Element("Sections")!.Elements().ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var sectionIds = new HashSet<string>(StringComparer.Ordinal);
        if (definitions.Length == 0) throw Invalid();
        foreach (var section in definitions)
        {
            string heading = Attribute(section, "headingKey");
            if (section.Name != "Section" || !sectionIds.Add(Attribute(section, "id")) ||
                string.IsNullOrWhiteSpace(Attribute(section, "id")) || !heading.StartsWith("whatsnew.", StringComparison.Ordinal) ||
                localizer.Languages.Values.Any(catalog => catalog.Messages[heading] is not System.Text.Json.Nodes.JsonValue value ||
                    !value.TryGetValue<string>(out string? text) || string.IsNullOrWhiteSpace(text))) throw Invalid();
            var items = section.Elements().ToArray();
            if (items.Length == 0 || items.Any(item => item.Name != "Item" || item.HasElements ||
                string.IsNullOrWhiteSpace(Attribute(item, "id")) || !ids.Add(Attribute(item, "id")))) throw Invalid();
        }
        var languages = new Dictionary<string, IReadOnlyList<WhatsNewSection>>(StringComparer.Ordinal);
        foreach (var locale in root.Element("Locales")!.Elements())
        {
            string language = Attribute(locale, "code");
            if (locale.Name != "Locale" || Attribute(locale, "version") != expectedVersion ||
                !localizer.Languages.ContainsKey(language) || languages.ContainsKey(language)) throw Invalid();
            var translations = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in locale.Elements())
            {
                string id = Attribute(item, "id"), text = item.Value;
                if (item.Name != "Item" || item.HasElements || !ids.Contains(id) || string.IsNullOrWhiteSpace(text) ||
                    text != text.Trim() || text.Any(char.IsControl) || ContainsStaleMarker(text) || !translations.TryAdd(id, text)) throw Invalid();
            }
            if (translations.Count != ids.Count) throw Invalid();
            languages.Add(language, Array.AsReadOnly(definitions.Select(section => new WhatsNewSection(
                localizer.Translate(Attribute(section, "headingKey"), language), Array.AsReadOnly(section.Elements("Item")
                    .Select(item => translations[Attribute(item, "id")]).ToArray()))).ToArray()));
        }
        if (languages.Count != localizer.Languages.Count) throw Invalid();
        return new(expectedVersion, hash, languages);
    }

    private static bool ContainsStaleMarker(string text) => new[]
    {
        "in one process", "в одном процессе", "HaloBattery-CS", "draft", "commercial license",
        "enlarged Settings icon preview", "увеличенное превью иконки"
    }.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
}
