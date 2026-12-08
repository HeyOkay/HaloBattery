using System.Runtime.InteropServices;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class SettingsPreviewRegressionTests
{
    // Four independent Python input masters and their 32 frozen output hashes.
    // Gzip keeps the paired 2048px mixed master compact; no runtime source path.
    private const string CustomFixturesGzip = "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";
    // Frozen Python 1.18 icons.py SHA256:
    // 978aa9143d14ce6395db48b7f46f208b4970e3b27d464473694803ef75c4292d.
    // Source PNGs exported independently by generate_preview_artwork.py, Pillow 12.2.0.
    // Expected hashes normalize source straight RGBA to BGRA with (channel*alpha+127)/255.
    // Actual PNGs use the identical conversion, including transparent RGB normalization.
    private const string SourceFixtures = """
[{"name":"mouse65","level":65,"charging":false,"online":true,"lightTaskbar":false,"kind":"mouse","classic":false,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"0bac9b18f1e5d62e73fef73cf905dde1a1f1faab0f4aa671a12d2e411238f6b2","background_premul_sha256":"3d888ab071c30d3b60d1a53735edc99a25209ba38a7b1803655fc54492f86373"},{"name":"headset100","level":100,"charging":false,"online":true,"lightTaskbar":false,"kind":"headset","classic":false,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"93492067334a3eb12e6ea860f0584b6a6125b03aadf7eb07a9f59680211eb446","background_premul_sha256":"3da244ab2e451c4529cff33219ff860befb1edf4bbc7d550d03e97cf8cbfea16"},{"name":"low1classic","level":1,"charging":false,"online":true,"lightTaskbar":true,"kind":"keyboard","classic":true,"percentage":false,"filled":true,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"bf881b6d68da8d2a3d92e25428a6d28f2aad9ea39389a0681d92aed68364d066","background_premul_sha256":"e237ee0113664380da6d046dfa9b0dc05e2b949c34746d3d9ad6fc6dfc0990d2"},{"name":"zeroPercent","level":0,"charging":false,"online":true,"lightTaskbar":true,"kind":"mouse","classic":false,"percentage":true,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"164872696273b8cba1aacc03952ff8167df82c7819fe422238d5c0ed75b6bd88","background_premul_sha256":"164872696273b8cba1aacc03952ff8167df82c7819fe422238d5c0ed75b6bd88"},{"name":"charge42","level":42,"charging":true,"online":true,"lightTaskbar":false,"kind":"headset","classic":false,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0.2777777777777778,"forceActive":false,"premul_sha256":"66f28a5ee32575f48310063383b9697bb9531b14a4350e8095a576f7b4972de7","background_premul_sha256":"3da244ab2e451c4529cff33219ff860befb1edf4bbc7d550d03e97cf8cbfea16"},{"name":"unknownCharge","level":null,"charging":true,"online":true,"lightTaskbar":true,"kind":"gamepad","classic":true,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0.18888888888888888,"forceActive":false,"premul_sha256":"2dbb44c47f0c3b8f1e4469f0536e0112887aa9951d496d74401483d5727a47eb","background_premul_sha256":"68b54c572cf5b63f54a11c677a73cc40cb74666f7cd31d9bf688690a735c9519"},{"name":"offline42","level":42,"charging":false,"online":false,"lightTaskbar":false,"kind":"mouse","classic":true,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"853c5d5953d9dcf94d0f83ccdbb33f85950fcc986b421130bb83573109905d0b","background_premul_sha256":"853c5d5953d9dcf94d0f83ccdbb33f85950fcc986b421130bb83573109905d0b"},{"name":"xboxColor","level":78,"charging":false,"online":true,"lightTaskbar":false,"kind":"gamepad","classic":false,"percentage":false,"filled":false,"brand":"xbox","brandColor":true,"phase":0,"forceActive":false,"premul_sha256":"e0b0fb4b58bfc112625ab61c10aa50ffbd8e5c304decb17d6f905817f7241bfc","background_premul_sha256":"319d3d78d3fda07d8b4082ebc2b24b95281f405390e0b0146f3c5bb32bd74b8b"},{"name":"empty","level":null,"charging":false,"online":false,"lightTaskbar":false,"kind":"","classic":false,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"6063db0eae7a599a3b1c68e92c3a2bfce9108e21b002e90bcec3508364a0e878","background_premul_sha256":"6063db0eae7a599a3b1c68e92c3a2bfce9108e21b002e90bcec3508364a0e878"},{"name":"percent65","level":65,"charging":false,"online":true,"lightTaskbar":false,"kind":"mouse","classic":false,"percentage":true,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":false,"premul_sha256":"b2e96c4d28465e8801918b06e8c1a986a5e169ce6e56f048ae2a81bc0bfe6775","background_premul_sha256":"925daa23104374b9a2596309381bb5a2f9e49d7ac3d03b85e4766b37da31d798"},{"name":"pausedUnknown","level":null,"charging":false,"online":true,"lightTaskbar":true,"kind":"mouse","classic":true,"percentage":false,"filled":false,"brand":"default","brandColor":false,"phase":0,"forceActive":true,"premul_sha256":"b0a55ce0b2c27d5a46743886a5407fe4223f6702615ea85bfb50715673d055f9","background_premul_sha256":"cba7fdb67d4f897e64fa69d5a7835eaa8c885ade8f0c78057e76a0315ad9d997"}]
""";

    [Theory]
    [InlineData("mouse65")]
    [InlineData("headset100")]
    [InlineData("low1classic")]
    [InlineData("zeroPercent")]
    [InlineData("charge42")]
    [InlineData("unknownCharge")]
    [InlineData("offline42")]
    [InlineData("xboxColor")]
    [InlineData("empty")]
    [InlineData("percent65")]
    [InlineData("pausedUnknown")]
    public void FullFrameAndTransitionBackgroundMatchFrozenPythonPixels(string name)
    {
        using var fixtures = JsonDocument.Parse(SourceFixtures);
        var fixture = fixtures.RootElement.EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);
        int? level = fixture.GetProperty("level").ValueKind == JsonValueKind.Null ? null : fixture.GetProperty("level").GetInt32();
        var options = new IconRenderOptions(level, fixture.GetProperty("charging").GetBoolean(),
            fixture.GetProperty("online").GetBoolean(), 80, fixture.GetProperty("kind").GetString()!,
            fixture.GetProperty("lightTaskbar").GetBoolean(), Filled: fixture.GetProperty("filled").GetBoolean(),
            Percentage: fixture.GetProperty("percentage").GetBoolean(), RingOnly: name == "empty",
            ClassicRing: fixture.GetProperty("classic").GetBoolean(), ForceActive: fixture.GetProperty("forceActive").GetBoolean(),
            AnimationPhase: fixture.GetProperty("phase").GetDouble(), Brand: fixture.GetProperty("brand").GetString()!,
            BrandColor: fixture.GetProperty("brandColor").GetBoolean());
        using var renderer = new SettingsPreviewRenderer();
        var packet = renderer.Render(options, true);
        Assert.Equal(fixture.GetProperty("premul_sha256").GetString(), PixelHash(packet.Png));
        Assert.True(packet.Transition.HasValue);
        Assert.Equal(fixture.GetProperty("background_premul_sha256").GetString(),
            PixelHash(packet.Transition.Value.GetProperty("background").GetString()!));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, .02)]
    [InlineData(65, .65)]
    [InlineData(100, 1)]
    public void TransitionCarriesSourcePercentageFloorAndPhysicalGeometry(int level, double fraction)
    {
        using var renderer = new SettingsPreviewRenderer();
        foreach (bool classic in new[] { false, true })
        {
            var packet = renderer.Render(new(level, Size: 80, ClassicRing: classic), true);
            var ring = packet.Transition!.Value;
            Assert.Equal(fraction, ring.GetProperty("level").GetDouble(), 6);
            Assert.Equal(classic ? 35.3125 : 36.875, ring.GetProperty("radius").GetDouble());
            Assert.Equal(classic ? 8.125 : 5, ring.GetProperty("width").GetDouble());
            Assert.True(ring.GetProperty("eligible").GetBoolean());
            Assert.Equal(4, ring.GetProperty("color").GetArrayLength());
            Assert.All(ring.GetProperty("color").EnumerateArray(), component => Assert.InRange(component.GetInt32(), 0, 255));
        }
    }

    [Fact]
    public void OrdinaryChargingFramesDoNotReplaceSelectionMetadata()
    {
        using var renderer = new SettingsPreviewRenderer();
        var options = new IconRenderOptions(42, Charging: true, Size: 80);
        var selection = renderer.Render(options, true);
        var savedRing = selection.Transition!.Value.GetRawText();
        var ordinary = renderer.Render(options with { AnimationPhase = .5 }, false);
        Assert.Null(ordinary.Transition);
        Assert.NotEqual(PixelHash(selection.Png), PixelHash(ordinary.Png));
        Assert.Equal(savedRing, selection.Transition.Value.GetRawText());
        Assert.False(renderer.Render(options with { Level = null }, true).Transition!.Value.GetProperty("eligible").GetBoolean());
        Assert.False(renderer.Render(options with { Online = false }, true).Transition!.Value.GetProperty("eligible").GetBoolean());
    }

    [Fact]
    public void ChargingAnimationIsLiveForKnownAndUnknownLevelsButStaticOffline()
    {
        using var renderer = new SettingsPreviewRenderer();
        foreach (int? level in new int?[] { null, 42 })
        {
            var options = new IconRenderOptions(level, Charging: true, Size: 80);
            Assert.NotEqual(PixelHash(renderer.Render(options, false).Png),
                PixelHash(renderer.Render(options with { AnimationPhase = .5 }, false).Png));
            options = options with { Online = false };
            Assert.Equal(PixelHash(renderer.Render(options, false).Png),
                PixelHash(renderer.Render(options with { AnimationPhase = .5 }, false).Png));
        }
    }

    [Fact]
    public void ChangesToDeviceThemeStyleAndArtworkProduceNewPhysicalPixels()
    {
        using var renderer = new SettingsPreviewRenderer();
        var options = new IconRenderOptions(65, Size: 80);
        var original = PixelHash(renderer.Render(options, false).Png);
        foreach (var changed in new[] { options with { Level = 10 }, options with { Charging = true },
            options with { Online = false }, options with { LightTaskbar = true }, options with { Kind = "headset" },
            options with { Filled = true }, options with { ClassicRing = true }, options with { Percentage = true },
            options with { RingOnly = true } })
            Assert.NotEqual(original, PixelHash(renderer.Render(changed, false).Png));
        Assert.Equal(original, PixelHash(renderer.Render(options, false).Png));
    }

    [Fact]
    public void RapidDevicePacketsRemainIndependentAndReturnToOriginalPixels()
    {
        using var renderer = new SettingsPreviewRenderer();
        var a = new IconRenderOptions(7, Size: 80, Kind: "mouse");
        var b = new IconRenderOptions(100, Size: 80, Kind: "headset", LightTaskbar: true);
        var c = new IconRenderOptions(42, Charging: true, Size: 80, Kind: "keyboard");
        var first = renderer.Render(a, true);
        var original = PixelHash(first.Png);
        var background = first.Transition!.Value.GetProperty("background").GetString();
        for (int i = 0; i < 30; i++)
        {
            _ = renderer.Render(b, true);
            _ = renderer.Render(c with { AnimationPhase = i / 90d }, false);
            Assert.Equal(original, PixelHash(renderer.Render(a, true).Png));
        }
        Assert.Equal(original, PixelHash(first.Png));
        Assert.Equal(background, first.Transition.Value.GetProperty("background").GetString());
    }

    [Fact]
    public void RepeatedRendererRetirementDoesNotAccumulateGdiOrUserHandles()
    {
        using (var warm = new SettingsPreviewRenderer()) _ = warm.Render(new(50, Size: 80), true);
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        uint gdi = GetGuiResources(process.Handle, 0), user = GetGuiResources(process.Handle, 1);
        for (int i = 0; i < 24; i++)
        {
            var renderer = new SettingsPreviewRenderer();
            _ = renderer.Render(new(i, Charging: true, Size: 80, Kind: i % 2 == 0 ? "mouse" : "headset"), true);
            renderer.Dispose(); renderer.Dispose();
            Assert.Throws<ObjectDisposedException>(() => renderer.Render(new(50, Size: 80), false));
        }
        Assert.InRange(GetGuiResources(process.Handle, 0), gdi > 1 ? gdi - 1 : 0, gdi + 1);
        Assert.InRange(GetGuiResources(process.Handle, 1), user > 1 ? user - 1 : 0, user + 1);
    }

    [Fact]
    public void InvalidSizeLevelAndAnimationPhaseAreRejected()
    {
        using var renderer = new SettingsPreviewRenderer();
        foreach (var invalid in new[] { new IconRenderOptions(50, Size: 16), new(-1, Size: 80),
            new(101, Size: 80), new(50, Size: 80, AnimationPhase: double.NaN),
            new(50, Size: 80, AnimationPhase: double.PositiveInfinity) })
            Assert.Throws<ArgumentOutOfRangeException>(() => renderer.Render(invalid, true));
    }

    [Fact]
    public void ArtworkAndFrameCachesStayBoundedAcrossChangingDevicesAndReleaseOnDispose()
    {
        using var renderer = new SettingsPreviewRenderer();
        foreach (string kind in new[] { "mouse", "headset", "keyboard", "gamepad", "phone", "speaker" })
        foreach (bool classic in new[] { false, true })
        {
            for (int phase = 0; phase < 4; phase++)
            {
                _ = renderer.Render(new(42, Charging: true, Size: 80, Kind: kind,
                    ClassicRing: classic, AnimationPhase: phase / 4d), true);
                Assert.InRange(renderer.CachedArtworkCount, 1, 4);
                Assert.InRange(renderer.CachedFrameCount, 1, 2);
            }
        }
        renderer.Dispose();
        Assert.Equal(0, renderer.CachedArtworkCount);
        Assert.Equal(0, renderer.CachedFrameCount);
    }

    [Theory]
    [InlineData("mono")]
    [InlineData("color")]
    [InlineData("mixed")]
    [InlineData("legacy")]
    public void OfflineCustomMastersMatchPythonAcrossThemesStylesAndConnectivity(string name)
    {
        using var fixtures = CustomFixtures();
        var master = fixtures.RootElement.EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);
        byte[] png = Convert.FromBase64String(master.GetProperty("png").GetString()!);
        using var renderer = new SettingsPreviewRenderer();
        foreach (var fixture in master.GetProperty("cases").EnumerateArray())
        {
            var options = new IconRenderOptions(65, Size: 80, LightTaskbar: fixture.GetProperty("lightTaskbar").GetBoolean(),
                ClassicRing: fixture.GetProperty("classic").GetBoolean(), Online: fixture.GetProperty("online").GetBoolean());
            var packet = renderer.Render(options, true, png, master.GetProperty("mode").GetString(),
                rendererRevision: master.GetProperty("rendererRevision").GetString());
            Assert.Equal(fixture.GetProperty("premul_sha256").GetString(), PixelHash(packet.Png));
            Assert.Equal(fixture.GetProperty("background_premul_sha256").GetString(),
                PixelHash(packet.Transition!.Value.GetProperty("background").GetString()!));
            Assert.InRange(renderer.CachedArtworkCount, 1, 4);
            Assert.InRange(renderer.CachedFrameCount, 1, 2);
        }
    }

    [Fact]
    public void SelectedCustomMasterLoadsOfflineAndRejectsTamperedMetadataOrPixels()
    {
        using var fixtures = CustomFixtures();
        var master = fixtures.RootElement.EnumerateArray().Single(row => row.GetProperty("name").GetString() == "mono");
        byte[] png = Convert.FromBase64String(master.GetProperty("png").GetString()!);
        string pngHash = Convert.ToHexStringLower(SHA256.HashData(png));
        // Already in canonical ordinal property order; digest binds the complete selection.
        string canonical = "{\"asset_revision\":\"iconify-selection-v2\",\"color_mode\":\"monochrome\",\"icon_id\":\"fixture:asymmetric\",\"png_sha256\":\"" +
            pngHash + "\",\"renderer_revision\":\"direct2d-static-centre-v3\"}";
        string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("[\"iconify-selection-v2\"," + canonical + "]")));
        string metadata = canonical[..^1] + ",\"asset_id\":\"" + id + "\"}";
        string directory = Path.Combine(Path.GetTempPath(), "HaloBattery-SettingsPreview-" + Guid.NewGuid().ToString("N"));
        string asset = Path.Combine(directory, "iconify", "assets", id);
        try
        {
            Directory.CreateDirectory(asset);
            string metadataPath = Path.Combine(asset, "metadata.json"), glyphPath = Path.Combine(asset, "glyph.png");
            File.WriteAllText(metadataPath, metadata, new UTF8Encoding(false)); File.WriteAllBytes(glyphPath, png);
            var loaded = VerifiedPreviewGlyph.Load(directory, id);
            Assert.NotNull(loaded); Assert.Equal(png, loaded.MasterPng);
            Assert.Equal("monochrome", loaded.Mode); Assert.Null(loaded.BuiltinKind);
            Assert.Equal("direct2d-static-centre-v3", loaded.RendererRevision);
            Assert.Equal(metadata, File.ReadAllText(metadataPath)); Assert.Equal(png, File.ReadAllBytes(glyphPath));
            File.WriteAllText(metadataPath, metadata.Replace("fixture:asymmetric", "fixture:other"), new UTF8Encoding(false));
            Assert.Null(VerifiedPreviewGlyph.Load(directory, id));
            File.WriteAllText(metadataPath, metadata, new UTF8Encoding(false));
            byte[] altered = (byte[])png.Clone(); altered[^1] ^= 1; File.WriteAllBytes(glyphPath, altered);
            Assert.Null(VerifiedPreviewGlyph.Load(directory, id));
            File.WriteAllBytes(glyphPath, png);
            Assert.NotNull(VerifiedPreviewGlyph.Load(directory, id));
            Assert.Null(VerifiedPreviewGlyph.Load(directory, "../" + id));
            File.WriteAllText(metadataPath, metadata[..^1] + ",\"color_mode\":\"color\"}", new UTF8Encoding(false));
            Assert.Null(VerifiedPreviewGlyph.Load(directory, id));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    private static JsonDocument CustomFixtures()
    {
        using var source = new MemoryStream(Convert.FromBase64String(CustomFixturesGzip));
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        return JsonDocument.Parse(gzip);
    }

    private static string PixelHash(string png)
    {
        using var data = SKData.CreateCopy(Convert.FromBase64String(png));
        using var codec = SKCodec.Create(data);
        Assert.NotNull(codec);
        Assert.Equal(80, codec.Info.Width); Assert.Equal(80, codec.Info.Height);
        using var bitmap = new SKBitmap(new SKImageInfo(80, 80, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        Assert.Equal(SKCodecResult.Success, codec.GetPixels(bitmap.Info, bitmap.GetPixels()));
        var rgba = bitmap.Bytes;
        Assert.Contains(Enumerable.Range(0, 80 * 80), i => rgba[4 * i + 3] != 0);
        Assert.Equal(0, rgba[3]);
        var bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int alpha = rgba[i + 3];
            bgra[i] = (byte)((rgba[i + 2] * alpha + 127) / 255);
            bgra[i + 1] = (byte)((rgba[i + 1] * alpha + 127) / 255);
            bgra[i + 2] = (byte)((rgba[i] * alpha + 127) / 255);
            bgra[i + 3] = (byte)alpha;
        }
        return Convert.ToHexString(SHA256.HashData(bgra)).ToLowerInvariant();
    }

    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
}
