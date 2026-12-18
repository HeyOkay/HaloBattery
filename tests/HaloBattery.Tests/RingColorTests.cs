using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Rendering;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tray.Shell;
using SkiaSharp;

namespace HaloBattery.Tests;

// #590 "Ring colour": one rule for the tray ring, the percentage text, the taskbar widget and the
// Settings preview. Colours are asserted as literal values, never through the production constants.
[Collection("NativeRendering")]
public sealed class RingColorTests
{
    private static readonly SKColor Green = new(16, 196, 80), Red = new(232, 17, 35), Amber = new(255, 185, 0);
    private static readonly SKColor Blue = new(0x3A, 0x7B, 0xD5);

    // The original IconRenderer.ArcColor body before #590, kept here as the reference.
    private static SKColor Original(int? level, bool charging, int low, SKColor foreground) => charging
        ? new(16, 196, 80) : level <= Math.Max(low, 10) ? new(232, 17, 35)
        : level <= Math.Max(low, 10) + 10 ? new(255, 185, 0) : foreground;

    [Fact]
    public void DefaultModeIsTheOriginalRuleForEveryLevelThresholdAndTheme()
    {
        var levels = new int?[] { null }.Concat(Enumerable.Range(0, 101).Select(level => (int?)level)).ToArray();
        foreach (int low in Enumerable.Range(0, 21).Select(step => step * 5))
        foreach (int? level in levels)
        foreach (bool charging in new[] { false, true })
        foreach (var foreground in new[] { SKColors.White, SKColors.Black, new SKColor(31, 29, 30) })
        {
            Assert.Equal(Original(level, charging, low, foreground), RingColor.Default.Arc(level, charging, low, foreground));
            Assert.Equal(Original(level, charging, low, foreground), IconRenderer.ArcColor(level, charging, low, foreground));
        }
        Assert.Equal(RingColor.Default, new IconRenderOptions(50).Ring);
    }

    [Theory]
    [InlineData(100, 20, "green")]
    [InlineData(51, 20, "green")]
    [InlineData(50, 20, "amber")]
    [InlineData(31, 20, "amber")]
    [InlineData(21, 20, "amber")]
    [InlineData(20, 20, "red")]
    [InlineData(0, 20, "red")]
    [InlineData(11, 0, "amber")]   // the red cut-off is never below 10 %
    [InlineData(10, 0, "red")]
    [InlineData(55, 60, "red")]    // a low alert above 50 % keeps its red
    [InlineData(61, 60, "green")]
    public void ByLevelIsGreenAboveFiftyAmberUpToFiftyAndRedAtTheCutOff(int level, int low, string expected)
    {
        var colour = RingColor.ByLevel.Arc(level, false, low, SKColors.White);
        Assert.Equal(expected switch { "green" => Green, "amber" => Amber, _ => Red }, colour);
    }

    [Fact]
    public void ByLevelKeepsChargingGreenAndAnUnknownLevelNeutral()
    {
        Assert.Equal(Green, RingColor.ByLevel.Arc(5, true, 20, SKColors.White));
        Assert.Equal(Green, RingColor.ByLevel.Arc(null, true, 20, SKColors.White));
        Assert.Equal(SKColors.White, RingColor.ByLevel.Arc(null, false, 20, SKColors.White));
        Assert.Equal(SKColors.Black, RingColor.ByLevel.Arc(null, false, 20, SKColors.Black));
    }

    [Theory]
    [InlineData(0x3A7BD5u)]
    [InlineData(0x0078D4u)]
    public void FixedColourIsOnlyTheNormalRingWhileWarningsAndChargingKeepPriority(uint rgb)
    {
        var ring = RingColor.Fixed(rgb);
        var own = new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        Assert.Equal(own, ring.Arc(100, false, 20, SKColors.White));
        Assert.Equal(own, ring.Arc(31, false, 20, SKColors.Black));
        Assert.Equal(Amber, ring.Arc(30, false, 20, SKColors.White));
        Assert.Equal(Amber, ring.Arc(21, false, 20, SKColors.White));
        Assert.Equal(Red, ring.Arc(20, false, 20, SKColors.White));
        Assert.Equal(Red, ring.Arc(3, false, 0, SKColors.White));
        Assert.Equal(Green, ring.Arc(80, true, 20, SKColors.White));
        Assert.Equal(SKColors.White, ring.Arc(null, false, 20, SKColors.White));
    }

