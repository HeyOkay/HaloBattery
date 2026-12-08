using System.IO.Compression;
using System.Text.Json;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class SelectedIconRendererTests
{
    // Same frozen Python-selected PNG masters as SettingsPreviewRegressionTests.
    private const string CustomFixturesGzip = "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";
    private static VerifiedPreviewGlyphData Fixture(string name)
    {
        using var source = new MemoryStream(Convert.FromBase64String(CustomFixturesGzip));
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var fixtures = JsonDocument.Parse(gzip);
        var row = fixtures.RootElement.EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
        return new(Convert.FromBase64String(row.GetProperty("png").GetString()!),
            row.GetProperty("mode").GetString()!, RendererRevision: row.GetProperty("rendererRevision").GetString());
    }

    [Theory]
    [InlineData("mono", 16)] [InlineData("mono", 20)] [InlineData("mono", 24)] [InlineData("mono", 32)]
    [InlineData("color", 16)] [InlineData("color", 20)] [InlineData("color", 24)] [InlineData("color", 32)]
    [InlineData("mixed", 16)] [InlineData("mixed", 20)] [InlineData("mixed", 24)] [InlineData("mixed", 32)]
    [InlineData("legacy", 16)] [InlineData("legacy", 20)] [InlineData("legacy", 24)] [InlineData("legacy", 32)]
    public void PhysicalFramesKeepFrozenRingPixelsAndPremultipliedContract(string name, int size)
    {
        using var basis = new IconRenderer();
        using var selected = new SelectedIconRenderer(basis);
        var glyph = Fixture(name);
        foreach (bool classic in new[] { false, true })
        {
            var options = new IconRenderOptions(42, Charging: true, Size: size, ClassicRing: classic, AnimationPhase: .25);
            var ring = basis.Render(options with { RingOnly = true }).BgraPremultiplied;
            var actual = selected.Render(options, glyph);
            Assert.Equal(size, actual.Size);
            Assert.Equal(size * size * 4, actual.BgraPremultiplied.Length);
            Assert.False(ring.AsSpan().SequenceEqual(actual.BgraPremultiplied));
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                int p = (y * size + x) * 4;
                if (Math.Pow(x + .5 - size / 2d, 2) + Math.Pow(y + .5 - size / 2d, 2) > Math.Pow(.42 * size, 2))
                    Assert.True(ring.AsSpan(p, 4).SequenceEqual(actual.BgraPremultiplied.AsSpan(p, 4)), $"Ring changed at {x},{y}");
                for (int c = 0; c < 3; c++) Assert.InRange(actual.BgraPremultiplied[p + c], 0, actual.BgraPremultiplied[p + 3]);
            }
        }
    }

    [Theory]
    [InlineData("mono")] [InlineData("color")] [InlineData("mixed")]
    public void ThemeAndConnectivityRespectSelectedMaster(string name)
    {
        using var basis = new IconRenderer();
        using var selected = new SelectedIconRenderer(basis);
        var glyph = Fixture(name);
        var options = new IconRenderOptions(65, Size: 32);
        var dark = selected.Render(options, glyph).BgraPremultiplied;
        var light = selected.Render(options with { LightTaskbar = true }, glyph).BgraPremultiplied;
        var offline = selected.Render(options with { Online = false }, glyph).BgraPremultiplied;
        int darkAlpha = 0, offlineAlpha = 0;
        bool chromatic = false, themeChanged = false;
        for (int y = 8; y < 24; y++) for (int x = 8; x < 24; x++)
        {
            int p = (y * 32 + x) * 4;
            darkAlpha += dark[p + 3]; offlineAlpha += offline[p + 3];
            chromatic |= dark[p] != dark[p + 1] || dark[p + 1] != dark[p + 2];
            themeChanged |= !dark.AsSpan(p, 4).SequenceEqual(light.AsSpan(p, 4));
        }
        Assert.True(darkAlpha > offlineAlpha);
        Assert.Equal(name != "mono", chromatic);
        Assert.Equal(name != "color", themeChanged);
    }

    [Fact]
    public void BuiltinAndExplicitDisplayModesKeepExistingFastPaths()
    {
        using var basis = new IconRenderer();
        using var selected = new SelectedIconRenderer(basis);
        var glyph = Fixture("mono") with { BuiltinKind = "headset" };
        var options = new IconRenderOptions(65, Size: 24, Filled: true, Brand: "xbox", BrandColor: true);
        Assert.Equal(basis.Render(options with { Kind = "headset", Filled = false, Brand = "default", BrandColor = false }).BgraPremultiplied,
            selected.Render(options, glyph).BgraPremultiplied);
        foreach (var mode in new[] { options with { RingOnly = true }, options with { Percentage = true } })
            Assert.Equal(basis.Render(mode).BgraPremultiplied, selected.Render(mode, glyph).BgraPremultiplied);
        Assert.Equal(basis.Render(options).BgraPremultiplied, selected.Render(options, null).BgraPremultiplied);
    }

    [Fact]
    public void BuiltinValidationCachesOnlyBoundedDigestsAndRejectsChangedSource()
    {
        using var basis = new IconRenderer();
        var selected = new SelectedIconRenderer(basis);
        var glyph = Fixture("mono") with { BuiltinKind = "headset" };
        selected.Render(new(65), glyph);
        selected.Render(new(65, Charging: true, AnimationPhase: .25), glyph);
        Assert.Equal(1, selected.CachedBuiltinValidationCount);
        Assert.Equal(0, selected.CachedGlyphCount);
        // A mutated master must never inherit validation merely because it has
        // the same selected builtin/revision or the same byte-array identity.
        var changed = glyph with { MasterPng = (byte[])glyph.MasterPng.Clone() };
        changed.MasterPng[0] = 0;
        Assert.Throws<InvalidDataException>(() => selected.Render(new(65), changed));
        Assert.Equal(1, selected.CachedBuiltinValidationCount);
        // PNG trailing bytes preserve the decoded artwork while changing its
        // content digest, exercising eviction with independently valid sources.
        for (int i = 0; i < 8; i++)
        {
            var bytes = new byte[glyph.MasterPng.Length + i + 1];
            glyph.MasterPng.CopyTo(bytes, 0);
            bytes[^1] = (byte)i;
            selected.Render(new(65), glyph with { MasterPng = bytes });
            Assert.InRange(selected.CachedBuiltinValidationCount, 1, 4);
        }
        selected.Dispose();
        Assert.Equal(0, selected.CachedBuiltinValidationCount);
        Assert.Equal(0, selected.CachedGlyphCount);
    }
    [Fact]
    public void InvalidSelectionsFailClosedAndDisposalDoesNotOwnBaseRenderer()
    {
        using var basis = new IconRenderer();
        var selected = new SelectedIconRenderer(basis);
        var glyph = Fixture("color");
        Assert.Throws<InvalidDataException>(() => selected.Render(new(65), glyph with { MasterPng = [1, 2, 3] }));
        Assert.Throws<InvalidDataException>(() => selected.Render(new(65), glyph with { Mode = "monochrome" }));
        Assert.Throws<ArgumentOutOfRangeException>(() => selected.Render(new(65, Size: 17), glyph));
        Assert.Throws<ArgumentOutOfRangeException>(() => selected.Render(new(-1), glyph));
        Assert.Throws<ArgumentOutOfRangeException>(() => selected.RenderGlyphPng(glyph, 193, false));
        for (int i = 0; i < 12; i++)
        {
            selected.Render(new(65, Size: i % 2 == 0 ? 16 : 32, LightTaskbar: i % 3 == 0, Online: i % 4 == 0), glyph);
            Assert.InRange(selected.CachedGlyphCount, 1, 4);
        }
        foreach (int size in new[] { 8, 24, 80, 192 })
        {
            using var png = SKBitmap.Decode(selected.RenderGlyphPng(glyph, size, false));
            Assert.NotNull(png); Assert.Equal(size, png.Width); Assert.Equal(size, png.Height);
        }
        selected.Dispose(); selected.Dispose();
        Assert.Equal(0, selected.CachedGlyphCount);
        Assert.Throws<ObjectDisposedException>(() => selected.Render(new(65), glyph));
        Assert.NotEmpty(basis.Render(new(65)).BgraPremultiplied);
    }
}