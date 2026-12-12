using System.IO.Compression;
using System.Text.Json;
using HaloBattery.Core.Rendering;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class PercentagePythonParityTests(ITestOutputHelper output)
{
    private static readonly Lazy<JsonElement> Oracle = new(ReadOracle);

    public static IEnumerable<object[]> Frames() => Oracle.Value.GetProperty("frames").EnumerateArray()
        .Select(row => new object[] { row.GetProperty("level").GetInt32(), row.GetProperty("size").GetInt32(),
            row.GetProperty("light").GetBoolean(), row.GetProperty("classic").GetBoolean() });

    public static IEnumerable<object[]> BoxFrames()
    {
        foreach (int level in new[] { 34, 60, 90, 100 })
            foreach (int size in new[] { 16, 20, 24, 32 }) yield return [level, size];
    }

    [Theory]
    [MemberData(nameof(Frames))]
    public void PercentageStaysCloseToIndependentPython118(int level, int size, bool light, bool classic)
    {
        var row = Oracle.Value.GetProperty("frames").EnumerateArray().Single(row =>
            row.GetProperty("level").GetInt32() == level && row.GetProperty("size").GetInt32() == size &&
            row.GetProperty("light").GetBoolean() == light && row.GetProperty("classic").GetBoolean() == classic);
        byte[] expected = row.GetProperty("bgra").GetBytesFromBase64();
        byte[] ring = row.GetProperty("ring").GetBytesFromBase64();
        using var renderer = new IconRenderer();
        var options = new IconRenderOptions(level, Size: size, LightTaskbar: light, ClassicRing: classic, Percentage: true);
        var actual = renderer.Render(options).BgraPremultiplied;
        Assert.Equal(expected.Length, actual.Length);
        double error = 0, expectedInk = 0, actualInk = 0;
        for (int i = 0; i < actual.Length; i++) error += Math.Abs(actual[i] - expected[i]);
        for (int i = 3; i < actual.Length; i += 4)
        {
            expectedInk += Math.Max(0, expected[i] - ring[i]);
            actualInk += Math.Max(0, actual[i] - ring[i]);
        }
        double mae = error / actual.Length, coverageDifference = Math.Abs(actualInk / expectedInk - 1);
        // Independent Pillow/FreeType pixels, not old C# output. Preserve a small
        // measured backend residual while rejecting the former oversized digits.
        Assert.InRange(mae, 0, 3.0);
        Assert.InRange(coverageDifference, 0, .06);
        using var icon = renderer.RenderHIcon(options);
        Assert.False(icon.IsInvalid);
        var native = icon.Inspect();
        Assert.Equal(size, native.Width); Assert.Equal(size, native.Height);
        for (int i = 3; i < actual.Length; i += 4) Assert.Equal(actual[i], native.Bgra[i]);
        output.WriteLine($"{level}/{size}/{light}/{classic}: Python MAE={mae:F4}/255, digit coverage difference={coverageDifference:P3}");
    }

    [Theory]
    [MemberData(nameof(BoxFrames))]
    public void NumericBoxReductionExactlyMatchesPillow(int level, int size)
    {
        var row = Oracle.Value.GetProperty("box").EnumerateArray().Single(row => row.GetProperty("level").GetInt32() == level);
        byte[] master = row.GetProperty("master").GetBytesFromBase64();
        byte[] expected = row.GetProperty("outputs").GetProperty(size.ToString(System.Globalization.CultureInfo.InvariantCulture)).GetBytesFromBase64();
        Assert.Equal(expected, IconRenderer.ReducePercentageMask(master, size));
    }

    [Fact]
    public void OracleIsPinnedToPythonTagAndExactSystemFontSource()
    {
        var source = Oracle.Value.GetProperty("source");
        Assert.Equal("38fd57a3a793d623710ed6ca14b6405e2b8b1ea5", source.GetProperty("Commit").GetString());
        Assert.Equal("bb3d42520fd27e15fb1f93871e0259ac1e4c3eae3350c7945270e7e38c7c9757", source.GetProperty("SourceSHA256").GetString());
        Assert.Equal("b169e636719880976a97e94e3b1cb3dbe5f4a38eabc037bf9f2a9165154c3ad2", source.GetProperty("FontSHA256").GetString());
        Assert.Equal(256, IconRenderer.PercentageMasterSize);
        Assert.Equal(64, Oracle.Value.GetProperty("frames").GetArrayLength());
    }

    [Fact]
    public void NumberBuffersAreBoundedAndReleasedWithoutAffectingGlyphCaching()
    {
        using var renderer = new IconRenderer();
        for (int level = 0; level <= 100; level++)
        {
            renderer.Render(new(level, Size: new[] { 16, 20, 24, 32 }[level % 4], Percentage: true));
            Assert.InRange(renderer.CachedPercentageImageCount, 1, 4);
        }
        Assert.Equal(0, renderer.CachedGlyphCount);
        renderer.Dispose();
        Assert.Equal(0, renderer.CachedPercentageImageCount);
        Assert.Throws<ArgumentException>(() => IconRenderer.ReducePercentageMask(new byte[64], 16));
        Assert.Throws<ArgumentException>(() => IconRenderer.ReducePercentageMask(new byte[256 * 256], 17));
    }

    private static JsonElement ReadOracle()
    {
        string path = Path.Combine(ProviderContractTests.FindRepository(), "tests", "HaloBattery.Tests", "RenderingReferences", "percentage-python-118.json.gz");
        using var stream = File.OpenRead(path);
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var document = JsonDocument.Parse(gzip);
        return document.RootElement.Clone();
    }
}
