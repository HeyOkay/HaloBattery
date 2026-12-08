using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using HaloBattery.Core.Updates;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class WhatsNewTypographyTests
{
    [Fact]
    public void BatteryReferenceIsStableSemiBoldRoundLetterBandRatherThanMediumX()
    {
        byte[] bytes = File.ReadAllBytes(BatteryFontPath());
        Assert.Equal(600, U16(bytes, Table(bytes, "OS/2") + 4));
        Assert.Equal(1000, U16(bytes, Table(bytes, "head") + 18));
        Assert.Equal(483, S16(bytes, Table(bytes, "OS/2") + 86));
        Assert.Equal("er", WhatsNewChrome.BatteryInkText);
        var e = GlyphVerticalBounds(bytes, 'e'); var r = GlyphVerticalBounds(bytes, 'r');
        // Independent design-outline values from the frozen1.18 font, not Skia's
        // current scaler/rounding and not the production ratio's output.
        Assert.Equal((-10, 494), e); Assert.Equal((0, 493), r);
        Assert.Equal(504, Math.Max(e.Top, r.Top) - Math.Min(e.Bottom, r.Bottom));
    }

    [Theory]
    [InlineData("2.0.0")]
    [InlineData("1.18.0")]
    public void VersionFitsActualBatteryRoundedBandAt125PercentOnCommonBaseline(string version)
    {
        using var battery = SKTypeface.FromFile(BatteryFontPath());
        using var style = new SKFontStyle(600, 5, SKFontStyleSlant.Upright);
        using var display = SKTypeface.FromFamilyName("Segoe UI Variable Display", style);
        Assert.NotNull(battery); Assert.NotNull(display);
        using var referenceFont = new SKFont(battery, 1000);
        using var versionFont = new SKFont(display, 1000);
        referenceFont.MeasureText(WhatsNewChrome.BatteryInkText, out var reference);
        versionFont.MeasureText(version, out var digits);
        double em = 44 * 658.6038224327436 / 832;
        var match = WhatsNewChrome.MatchBatteryVersion(em, reference.Height, digits.Height);
        Assert.Equal(0, match.BaselineCorrection);
        Assert.Equal(24.455112, match.FontSize, 5); // Optical correction must not resize the digits.
        const float scale = 1.25f;
        using var physicalBattery = new SKFont(battery, (float)em * scale);
        using var physicalVersion = new SKFont(display, (float)match.FontSize * scale);
        physicalBattery.MeasureText(WhatsNewChrome.BatteryInkText, out var actualBand);
        physicalVersion.MeasureText(version, out var actualVersion);
        Assert.Equal(22, actualBand.Height);
        Assert.Equal(22, actualVersion.Height);
        // Outline metrics have a shared baseline; XAML's raster phase differs.
        // The native1:1 header test must compare BOTH painted edges after the
        // one-physical-pixel lift, not merely equal heights as before.
    }

    private static string BatteryFontPath([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "assets", "fonts", WhatsNewChrome.BatteryInkFontFile));
    private static ushort U16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(offset, 2));
    private static short S16(byte[] bytes, int offset) => BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(offset, 2));
    private static int U32(byte[] bytes, int offset) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4)));
    private static int Table(byte[] bytes, string name)
    {
        int count = U16(bytes, 4);
        for (int index = 0; index < count; index++)
        {
            int entry = 12 + index * 16;
            if (Encoding.ASCII.GetString(bytes, entry, 4) == name) return U32(bytes, entry + 8);
        }
        throw new InvalidDataException("Missing TrueType table " + name);
    }
    private static (int Bottom, int Top) GlyphVerticalBounds(byte[] bytes, char character)
    {
        int cmap = Table(bytes, "cmap"), segments = -1;
        for (int index = 0; index < U16(bytes, cmap + 2); index++)
        {
            int record = cmap + 4 + index * 8;
            int candidate = cmap + U32(bytes, record + 4);
            if (U16(bytes, candidate) == 4) { segments = candidate; if (U16(bytes, record) == 3) break; }
        }
        if (segments < 0) throw new InvalidDataException("Missing BMP character map.");
        int count = U16(bytes, segments + 6) / 2;
        int ends = segments + 14, starts = ends + count * 2 + 2;
        int deltas = starts + count * 2, ranges = deltas + count * 2;
        int glyph = -1;
        for (int index = 0; index < count; index++)
        {
            int start = U16(bytes, starts + 2 * index), end = U16(bytes, ends + 2 * index);
            if (character < start || character > end) continue;
            int range = U16(bytes, ranges + 2 * index), delta = S16(bytes, deltas + 2 * index);
            glyph = range == 0 ? (character + delta) & 65535 : U16(bytes, ranges + 2 * index + range + (character - start) * 2);
            if (range != 0 && glyph != 0) glyph = (glyph + delta) & 65535;
            break;
        }
        if (glyph <= 0) throw new InvalidDataException("Reference glyph is absent.");
        int loca = Table(bytes, "loca");
        int offset = S16(bytes, Table(bytes, "head") + 50) == 0 ? U16(bytes, loca + glyph * 2) * 2 : U32(bytes, loca + glyph * 4);
        int outline = Table(bytes, "glyf") + offset;
        return (S16(bytes, outline + 4), S16(bytes, outline + 8));
    }
}
