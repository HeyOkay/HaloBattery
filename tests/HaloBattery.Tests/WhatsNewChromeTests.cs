using System.Runtime.CompilerServices;
using HaloBattery.Core.Updates;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class WhatsNewChromeTests
{
    // Independent values from Python1.18 button_image/colours, with accent4CC2FF.
    [Theory]
    [InlineData(false, false, 94, 200, 255, 71, 182, 240, 144, 217, 255, 58, 147, 194, 0, 0, 0, 53, 136, 178)]
    [InlineData(true, false, 113, 206, 255, 91, 189, 240, 157, 222, 255, 74, 153, 194, 0, 0, 0, 53, 136, 178)]
    [InlineData(false, true, 64, 162, 213, 73, 174, 225, 52, 133, 175, 86, 179, 227, 255, 255, 255, 47, 120, 157)]
    public void AccentBevelMatchesSourceFaceRimAndEmboss(bool hover, bool pressed,
        byte tr, byte tg, byte tb, byte br, byte bg, byte bb, byte rtr, byte rtg, byte rtb,
        byte rbr, byte rbg, byte rbb, byte ir, byte ig, byte ib, byte er, byte eg, byte eb)
    {
        var actual = WhatsNewChrome.Accent(new(76, 194, 255), hover, pressed);
        Assert.Equal(new WhatsNewRgb(tr, tg, tb), actual.FaceTop); Assert.Equal(new WhatsNewRgb(br, bg, bb), actual.FaceBottom);
        Assert.Equal(new WhatsNewRgb(rtr, rtg, rtb), actual.RimTop); Assert.Equal(new WhatsNewRgb(rbr, rbg, rbb), actual.RimBottom);
        Assert.Equal(new WhatsNewRgb(ir, ig, ib), actual.Text); Assert.Equal(new WhatsNewRgb(er, eg, eb), actual.Emboss);
    }

    [Theory]
    [InlineData(false, false, 39, 43, 45, 39, 43, 45, 65, 68, 70, 52, 56, 58)]
    [InlineData(false, true, 39, 43, 45, 37, 41, 43, 53, 56, 58, 45, 49, 51)]
    [InlineData(true, false, 230, 230, 230, 230, 230, 230, 202, 202, 202, 216, 216, 216)]
    [InlineData(true, true, 230, 230, 230, 231, 231, 231, 214, 214, 214, 223, 223, 223)]
    public void ChipsKeepSourceFlatFaceAndStrongerEnds(bool light, bool pressed, byte r, byte g, byte b,
        byte fr, byte fg, byte fb, byte er, byte eg, byte eb, byte sr, byte sg, byte sb)
    {
        var actual = WhatsNewChrome.Chip(new(r, g, b), light, pressed);
        Assert.Equal(new WhatsNewRgb(fr, fg, fb), actual.FaceTop); Assert.Equal(actual.FaceTop, actual.FaceBottom);
        Assert.Equal(new WhatsNewRgb(er, eg, eb), actual.RimTop); Assert.Equal(actual.RimTop, actual.RimBottom);
        Assert.Equal(new WhatsNewRgb(sr, sg, sb), actual.RimMiddle);
    }

    [Theory]
    [InlineData(1, 1, 1, 4)] [InlineData(1.25, 1, 1.25, 5)]
    [InlineData(1.5, 2, 1.5, 6)] [InlineData(2, 2, 2, 8)]
    public void PressInsetAndTextShiftStayOnSourcePhysicalPixelGrid(double scale, double insetPx, double rimPx, double radiusPx)
    {
        var rest = WhatsNewChrome.Geometry(scale, false); var down = WhatsNewChrome.Geometry(scale, true);
        Assert.Equal(0, rest.Inset); Assert.Equal(0, rest.TextShift);
        Assert.Equal(insetPx, down.Inset * scale, 10); Assert.Equal(insetPx, down.TextShift * scale, 10);
        Assert.Equal(rimPx, down.Rim * scale, 10); Assert.Equal(radiusPx, down.Radius * scale, 10);
        Assert.Equal(rest.Radius * scale - insetPx, down.Radius * scale, 10);
    }

    [Theory]
    [InlineData("2.0.0")] [InlineData("1.18.0")] [InlineData("2.11.101")]
    public void RealOutfitLowercaseAndVersionInkMatchRatherThanLineBoxes(string version)
    {
        using var outfit = SKTypeface.FromFile(Path.Combine(RepositoryRoot(), "assets", "fonts", "Outfit-Medium.ttf"));
        using var face = SKTypeface.FromFamilyName("Segoe UI Variable Display", new SKFontStyle(600, 5, SKFontStyleSlant.Upright));
        Assert.NotNull(outfit); Assert.NotNull(face); Assert.Equal("Outfit", outfit.FamilyName);
        using var brandFont = new SKFont(outfit, 1000); using var versionFont = new SKFont(face, 1000);
        brandFont.MeasureText("x", out var lowercase); versionFont.MeasureText(version, out var digits);
        Assert.InRange(lowercase.Height, 475, 485); // Bundled Outfit's actual x outline is480/1000em.
        double em = 44 * 658.6038224327436 / 832;
        double size = WhatsNewChrome.VersionSize(em, lowercase.Height, digits.Height);
        Assert.InRange(size, 20, 26); Assert.NotEqual(em, size);
        versionFont.Size = (float)size; versionFont.MeasureText(version, out var actual);
        // The small-size glyph bounds include native raster rounding; outline
        // target heights match exactly, and the painted band stays within1px.
        Assert.InRange(Math.Abs(actual.Height - lowercase.Height * em / 1000), 0, 1);
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void InvalidMetricsCannotReachNativeOrXamlGeometry(double invalid)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewChrome.Geometry(invalid, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewChrome.VersionSize(34, 480, invalid));
    }

    private static string RepositoryRoot([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
