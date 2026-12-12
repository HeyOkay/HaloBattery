using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace HaloBattery.Tests;

public sealed class DeviceCatalogContractTests
{
    private static readonly string[] RequiredCategories =
    [
        "Bluetooth (Generic)", "Mice", "Keyboards", "Headsets & Audio", "Controllers",
        "Microphones & Other", "Multi-device receivers"
    ];

    private static string CatalogPath => Path.Combine(ProviderContractTests.FindRepository(), "docs", "devices.md");

    [Fact]
    public void CatalogUsesCategoriesConsistentColumnsClosedStatusesAndAlphabeticalLabels()
    {
        var sections = ReadTables(File.ReadAllText(CatalogPath));
        foreach (string category in RequiredCategories)
            Assert.Contains(sections, section => section.Category == category);

        Assert.NotEmpty(sections);
        foreach (var section in sections)
        {
            Assert.True(section.Header.SequenceEqual(["Device", "Connection", "Charging", "Status"]) ||
                section.Header.SequenceEqual(["Device", "Connection", "Charging", "Status", "Notes"]),
                $"Unexpected table columns in {section.Category}: {string.Join(", ", section.Header)}");
            Assert.NotEmpty(section.Rows);
            string? previous = null;
            foreach (string[] row in section.Rows)
            {
                Assert.Equal(section.Header.Length, row.Length);
                Assert.All(row.Take(4), cell => Assert.False(string.IsNullOrWhiteSpace(cell), $"Empty core cell in {section.Category}"));
                Assert.Contains(PlainText(row[3]), new[] { "Verified", "Partial", "Likely", "Unverified" });
                string label = PlainText(row[0]);
                Assert.False(string.IsNullOrWhiteSpace(label));
                Assert.True(previous is null || StringComparer.OrdinalIgnoreCase.Compare(previous, label) <= 0,
                    $"{section.Category} is not A-Z: '{previous}' before '{label}'");
                previous = label;
                Assert.Matches(@"\]\((?:\./)?(?:protocols|hid-target-safety)\.md#[^)]+\)", row[0]);
            }
        }
    }