    [Fact]
    public void SettingsResolveEveryModeAndTolerateBadValues()
    {
        JsonObject Config(JsonNode? mode, JsonNode? custom = null, bool withCustom = false)
        {
            var config = new JsonObject { ["ring_color"] = mode };
            if (withCustom) config["ring_color_custom"] = custom;
            return config;
        }
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(new JsonObject(), 0x123456));
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config("default"), 0x123456));
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config("rainbow"), 0x123456));
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config(5), 0x123456));
        Assert.Equal(new RingColor(RingColorMode.Level), RingColorSettings.Resolve(Config("level"), null));
        Assert.Equal(new RingColor(RingColorMode.Fixed, 0x0078D4), RingColorSettings.Resolve(Config("accent"), 0x0078D4));
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config("accent"), null));
        Assert.Equal(new RingColor(RingColorMode.Fixed, 0x3A7BD5), RingColorSettings.Resolve(Config("custom", "#3a7bd5", true), 0x0078D4));
        // Nothing saved yet: the picker's starting colour, so "Custom" from the tray menu shows something.
        Assert.Equal(new RingColor(RingColorMode.Fixed, 0x0078D4), RingColorSettings.Resolve(Config("custom"), null));
        // A hand-edited invalid colour is ignored: the default rule, with a Diagnostics note.
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config("custom", "#12345", true), 0x0078D4));
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config("custom", null, true), 0x0078D4));
        Assert.Equal(RingColor.Default, RingColorSettings.Resolve(Config("custom", 0x3A7BD5, true), 0x0078D4));
        Assert.Equal("default", RingColorSettings.Mode(Config("Level")));
    }

    [Theory]
    [InlineData("#3A7BD5", true)]
    [InlineData("#3a7bd5", true)]
    [InlineData("#000000", true)]
    [InlineData("#FFFFFF", true)]
    [InlineData("#12345", false)]
    [InlineData("#1234567", false)]
    [InlineData("3A7BD5", false)]
    [InlineData("#GG0000", false)]
    [InlineData("# 12345", false)]
    [InlineData("#+12345", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CustomColourIsExactlyHashAndSixHexDigits(string? text, bool valid)
    {
        Assert.Equal(valid, RingColorSettings.TryParseHex(text, out _));
        Assert.Equal(valid, ConfigStore.IsValidSetting("ring_color_custom", text is null ? null : JsonValue.Create(text)));
    }

    [Fact]
    public void ConfigAcceptsAnyRingModeNameButOnlyStringsAndLoadsHandEditsVerbatim()
    {
        Assert.True(ConfigStore.IsValidSetting("ring_color", JsonValue.Create("level")));
        Assert.True(ConfigStore.IsValidSetting("ring_color", JsonValue.Create("rainbow")));
        Assert.False(ConfigStore.IsValidSetting("ring_color", JsonValue.Create(1)));
        Assert.False(ConfigStore.IsValidSetting("ring_color", null));
        Assert.False(ConfigStore.IsValidSetting("ring_color_custom", JsonValue.Create(0x3A7BD5)));
        Assert.False(ConfigStore.CreateDefaults().ContainsKey("ring_color"));
        string directory = Path.Combine(Path.GetTempPath(), "halo-ring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "config.json");
            File.WriteAllText(path, """{"ring_color":"rainbow","ring_color_custom":"oops"}""");
            var config = new ConfigStore(path).Load();
            Assert.Equal("rainbow", config["ring_color"]!.GetValue<string>());
            Assert.Equal("oops", config["ring_color_custom"]!.GetValue<string>());
            Assert.Equal(RingColor.Default, RingColorSettings.Resolve(config, null));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void DiagnosticsNameTheRuleThatColouredTheRing()
    {
        string Line(JsonObject settings, uint? accent = null) => DiagnosticsReport.Generate(new DiagnosticsContext
        { Settings = settings, WindowsAccent = accent }).Split('\n').Single(line => line.StartsWith("ring colour: ", StringComparison.Ordinal));
        Assert.Equal("ring colour: default", Line(new JsonObject()));
        Assert.Equal("ring colour: level", Line(new JsonObject { ["ring_color"] = "level" }));
        Assert.Equal("ring colour: accent #0078D4 (from Windows)", Line(new JsonObject { ["ring_color"] = "accent" }, 0x0078D4));
        Assert.Equal("ring colour: accent (Windows colour unavailable, using default)", Line(new JsonObject { ["ring_color"] = "accent" }));
        Assert.Equal("ring colour: custom #3A7BD5", Line(new JsonObject { ["ring_color"] = "custom", ["ring_color_custom"] = "#3a7bd5" }));
        Assert.Equal("ring colour: custom #0078D4 (no colour saved, starting colour)", Line(new JsonObject { ["ring_color"] = "custom" }));
        Assert.Equal("ring colour: custom (invalid colour \"#12345\" ignored, using default)",
            Line(new JsonObject { ["ring_color"] = "custom", ["ring_color_custom"] = "#12345" }));
        Assert.Equal("ring colour: default (unknown setting \"rainbow\")", Line(new JsonObject { ["ring_color"] = "rainbow" }));
    }

    [Fact]
    public void WindowsAccentUsesTheActiveTaskbarIndicatorShades()
    {
        Assert.Equal("ImmersiveSystemAccentLight2", WindowsAccentColor.IndicatorResource(lightTaskbar: false));
        Assert.Equal("ImmersiveSystemAccentDark1", WindowsAccentColor.IndicatorResource(lightTaskbar: true));
    }

    [Fact]
    public void TrayOptionsCarryTheConfiguredRingAndTheAccentOnlyInAccentMode()
    {
        var config = new JsonObject { ["ring_color"] = "custom", ["ring_color_custom"] = "#3A7BD5" };
        var prefs = new TrayPreferences(config) { WindowsAccent = 0x112233 };
        var status = new DeviceStatus("a", "Mouse", 80, Kind: "mouse");
        RingColor Ring() => prefs.RenderOptions(status, 16, false, 0).Ring;
        Assert.Equal(new RingColor(RingColorMode.Fixed, 0x3A7BD5), Ring());
        config["ring_color"] = "accent"; Assert.Equal(new RingColor(RingColorMode.Fixed, 0x112233), Ring());
        prefs.WindowsAccent = null; Assert.Equal(RingColor.Default, Ring());
        config["ring_color"] = "level"; Assert.Equal(new RingColor(RingColorMode.Level), Ring());
        config.Remove("ring_color"); Assert.Equal(RingColor.Default, Ring());
        Assert.Equal(0x0078D4u, WindowsAccentColor.FromAbgr(0xFFD47800));
    }

    [Fact]
    public void SettingsPreviewOptionsKeepTheRingAcrossTheRuntimeWire()
    {
        // The Settings child renders its preview from the tray's snapshot options.
        var snapshot = new HaloBattery.Tray.Interprocess.TrayRuntimeSnapshot();
        snapshot.DeviceDetails["a"] = new() { Preview = new IconRenderOptions(80, Size: 80, Ring: RingColor.Fixed(0x3A7BD5)) };
        snapshot.DeviceDetails["b"] = new() { Preview = new IconRenderOptions(80, Size: 80, Ring: RingColor.ByLevel) };
        var back = HaloBattery.Tray.Interprocess.RuntimeWire.ReadSnapshot(HaloBattery.Tray.Interprocess.RuntimeWire.ToNode(snapshot));
        Assert.Equal(new RingColor(RingColorMode.Fixed, 0x3A7BD5), back.DeviceDetails["a"].Preview.Ring);
        Assert.Equal(new RingColor(RingColorMode.Level), back.DeviceDetails["b"].Preview.Ring);
        Assert.Equal(snapshot.DeviceDetails["a"].Preview, back.DeviceDetails["a"].Preview);
    }

    [Theory]
    [InlineData("en", "Ring colour", "Default", "By battery level", "Windows accent colour", "Custom")]
    [InlineData("ru", "Цвет кольца", "По умолчанию", "По уровню заряда", "Цвет акцента Windows", "Свой цвет")]
    public void SettingsChoicesAreTheFourModesInEveryLanguage(string language, string title, string standard, string level, string accent, string custom)
    {
        var loc = new Localizer();
        var choices = SettingsParityCatalog.RingColors(loc, language);
        Assert.Equal(new object?[] { "default", "level", "accent", "custom" }, choices.Select(choice => choice.Value));
        Assert.Equal(new[] { standard, level, accent, custom }, choices.Select(choice => choice.Label));
        Assert.Equal(title, loc.Translate("preferences.ring_color", language));
        foreach (string code in loc.Languages.Keys)
        foreach (string key in new[] { "preferences.ring_color", "choice.default", "choice.level", "choice.accent", "choice.custom",
            "settings.ring_color_hint", "settings.ring_color_pick" })
        {
            string text = loc.Translate(key, code);
            Assert.False(string.IsNullOrWhiteSpace(text) || text == key, code + " " + key);
            if (code != "en" && key is "preferences.ring_color" or "choice.level" or "settings.ring_color_hint")
                Assert.NotEqual(loc.Translate(key, "en"), text);
        }
    }

    [Fact]
    public void FallbackMenuOffersTheFourModesAndCustomUsesTheSavedColour()
    {
        var values = new List<(string Key, JsonNode? Value)>();
        var config = new JsonObject { ["ring_color"] = "rainbow" };
        var menu = TrayPreferencesFallback.Build(new Localizer(), "en", config, [new("en", "English")], [], false,
            new((key, value) => values.Add((key, value)), (_, _) => { }, _ => { }, () => { }));
        var ring = menu.Single(entry => entry.Id == "fallback:ring_color");
        Assert.Equal("Ring colour", ring.Label);
        Assert.Equal(new[] { "fallback:ring_color:default", "fallback:ring_color:level", "fallback:ring_color:accent", "fallback:ring_color:custom" },
            ring.Children.Select(entry => entry.Id));
        Assert.Equal("fallback:ring_color:default", ring.Children.Single(entry => entry.IsChecked).Id);
        ring.Children.Last().Invoke!();
        Assert.Equal(("ring_color", "custom"), (values.Single().Key, values.Single().Value!.GetValue<string>()));
    }

    // ---- Renderers ----

    private static bool Near(SKColor actual, SKColor expected, int tolerance = 4) =>
        Math.Abs(actual.Red - expected.Red) <= tolerance && Math.Abs(actual.Green - expected.Green) <= tolerance
        && Math.Abs(actual.Blue - expected.Blue) <= tolerance;

    // Opaque pixels of a premultiplied BGRA buffer, unpremultiplied.
    private static IEnumerable<(int X, int Y, SKColor Color)> Opaque(byte[] bgra, int size, int minimumAlpha = 250)
    {
        for (int i = 0; i < size * size; i++)
        {
            int a = bgra[i * 4 + 3];
            if (a < minimumAlpha) continue;
            yield return (i % size, i / size, new SKColor((byte)(bgra[i * 4 + 2] * 255 / a), (byte)(bgra[i * 4 + 1] * 255 / a), (byte)(bgra[i * 4] * 255 / a)));
        }
    }

    private static bool Centre(int x, int y, int size) =>
        Math.Pow(x + .5 - size / 2d, 2) + Math.Pow(y + .5 - size / 2d, 2) < Math.Pow(size * .38, 2);

    private static void AssertSameCentre(byte[] a, byte[] b, int size)
    {
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            if (Centre(x, y, size))
                for (int c = 0; c < 4; c++)
                    Assert.True(a[(y * size + x) * 4 + c] == b[(y * size + x) * 4 + c], $"glyph pixel {x},{y} changed");
    }

    [Theory]
    [InlineData(24)]
    [InlineData(32)]
    public void TrayRingTakesTheCustomColourWhileTheGlyphKeepsItsForeground(int size)
    {
        using var renderer = new IconRenderer();
        foreach (bool light in new[] { false, true })
        {
            var options = new IconRenderOptions(100, Size: size, Kind: "mouse", LightTaskbar: light);
            byte[] standard = renderer.Render(options).BgraPremultiplied;
            byte[] custom = renderer.Render(options with { Ring = RingColor.Fixed(0x3A7BD5) }).BgraPremultiplied;
            Assert.NotEqual(standard, custom);
            AssertSameCentre(standard, custom, size);
            Assert.Contains(Opaque(custom, size), pixel => !Centre(pixel.X, pixel.Y, size) && Near(pixel.Color, Blue));
            Assert.DoesNotContain(Opaque(standard, size), pixel => Near(pixel.Color, Blue));
        }
    }

    [Fact]
    public void WarningsAndChargingRenderIdenticallyWhateverTheRingColour()
    {
        using var renderer = new IconRenderer();
        foreach (var options in new[]
        {
            new IconRenderOptions(15, Size: 32, Kind: "mouse", LowThreshold: 20),   // red
            new IconRenderOptions(28, Size: 32, Kind: "mouse", LowThreshold: 20),   // amber
            new IconRenderOptions(64, true, Size: 32, Kind: "mouse", AnimationPhase: .25),
            new IconRenderOptions(28, Size: 32, Percentage: true, LowThreshold: 20),
        })
        {
            byte[] standard = renderer.Render(options).BgraPremultiplied;
            Assert.Equal(standard, renderer.Render(options with { Ring = RingColor.Fixed(0x3A7BD5) }).BgraPremultiplied);
        }
    }

    [Fact]
    public void ByLevelColoursTheRingAndThePercentageText()
    {
        using var renderer = new IconRenderer();
        var ring = renderer.Render(new IconRenderOptions(80, Size: 32, Kind: "mouse", Ring: RingColor.ByLevel)).BgraPremultiplied;
        Assert.Contains(Opaque(ring, 32), pixel => !Centre(pixel.X, pixel.Y, 32) && Near(pixel.Color, Green));
        var mid = renderer.Render(new IconRenderOptions(40, Size: 32, Kind: "mouse", Ring: RingColor.ByLevel)).BgraPremultiplied;
        Assert.Contains(Opaque(mid, 32), pixel => !Centre(pixel.X, pixel.Y, 32) && Near(pixel.Color, Amber));
        var number = renderer.Render(new IconRenderOptions(80, Size: 32, Percentage: true, Ring: RingColor.ByLevel)).BgraPremultiplied;
        Assert.Contains(Opaque(number, 32, 200), pixel => Centre(pixel.X, pixel.Y, 32) && Near(pixel.Color, Green));
        var plain = renderer.Render(new IconRenderOptions(80, Size: 32, Percentage: true)).BgraPremultiplied;
        Assert.DoesNotContain(Opaque(plain, 32, 200), pixel => Near(pixel.Color, Green));
    }

    [Fact]
    public void AnimationCacheKeepsRingColoursApart()
    {
        using var renderer = new IconRenderer();
        using var cache = new IconAnimationCache(renderer);
        var options = new IconRenderOptions(100, Size: 16, Kind: "mouse");
        var standard = cache.GetFrame(options);
        var custom = cache.GetFrame(options with { Ring = RingColor.Fixed(0x3A7BD5) });
        var level = cache.GetFrame(options with { Ring = RingColor.ByLevel });
        Assert.Equal(3, cache.CycleCount);
        Assert.NotEqual(standard.BgraPremultiplied, custom.BgraPremultiplied);
        Assert.NotEqual(custom.BgraPremultiplied, level.BgraPremultiplied);
        Assert.Equal(custom.BgraPremultiplied, cache.GetFrame(options with { Ring = RingColor.Fixed(0x3A7BD5) }).BgraPremultiplied);
    }

    private static byte[] Decode(string png, out int size)
    {
        using var bitmap = SKBitmap.Decode(Convert.FromBase64String(png));
        using var converted = bitmap.Copy(SKColorType.Bgra8888);
        size = converted.Width;
        // SKBitmap.Decode keeps unpremultiplied PNG data; premultiply for the shared helpers.
        byte[] bytes = converted.Bytes;
        if (converted.AlphaType == SKAlphaType.Unpremul)
            for (int i = 0; i < bytes.Length; i += 4)
                for (int c = 0; c < 3; c++) bytes[i + c] = (byte)((bytes[i + c] * bytes[i + 3] + 127) / 255);
        return bytes;
    }

    [Fact]
    public void SettingsPreviewUsesTheSameRuleForRingNumberAndTransition()
    {
        using var preview = new SettingsPreviewRenderer();
        var options = new IconRenderOptions(100, Size: 80, Kind: "mouse");
        var standard = Decode(preview.Render(options, false).Png, out int size);
        var frame = preview.Render(options with { Ring = RingColor.Fixed(0x3A7BD5) }, true);
        var custom = Decode(frame.Png, out _);
        Assert.Equal(80, size);
        AssertSameCentre(standard, custom, size);
        Assert.Contains(Opaque(custom, size), pixel => !Centre(pixel.X, pixel.Y, size) && Near(pixel.Color, Blue));
        Assert.DoesNotContain(Opaque(standard, size), pixel => Near(pixel.Color, Blue));
        Assert.Equal(new[] { 0x3A, 0x7B, 0xD5, 255 }, frame.Transition!.Value.GetProperty("color").EnumerateArray().Select(value => value.GetInt32()));

        var number = Decode(preview.Render(new IconRenderOptions(80, Size: 80, Percentage: true, Ring: RingColor.ByLevel), false).Png, out _);
        Assert.Contains(Opaque(number, 80, 200), pixel => Centre(pixel.X, pixel.Y, 80) && Near(pixel.Color, Green));
        var plain = Decode(preview.Render(new IconRenderOptions(80, Size: 80, Percentage: true), false).Png, out _);
        Assert.DoesNotContain(Opaque(plain, 80, 200), pixel => Near(pixel.Color, Green));
        // A warning number keeps the frozen amber artwork in every mode.
        var amber = new IconRenderOptions(25, Size: 80, Percentage: true, LowThreshold: 20);
        Assert.Equal(preview.Render(amber, false).Png, preview.Render(amber with { Ring = RingColor.Fixed(0x3A7BD5) }, false).Png);
    }

    [Fact]
    public void TaskbarWidgetRingFollowsTheRuleAndKeepsItsGlyph()
    {
        var device = new DeviceStatus("mouse", "Mouse", 100, Kind: "mouse");
        byte[] Render(RingColor ring)
        {
            using var glyphs = new WidgetGlyphs();
            using var bitmap = new SKBitmap(30, 30, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            var icon = new WidgetIcon(new IconRenderOptions(100, Size: 30, Kind: "mouse", Ring: ring), default, false);
            glyphs.Draw(canvas, device, 15, 15, 30, false, new WidgetReveal(1), 20, 1, false, 24, icon);
            canvas.Flush();
            return bitmap.Bytes;
        }
        var standard = Render(RingColor.Default);
        var custom = Render(RingColor.Fixed(0x3A7BD5));
        AssertSameCentre(standard, custom, 30);
        Assert.Contains(Opaque(custom, 30, 200), pixel => !Centre(pixel.X, pixel.Y, 30) && Near(pixel.Color, Blue, 6));
        Assert.DoesNotContain(Opaque(standard, 30, 200), pixel => Near(pixel.Color, Blue, 6));
        Assert.Contains(Opaque(Render(RingColor.ByLevel), 30, 200), pixel => !Centre(pixel.X, pixel.Y, 30) && Near(pixel.Color, Green, 6));
    }

    [Fact]
    public void AnAccentChangeAloneGivesTheOpenIconifyGalleryANewSignature()
    {
        // #863 review: with "Windows accent colour" selected, changing only the OS accent leaves the config and every
        // other input of the gallery's signature unchanged. The ring the tray resolves, carried to Settings in the
        // snapshot's preview options, is what tells the open gallery to redraw its thumbnails.
        var config = new JsonObject { ["ring_color"] = "accent" };
        var prefs = new TrayPreferences(config) { WindowsAccent = 0x0078D4 };
        var status = new DeviceStatus("a", "Mouse", 80, Kind: "mouse");
        string Signature()
        {
            var snapshot = new HaloBattery.Tray.Interprocess.TrayRuntimeSnapshot();
            snapshot.DeviceDetails["a"] = new() { Preview = prefs.RenderOptions(status, 80, false, 0) };
            var wire = HaloBattery.Tray.Interprocess.RuntimeWire.ReadSnapshot(HaloBattery.Tray.Interprocess.RuntimeWire.ToNode(snapshot));
            return IconCatalogPreviewSignature.Build(80, false, true, null, false, false, "20", "\"thin\"", "\"accent\"", "",
                wire.DeviceDetails["a"].Preview.Ring);
        }
        string before = Signature(), configBefore = config.ToJsonString();
        Assert.Equal(before, Signature());
        prefs.WindowsAccent = 0xE81123;
        string after = Signature();
        Assert.Equal(configBefore, config.ToJsonString());
        Assert.NotEqual(before, after);
        prefs.WindowsAccent = 0x0078D4;
        Assert.Equal(before, Signature());
    }

    [Fact]
    public void ThePreviewKeyNamesTheResolvedRingAndStaysEmptyForTheOriginalRule()
    {
        // The Iconify context key adds this only for a non-default ring, so default keys stay as before #590.
        Assert.Equal("", RingColorSettings.PreviewKey(RingColor.Default));
        Assert.Equal("Level:#000000", RingColorSettings.PreviewKey(RingColor.ByLevel));
        Assert.Equal("Fixed:#3A7BD5", RingColorSettings.PreviewKey(RingColor.Fixed(0x3A7BD5)));
        Assert.NotEqual(RingColorSettings.PreviewKey(RingColor.Fixed(0x0078D4)), RingColorSettings.PreviewKey(RingColor.Fixed(0xE81123)));
    }
}
