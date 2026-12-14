using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using HaloBattery.Core.Rendering;
using SkiaSharp;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class PercentageHIconParityTests(ITestOutputHelper output)
{
    private const string EmbeddedFont = "HaloBattery.Rendering.GoogleSansMedium";
    private sealed record Baseline(string Name, int Size, string Kind, bool Light, bool RingOnly, byte[] Bgra);
    private static readonly Lazy<IReadOnlyDictionary<string, Baseline>> GlyphBaseline = new(ReadBaseline);

    public static IEnumerable<object[]> RequestedVectors()
    {
        foreach (bool light in new[] { false, true })
        foreach (int size in new[] { 16, 20, 24, 32 })
        foreach (int level in new[] { 0, 5, 50, 67, 74, 90, 100 })
            yield return [level, size, light];
    }

    public static IEnumerable<object[]> UnchangedGlyphVectors() => GlyphBaseline.Value.Keys
        .Order(StringComparer.Ordinal).Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(RequestedVectors))]
    public void PercentageInkIsCenteredClearOfBothRingStylesAndSurvivesNativeHIcon(int level, int size, bool light)
    {
        using var renderer = new IconRenderer();
        foreach (bool classic in new[] { false, true })
        {
            var options = new IconRenderOptions(level, Size: size, LightTaskbar: light, Percentage: true, ClassicRing: classic);
            var frame = renderer.Render(options);
            var ring = renderer.Render(options with { RingOnly = true });
            AssertPremultiplied(frame);
            Assert.Equal(frame.BgraPremultiplied, renderer.Render(options).BgraPremultiplied);
            var ink = DifferenceInk(frame, ring);
            Assert.NotEmpty(ink);
            int left = ink.Min(point => point.X), right = ink.Max(point => point.X);
            int top = ink.Min(point => point.Y), bottom = ink.Max(point => point.Y);
            double centerX = (left + right + 1) / 2d, centerY = (top + bottom + 1) / 2d;
            Assert.InRange(Math.Abs(centerX - size / 2d), 0, 1);
            Assert.InRange(Math.Abs(centerY - size / 2d), 0, 1);
            // Measure actual nontrivial raster coverage, allowing one antialias
            // pixel on each edge beyond the vector's40x30/64 fit rectangle.
            Assert.InRange(right - left + 1, 1, (int)Math.Ceiling(size * 40d / 64) + 2);
            Assert.InRange(bottom - top + 1, 1, (int)Math.Ceiling(size * 30d / 64) + 2);
            var geometry = IconRenderer.RingGeometry(size, classic);
            double innerRadius = geometry.Radius - geometry.StrokeWidth / 2;
            double maximumRadius = ink.Max(point => Radius(point.X, point.Y, size));
            double clearance = innerRadius - maximumRadius;
            Assert.True(clearance >= 0, $"{level}/{size}/{light}/{classic}: ink enters ring interior edge by {-clearance:F3}px");
            foreach (var point in ink)
                Assert.True(ring.BgraPremultiplied[(point.Y * size + point.X) * 4 + 3] < 32,
                    $"{level}/{size}/{light}/{classic}: visible digit overlaps ring at {point}");
            // The ring's outer stroke must be byte-identical; this catches a
            // text/filter change leaking out of the center into accepted artwork.
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (Radius(x, y, size) >= innerRadius + .5)
                    Assert.Equal(ring.BgraPremultiplied.AsSpan((y * size + x) * 4, 4).ToArray(),
                        frame.BgraPremultiplied.AsSpan((y * size + x) * 4, 4).ToArray());
            AssertNativeRoundTrip(renderer, options, frame);
            output.WriteLine($"level={level} size={size} light={light} classic={classic}: ink={left},{top}..{right},{bottom}; center={centerX:F2},{centerY:F2}; radial-clearance={clearance:F3}px");
        }
        Assert.Equal("Segoe UI", renderer.PercentageFontFamily);
    }

    [Fact]
    public void PercentageUsesReleaseSegoeBoldAndDoesNotEmbedGoogleSans()
    {
        Assert.Null(typeof(IconRenderer).Assembly.GetManifestResourceStream(EmbeddedFont));
        using var renderer = new IconRenderer();
        Assert.False(renderer.PercentageFontLoaded);
        Assert.Equal("Segoe UI", renderer.PercentageFontFamily);
        using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(face, 16);
        using var style = face.FontStyle;
        Assert.Equal(700, style.Weight);
        Assert.True(font.ContainsGlyphs("0123456789"));
    }

    [Theory]
    [MemberData(nameof(UnchangedGlyphVectors))]
    public void EveryCapturedGlyphAndRingRemainsExactlyEqualToAcceptedBefore(string name)
    {
        var expected = GlyphBaseline.Value[name];
        using var renderer = new IconRenderer();
        var actual = renderer.Render(new(50, Size: expected.Size, Kind: expected.Kind, LightTaskbar: expected.Light, RingOnly: expected.RingOnly));
        Assert.Equal(expected.Bgra, actual.BgraPremultiplied);
        Assert.False(renderer.PercentageFontLoaded);
    }

    [Fact]
    public void GlyphRingAndUnknownPercentageNeverOpenThePercentageFont()
    {
        int opens = 0;
        using var renderer = new IconRenderer(() => { opens++; return null; });
        foreach (int size in new[] { 16, 20, 24, 32 })
        {
            renderer.Render(new(50, Size: size, Kind: "mouse"));
            renderer.Render(new(50, Size: size, RingOnly: true, Percentage: true));
            var unknown = new IconRenderOptions(null, Size: size, Percentage: true, Charging: true);
            Assert.Equal(renderer.Render(unknown with { Percentage = false }).BgraPremultiplied, renderer.Render(unknown).BgraPremultiplied);
        }
        Assert.Equal(0, opens); Assert.False(renderer.PercentageFontLoaded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrCorruptFontUsesOneOwnedSafeFallback(bool corrupt)
    {
        int opens = 0;
        using var renderer = new IconRenderer(() =>
        {
            opens++;
            if (corrupt) throw new ArgumentException("Injected unavailable system face.");
            return null;
        });
        Assert.False(renderer.PercentageFontLoaded);
        foreach (var level in new[] { 0, 5, 50, 67, 74, 90, 100 })
        {
            var frame = renderer.Render(new(level, Percentage: true, Size: 20));
            AssertPremultiplied(frame);
            Assert.NotEmpty(DifferenceInk(frame, renderer.Render(new(level, RingOnly: true, Size: 20))));
        }
        Assert.Equal(1, opens); Assert.True(renderer.PercentageFontLoaded);
        Assert.DoesNotContain("Google", renderer.PercentageFontFamily, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FontReadFailureFallsBackAndLoadedFaceRetiresWithRenderer()
    {
        var renderer = new IconRenderer(() => throw new IOException("Injected missing font data."));
        AssertPremultiplied(renderer.Render(new(74, Percentage: true)));
        Assert.True(renderer.PercentageFontLoaded);
        renderer.Dispose(); renderer.Dispose();
        Assert.False(renderer.PercentageFontLoaded);
        Assert.Throws<ObjectDisposedException>(() => renderer.Render(new(74, Percentage: true)));
        Assert.Throws<ObjectDisposedException>(() => renderer.PercentageFontFamily);
    }

    [Theory]
    [InlineData(16)] [InlineData(20)] [InlineData(24)] [InlineData(32)]
    public void PercentageKeepsPriorityAndOfflineChargingSemantics(int size)
    {
        using var renderer = new IconRenderer();
        var options = new IconRenderOptions(74, Size: size, Percentage: true);
        Assert.Equal(renderer.Render(options).BgraPremultiplied,
            renderer.Render(options with { Filled = true, Kind = "unknown", Brand = "xbox", BrandColor = true, CustomSvg = "invalid-but-unselected-svg" }).BgraPremultiplied);
        var off = options with { Online = false };
        Assert.Equal(renderer.Render(off).BgraPremultiplied, renderer.Render(off with { Charging = true }).BgraPremultiplied);
        var charged = options with { Charging = true };
        var chargedRing = renderer.Render(charged with { RingOnly = true });
        Assert.NotEmpty(DifferenceInk(renderer.Render(charged), chargedRing));
        Assert.NotEqual(renderer.Render(charged).BgraPremultiplied, renderer.Render(charged with { AnimationPhase = .5 }).BgraPremultiplied);
    }

    [Fact]
    public void RepeatedPercentageHIconsDoNotAccumulateGdiOrUserHandles()
    {
        using var renderer = new IconRenderer();
        foreach (int size in new[] { 16, 20, 24, 32 })
        {
            using var warm = renderer.RenderHIcon(new(74, Percentage: true, Size: size));
            _ = warm.Inspect();
        }
        uint gdi = GetGuiResources(GetCurrentProcess(), 0), user = GetGuiResources(GetCurrentProcess(), 1);
        for (int i = 0; i < 280; i++)
        {
            var options = new IconRenderOptions(new[] { 0, 5, 50, 67, 74, 90, 100 }[i % 7],
                Size: new[] { 16, 20, 24, 32 }[i % 4], Percentage: true, LightTaskbar: i % 2 == 0);
            var icon = renderer.RenderHIcon(options);
            Assert.False(icon.IsInvalid); icon.Dispose(); Assert.True(icon.IsClosed);
        }
        // Only growth is a leak. Other objects in the test process (finalizers, other tests' windows)
        // can free handles meanwhile, so a lower count passes, as in RenderingTests.
        Assert.InRange(GetGuiResources(GetCurrentProcess(), 0), 0u, gdi + 1);
        Assert.InRange(GetGuiResources(GetCurrentProcess(), 1), 0u, user + 1);
    }

    private static void AssertPremultiplied(RenderedIcon frame)
    {
        Assert.Equal(frame.Size * frame.Size * 4, frame.BgraPremultiplied.Length);
        Assert.Equal(0, frame.BgraPremultiplied[3]);
        for (int i = 0; i < frame.BgraPremultiplied.Length; i += 4)
        {
            byte alpha = frame.BgraPremultiplied[i + 3];
            for (int channel = 0; channel < 3; channel++) Assert.InRange(frame.BgraPremultiplied[i + channel], 0, alpha);
        }
    }
    private static List<(int X, int Y)> DifferenceInk(RenderedIcon frame, RenderedIcon ring)
    {
        var result = new List<(int, int)>();
        for (int y = 0; y < frame.Size; y++)
        for (int x = 0; x < frame.Size; x++)
        {
            int alpha = (y * frame.Size + x) * 4 + 3;
            if (frame.BgraPremultiplied[alpha] - ring.BgraPremultiplied[alpha] >= 16) result.Add((x, y));
        }
        return result;
    }
    private static double Radius(int x, int y, int size) => Math.Sqrt(Math.Pow(x + .5 - size / 2d, 2) + Math.Pow(y + .5 - size / 2d, 2));
    private static void AssertNativeRoundTrip(IconRenderer renderer, IconRenderOptions options, RenderedIcon expected)
    {
        using var icon = renderer.RenderHIcon(options);
        Assert.False(icon.IsInvalid);
        var actual = icon.Inspect();
        Assert.Equal(expected.Size, actual.Width); Assert.Equal(expected.Size, actual.Height);
        Assert.True(actual.SemitransparentPixels > expected.Size);
        for (int i = 0; i < actual.Bgra.Length; i += 4)
        {
            Assert.Equal(expected.BgraPremultiplied[i + 3], actual.Bgra[i + 3]);
            for (int channel = 0; channel < 3; channel++)
                Assert.InRange(Math.Abs((actual.Bgra[i + channel] * actual.Bgra[i + 3] + 127) / 255 - expected.BgraPremultiplied[i + channel]), 0, 1);
        }
    }
    private static IReadOnlyDictionary<string, Baseline> ReadBaseline()
    {
        string file = Path.Combine(ProviderContractTests.FindRepository(), "tests", "HaloBattery.Tests", "RenderingReferences", "percent-glyph-baseline.json");
        using var data = JsonDocument.Parse(File.ReadAllBytes(file));
        Assert.Equal("accepted-82BB-before", data.RootElement.GetProperty("sourceLabel").GetString());
        Assert.Equal("453b6b938e86249585cb817f977e4b743d9327fd242eaf35121395653966cf79", data.RootElement.GetProperty("sourceCoreSHA256").GetString());
        var result = new Dictionary<string, Baseline>(StringComparer.Ordinal);
        foreach (var row in data.RootElement.GetProperty("rows").EnumerateArray())
        {
            byte[] bgra = Convert.FromHexString(row.GetProperty("bgraHex").GetString()!);
            Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bgra)));
            var frame = new Baseline(row.GetProperty("name").GetString()!, row.GetProperty("size").GetInt32(),
                row.GetProperty("kind").GetString()!, row.GetProperty("lightTaskbar").GetBoolean(), row.GetProperty("ringOnly").GetBoolean(), bgra);
            Assert.Equal(frame.Size * frame.Size * 4, bgra.Length); result.Add(frame.Name, frame);
        }
        Assert.Equal(120, result.Count);
        return result;
    }
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
}