    [Fact]
    public void CatalogRowsKeepImplementationDetailsAndHistoricalTrackingInProtocolNotes()
    {
        foreach (var section in ReadTables(File.ReadAllText(CatalogPath)))
        foreach (string[] row in section.Rows)
        {
            string text = string.Join(" | ", row);
            Assert.False(Regex.IsMatch(text,
                @"providers[/\\][^\s)`|]*\.py|\b1\.(?:17|18)(?:\.\d+)?\b|correction\s+pending|test[ -]?build|#\d+\b|/(?:issues|pull)/\d+\b|\b(?:VID|PID)\s*[:=_]|\b[0-9a-f]{4}:[0-9a-f]{4}\b|\b0x[0-9a-f]{4}\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                $"Move implementation/history details out of the catalog row: {row[0]}");
        }
    }

    [Fact]
    public void CatalogLocalLinksResolveToFilesAndExistingAnchors()
    {
        string catalog = File.ReadAllText(CatalogPath);
        var targets = Regex.Matches(catalog, @"!?\[[^\]\r\n]*\]\(<?(?<target>[^\s)>]+)>?(?:\s+""[^""]*"")?\)")
            .Select(match => match.Groups["target"].Value)
            .Concat(Regex.Matches(catalog, "(?:href|src)\\s*=\\s*[\"'](?<target>[^\"']+)[\"']", RegexOptions.IgnoreCase)
                .Select(match => match.Groups["target"].Value));
        foreach (string target in targets.Distinct(StringComparer.Ordinal))
        {
            if (target.StartsWith("//", StringComparison.Ordinal) ||
                Regex.IsMatch(target, @"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase))
                continue;

            string[] parts = WebUtility.HtmlDecode(target).Split('#', 2);
            string relative = Uri.UnescapeDataString(parts[0].Split('?', 2)[0]);
            string path = relative.Length == 0 ? CatalogPath :
                Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CatalogPath)!, relative.Replace('/', Path.DirectorySeparatorChar)));
            string root = Path.GetFullPath(ProviderContractTests.FindRepository()) + Path.DirectorySeparatorChar;
            Assert.True(path.StartsWith(root, StringComparison.OrdinalIgnoreCase), $"Link leaves repository: {target}");
            Assert.True(File.Exists(path), $"Missing local target: {target}");
            if (parts.Length == 2 && parts[1].Length > 0)
            {
                string anchor = Uri.UnescapeDataString(parts[1]);
                Assert.Contains(anchor, ReadAnchors(File.ReadAllText(path)));
            }
        }
    }

    [Fact]
    public void AnchorReaderHandlesGithubPunctuationUnicodeDuplicateHeadingsAndExplicitIds()
    {
        var anchors = ReadAnchors("# A & B (USB)\n## A & B (USB)\n## A & B (USB)-1\n## A & B (USB)\n" +
            "<a id=\"custom-id\"></a>\n<a name='legacy'></a>\n## [Café](notes.md) / **Audio**\n" +
            "```md\n## Not a heading\n<a id=\"not-an-anchor\"></a>\n```\n");
        Assert.Contains("a--b-usb", anchors);
        Assert.Contains("a--b-usb-1", anchors);
        Assert.Contains("a--b-usb-1-1", anchors);
        Assert.Contains("a--b-usb-2", anchors);
        Assert.Contains("custom-id", anchors);
        Assert.Contains("legacy", anchors);
        Assert.Contains("café--audio", anchors);
        Assert.DoesNotContain("not-a-heading", anchors);
        Assert.DoesNotContain("not-an-anchor", anchors);
    }

    private sealed record CatalogTable(string Category, string[] Header, List<string[]> Rows);

    private static List<CatalogTable> ReadTables(string markdown)
    {
        var result = new List<CatalogTable>();
        string category = "";
        CatalogTable? current = null;
        foreach (string line in WithoutFences(markdown))
        {
            var heading = Regex.Match(line, @"^ {0,3}##\s+(.+?)\s*#*\s*$");
            if (heading.Success)
                category = PlainText(heading.Groups[1].Value);
            if (!line.TrimStart().StartsWith('|'))
            {
                current = null;
                continue;
            }
            string[] cells = Regex.Split(line.Trim().Trim('|'), @"(?<!\\)\|")
                .Select(cell => cell.Trim().Replace(@"\|", "|")).ToArray();
            if (cells.All(cell => Regex.IsMatch(cell, @"^:?-{3,}:?$")))
                continue;
            if (current is null)
            {
                Assert.False(string.IsNullOrEmpty(category), "Catalog tables must be under a category heading.");
                current = new(category, cells.Select(PlainText).ToArray(), []);
                result.Add(current);
            }
            else
                current.Rows.Add(cells);
        }
        return result;
    }

    private static HashSet<string> ReadAnchors(string markdown)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var generated = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in WithoutFences(markdown))
        {
            foreach (Match id in Regex.Matches(line, "\\b(?:id|name)\\s*=\\s*[\"'](?<id>[^\"']+)[\"']", RegexOptions.IgnoreCase))
                anchors.Add(WebUtility.HtmlDecode(id.Groups["id"].Value));
            var heading = Regex.Match(line, @"^ {0,3}#{1,6}\s+(.+?)(?:\s+#+)?\s*$");
            if (!heading.Success)
                continue;
            string text = PlainText(heading.Groups[1].Value).ToLowerInvariant();
            var slug = new StringBuilder();
            foreach (char character in text)
            {
                if (character == ' ' || character == '\t')
                    slug.Append('-');
                else if (char.IsLetterOrDigit(character) || character is '-' or '_')
                    slug.Append(character);
            }
            string basis = slug.ToString();
            string candidate = basis;
            for (int suffix = 1; !generated.Add(candidate); suffix++)
                candidate = basis + "-" + suffix;
            anchors.Add(candidate);
        }
        return anchors;
    }

    private static IEnumerable<string> WithoutFences(string markdown)
    {
        char fence = '\0';
        int length = 0;
        foreach (string line in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var match = Regex.Match(line, @"^ {0,3}(`{3,}|~{3,})");
            if (match.Success)
            {
                string marker = match.Groups[1].Value;
                if (fence == '\0')
                {
                    fence = marker[0];
                    length = marker.Length;
                }
                else if (marker[0] == fence && marker.Length >= length)
                    fence = '\0';
                continue;
            }
            if (fence == '\0')
                yield return line;
        }
    }

    private static string PlainText(string markdown)
    {
        string text = Regex.Replace(markdown, @"!?\[([^\]]*)\]\([^)]*\)", "$1");
        text = Regex.Replace(text, "<[^>]*>", "");
        return WebUtility.HtmlDecode(text.Replace("**", "").Replace("__", "").Replace("`", "")).Trim();
    }
}
