using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class ShellTypographyTests
{
    private static string Repo => ProviderContractTests.FindRepository();
    private static string Fonts => Path.Combine(Repo, "ui", "HaloBattery.Settings", "Assets", "OriginalDayFonts");

    [Theory]
    [InlineData("GoogleSans-400.ttf", "Google Sans", 400)]
    [InlineData("GoogleSans-500.ttf", "Google Sans Medium", 500)]
    public void OriginalStaticFacesRetainExactProvenanceUnhintedOutlinesAndLatinCyrillicCoverage(string file, string family, int weight)
    {
        using var source = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Fonts, "SOURCE.json")));
        var expected = source.RootElement.GetProperty("outputs").GetProperty(file);
        byte[] bytes = File.ReadAllBytes(Path.Combine(Fonts, file));
        Assert.Equal(expected.GetProperty("bytes").GetInt32(), bytes.Length);
        Assert.Equal(expected.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var font = new Sfnt(bytes);
        Assert.Contains("glyf", font.Tables.Keys);
        Assert.DoesNotContain("fvar", font.Tables.Keys);
        Assert.DoesNotContain("CFF ", font.Tables.Keys);
        Assert.DoesNotContain("CFF2", font.Tables.Keys);
        Assert.DoesNotContain("fpgm", font.Tables.Keys);
        Assert.DoesNotContain("cvt ", font.Tables.Keys);
        Assert.Equal(0, font.HintedGlyphs);
        Assert.Equal(weight, font.Weight);
        Assert.Equal(expected.GetProperty("weight").GetInt32(), font.Weight);
        Assert.Contains(family, font.Names(1));
        foreach (string id in new[] { "1", "2", "6", "16", "17" })
            Assert.Equal(expected.GetProperty("names").GetProperty(id).EnumerateArray().Select(value => value.GetString()!).Order(StringComparer.Ordinal),
                font.Names(int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal));
        Assert.Equal(978, expected.GetProperty("codepoints").GetInt32());
        Assert.Equal(expected.GetProperty("codepoints").GetInt32(), Enumerable.Range(0, 65536).Count(font.HasGlyph));
        foreach (char character in "Battery100%МышьКлавиатураГарнитураПрогнозЗарядЁёЇїЄєІіҐґӘәҒғҚқҢңӨөҰұҮүҺһ–—‘’“”…")
            Assert.True(font.HasGlyph(character), $"{file} lacks U+{(int)character:X4} '{character}'");
        Assert.False(font.HasGlyph(0x2212)); // The original subset is restored, not the later extended/hinted version.
        Assert.False(font.HasGlyph(0x202f));
    }

    [Fact]
    public void OriginalAssetManifestKeepsThePinnedInputAndOriginalTwoOpsz18Instances()
    {
        using var source = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Fonts, "SOURCE.json")));
        Assert.Equal("d0a87d835a944b8b40d0e82a5651bb59ab97b936a2aeed5946eb57e7b2a3a90a", source.RootElement.GetProperty("input_sha256").GetString());
        Assert.Equal(18, source.RootElement.GetProperty("axes").GetProperty("opsz").GetInt32());
        Assert.Equal(0, source.RootElement.GetProperty("axes").GetProperty("GRAD").GetInt32());
        Assert.Equal(new[] { 400, 500 }, source.RootElement.GetProperty("axes").GetProperty("wght").EnumerateArray().Select(value => value.GetInt32()));
        Assert.Equal(new[] { "GoogleSans-400.ttf", "GoogleSans-500.ttf" },
            source.RootElement.GetProperty("outputs").EnumerateObject().Select(output => output.Name).Order(StringComparer.Ordinal));
        Assert.Contains("SIL OPEN FONT LICENSE", File.ReadAllText(Path.Combine(Fonts, "OFL.txt"), Encoding.UTF8));
        Assert.False(string.IsNullOrWhiteSpace(File.ReadAllText(Path.Combine(Fonts, "TRADEMARKS.md"), Encoding.UTF8)));
    }

    [Fact]
    public void OriginalTwoFontFacesHaveDistinctResourceIdentities()
    {
        var regular = new Sfnt(File.ReadAllBytes(Path.Combine(Fonts, "GoogleSans-400.ttf")));
        var medium = new Sfnt(File.ReadAllBytes(Path.Combine(Fonts, "GoogleSans-500.ttf")));
        Assert.NotEqual(Assert.Single(regular.Names(1)), Assert.Single(medium.Names(1)));
        Assert.NotEqual(Assert.Single(regular.Names(6)), Assert.Single(medium.Names(6)));
        Assert.Equal(400, regular.Weight); Assert.Equal(500, medium.Weight);
    }

    [Fact]
    public void OriginalFlyoutKeepsItsInlineResourceBindingsWithoutLaterTypographyOrSnappingPolicy()
    {
        // This guards the requested source rollback; final shipping captures provide runtime evidence.
        string source = File.ReadAllText(Path.Combine(Repo, "ui", "HaloBattery.Settings", "BatteryDayWindow.cs"));
        Assert.Contains("ms-appx:///Assets/DayFonts/GoogleSans-400.ttf#Google Sans, Segoe UI", source);
        Assert.Contains("ms-appx:///Assets/DayFonts/GoogleSans-500.ttf#Google Sans Medium, Segoe UI", source);
        foreach (string laterChange in new[] { "ShellTypographyPolicy", "FontWeight", "TranslateTransform", "RenderTransform", "LayoutUpdated", "PixelTranslation" })
            Assert.DoesNotContain(laterChange, source);
    }

    [Theory]
    [InlineData(false, "en", 400)]
    [InlineData(true, "en", 600)]
    [InlineData(false, "ru", 400)]
    [InlineData(true, "ru", 600)]
    public void PreservedMenuUsesSystemTextRegularAndSemiboldForEnglishAndRussian(bool header, string language, int weight)
    {
        var binding = ShellTypographyPolicy.MenuBinding(header, language);
        Assert.Equal("Segoe UI Variable Text, Segoe UI", ShellTypographyPolicy.CanonicalFamily);
        Assert.Equal(ShellTypographyPolicy.CanonicalFamily, binding.Family);
        Assert.Equal(weight, binding.Weight);
        Assert.DoesNotContain("Google", binding.Family, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ms-appx:", binding.Family, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null, "Segoe UI Variable Small, Segoe UI")]
    [InlineData("en", "Segoe UI Variable Small, Segoe UI")]
    [InlineData("ru", "Segoe UI Variable Small, Segoe UI")]
    [InlineData("zh-CN", "Segoe UI Variable Small, Microsoft YaHei UI, Microsoft YaHei, Segoe UI")]
    [InlineData("zh-TW", "Segoe UI Variable Small, Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI")]
    [InlineData("ja", "Segoe UI Variable Small, Yu Gothic UI, Meiryo UI, Meiryo, Segoe UI")]
    public void PreservedMenuDetailUsesSmallRegularAndTheExistingScriptFallback(string? language, string expected)
    {
        var detail = ShellTypographyPolicy.MenuDetailBinding(language);
        Assert.Equal(expected, detail.Family);
        Assert.Equal(400, detail.Weight);
        foreach (bool header in new[] { false, true })
        {
            var command = ShellTypographyPolicy.MenuBinding(header, language);
            Assert.Equal(expected.Replace("Segoe UI Variable Small", "Segoe UI Variable Text", StringComparison.Ordinal), command.Family);
            Assert.Equal(header ? 600 : 400, command.Weight);
        }
        Assert.DoesNotContain("Google", detail.Family, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ms-appx:", detail.Family, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReleaseOutputContainsOnlyTheTwoOriginalFontFacesWithTheirNotices()
    {
        string? build = Environment.GetEnvironmentVariable("HALOBATTERY_BUILD_ROOT");
        string root = string.IsNullOrWhiteSpace(build) ? Path.Combine(Repo, "ui", "HaloBattery.Settings", "bin") :
            Path.Combine(build, "bin", "HaloBattery.Settings");
        Assert.True(Directory.Exists(root), "Build the unified Release host first: " + root);
        var copies = Directory.EnumerateFiles(root, "GoogleSans-400.ttf", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("Release"))
            .Select(path => Path.GetDirectoryName(path)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.NotEmpty(copies);
        foreach (string directory in copies) VerifyOutputAssets(directory);
    }

    [Fact]
    public void ExplicitPublishOutputContainsTheExactOriginalFontsAndRequiredNotices()
    {
        string? publish = Environment.GetEnvironmentVariable("HALOBATTERY_PUBLISH_ROOT");
        if (string.IsNullOrWhiteSpace(publish)) return;
        Assert.True(Directory.Exists(publish), "Explicit publish output does not exist: " + publish);
        VerifyOutputAssets(Path.Combine(publish, "Assets", "DayFonts"));
    }

    private static void VerifyOutputAssets(string directory)
    {
        using var source = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Fonts, "SOURCE.json")));
        var files = source.RootElement.GetProperty("outputs").EnumerateObject().Select(output => output.Name).ToArray();
        Assert.Equal(files.Order(StringComparer.Ordinal), Directory.EnumerateFiles(directory, "*.ttf").Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal));
        foreach (string file in files.Concat(new[] { "OFL.txt", "TRADEMARKS.md" }))
        {
            string output = Path.Combine(directory, file);
            Assert.True(File.Exists(output), "Missing original font/license: " + output);
            Assert.Equal(SHA256.HashData(File.ReadAllBytes(Path.Combine(Fonts, file))), SHA256.HashData(File.ReadAllBytes(output)));
        }
        VerifyPreservedAssets(Directory.GetParent(directory)!.Parent!.FullName);
    }

    private static void VerifyPreservedAssets(string host)
    {
        string fontSource = Path.Combine(Repo, "assets", "fonts");
        var preservedFonts = Directory.EnumerateFiles(fontSource, "*.ttf")
            .Concat(Directory.EnumerateFiles(fontSource, "OFL-*.txt")).ToArray();
        Assert.NotEmpty(preservedFonts);
        foreach (string source in preservedFonts)
            AssertSameAsset(source, Path.Combine(host, "Assets", "Fonts", Path.GetFileName(source)));
        AssertSameAsset(Path.Combine(Repo, "assets", "halo.ico"), Path.Combine(host, "Assets", "AppIcon.ico"));
        foreach (string name in new[] { "app-icon-header-dark.svg", "app-icon-header-light.svg" })
            AssertSameAsset(Path.Combine(Repo, "assets", name), Path.Combine(host, "Assets",
                name == "app-icon-header-dark.svg" ? "AppIconHeaderDark.svg" : "AppIconHeaderLight.svg"));
        AssertSameAsset(Path.Combine(Repo, "docs", "licenses", "qlementine-icons-LICENSE.txt"),
            Path.Combine(host, "Assets", "Licenses", "QlementineIcons-LICENSE.txt"));
    }

    private static void AssertSameAsset(string source, string output)
    {
        Assert.True(File.Exists(output), "Missing preserved asset: " + output);
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(source)), SHA256.HashData(File.ReadAllBytes(output)));
    }

    // Read the actual binary font; no font renderer, reflection or external package.
    private sealed class Sfnt
    {
        private readonly byte[] bytes;
        public readonly Dictionary<string, (int Offset, int Length)> Tables = new(StringComparer.Ordinal);
        private readonly int cmap;
        public ushort Weight => U16(Tables["OS/2"].Offset + 4);
        private int Glyphs => U16(Tables["maxp"].Offset + 4);
        public int HintedGlyphs => Enumerable.Range(0, Glyphs).Count(glyph => InstructionCount(glyph) > 0);
        private ushort U16(int position) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(position, 2));
        private uint U32(int position) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(position, 4));
        public Sfnt(byte[] bytes)
        {
            this.bytes = bytes;
            Assert.Equal(0x00010000u, U32(0));
            for (int i = 0; i < U16(4); i++)
            {
                int position = 12 + i * 16;
                string tag = Encoding.ASCII.GetString(bytes, position, 4);
                int offset = checked((int)U32(position + 8)), length = checked((int)U32(position + 12));
                Assert.InRange(offset, 0, bytes.Length); Assert.InRange(length, 0, bytes.Length - offset);
                Tables.Add(tag, (offset, length));
            }
            int table = Tables["cmap"].Offset;
            for (int i = 0; i < U16(table + 2); i++)
            {
                int record = table + 4 + i * 8;
                int candidate = checked(table + (int)U32(record + 4));
                if (U16(candidate) == 4 && (U16(record) == 0 || U16(record) == 3 && U16(record + 2) == 1)) cmap = candidate;
            }
            Assert.True(cmap > 0, "The bundled Latin/Cyrillic subset must expose its Unicode BMP cmap.");
        }
        public IEnumerable<string> Names(int id)
        {
            int table = Tables["name"].Offset, strings = table + U16(table + 4);
            var result = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < U16(table + 2); i++)
            {
                int record = table + 6 + i * 12;
                if (U16(record) is not (0 or 3) || U16(record + 6) != id) continue;
                result.Add(Encoding.BigEndianUnicode.GetString(bytes, strings + U16(record + 10), U16(record + 8)));
            }
            return result;
        }
        public bool HasGlyph(int codepoint) => GlyphId(codepoint) != 0;
        public int GlyphId(int codepoint)
        {
            if (codepoint is < 0 or > 65535) return 0;
            int segments = U16(cmap + 6) / 2;
            for (int i = 0; i < segments; i++)
            {
                int end = U16(cmap + 14 + i * 2);
                if (codepoint > end) continue;
                int start = U16(cmap + 16 + segments * 2 + i * 2);
                if (codepoint < start) return 0;
                int delta = U16(cmap + 16 + segments * 4 + i * 2);
                int rangePosition = cmap + 16 + segments * 6 + i * 2, range = U16(rangePosition);
                if (range == 0) return (codepoint + delta) & 65535;
                int glyph = U16(rangePosition + range + (codepoint - start) * 2);
                return glyph != 0 ? (glyph + delta) & 65535 : 0;
            }
            return 0;
        }
        public int InstructionCount(int glyph)
        {
            int loca = Tables["loca"].Offset;
            bool longOffsets = U16(Tables["head"].Offset + 50) == 1;
            int Offset(int index) => longOffsets ? checked((int)U32(loca + index * 4)) : U16(loca + index * 2) * 2;
            int start = Offset(glyph), end = Offset(glyph + 1);
            if (start == end) return 0;
            int record = Tables["glyf"].Offset + start;
            short contours = unchecked((short)U16(record));
            if (contours >= 0)
            {
                int lengthPosition = record + 10 + contours * 2;
                return lengthPosition + 2 <= Tables["glyf"].Offset + end ? U16(lengthPosition) : 0;
            }
            int component = record + 10;
            ushort flags;
            bool hasInstructions = false;
            do
            {
                flags = U16(component); component += 4;
                hasInstructions |= (flags & 256) != 0;
                component += (flags & 1) != 0 ? 4 : 2;
                if ((flags & 8) != 0) component += 2;
                else if ((flags & 64) != 0) component += 4;
                else if ((flags & 128) != 0) component += 8;
            } while ((flags & 32) != 0);
            return hasInstructions ? U16(component) : 0;
        }
        public int GaspBehavior(int ppem)
        {
            int table = Tables["gasp"].Offset;
            for (int i = 0; i < U16(table + 2); i++)
            {
                int range = table + 4 + i * 4;
                if (ppem <= U16(range)) return U16(range + 2);
            }
            return 0;
        }
    }
}
