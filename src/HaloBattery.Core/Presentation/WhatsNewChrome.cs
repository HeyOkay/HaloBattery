namespace HaloBattery.Core.Updates;

public readonly record struct WhatsNewRgb(byte R, byte G, byte B);
public readonly record struct WhatsNewBevel(WhatsNewRgb FaceTop, WhatsNewRgb FaceBottom,
    WhatsNewRgb RimTop, WhatsNewRgb RimMiddle, WhatsNewRgb RimBottom, WhatsNewRgb Text, WhatsNewRgb Emboss);
public readonly record struct WhatsNewButtonGeometry(double Inset, double Rim, double Radius, double TextShift);

/// <summary>Source chrome policy from halo/whatsnew.py button_image/chip_image, without a UI dependency.</summary>
public static class WhatsNewChrome
{
    private static readonly WhatsNewRgb White = new(255, 255, 255), Black = new(0, 0, 0);
    // Python1.18/native wordmark: Battery inherits Outfit SemiBold, Halo is Medium.
    public const string BatteryInkFontFile = "Outfit-SemiBold.ttf";
    public const string BatteryInkText = "er";

    public static WhatsNewRgb Mix(WhatsNewRgb a, WhatsNewRgb b, double amount) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * amount), (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));

    public static WhatsNewBevel Accent(WhatsNewRgb accent, bool hover, bool pressed)
    {
        var fill = hover && !pressed ? Mix(accent, White, .12) : accent;
        var face = pressed ? Mix(fill, Black, .12) : fill;
        var top = Mix(face, pressed ? Black : White, pressed ? .05 : .10);
        var bottom = Mix(face, pressed ? White : Black, pressed ? .03 : .06);
        var rimTop = Mix(face, pressed ? Black : White, pressed ? .22 : .38);
        var rimBottom = Mix(face, pressed ? White : Black, pressed ? .10 : .24);
        return new(top, bottom, rimTop, Mix(rimTop, rimBottom, .5), rimBottom,
            pressed ? White : ContrastInk(accent), Mix(pressed ? Mix(accent, Black, .12) : accent, Black, .3));
    }

    public static WhatsNewBevel Chip(WhatsNewRgb fill, bool light, bool pressed)
    {
        var face = pressed ? Mix(fill, light ? White : Black, .04) : fill;
        var edge = light ? Black : White;
        double strength = pressed ? .6 : 1;
        var ends = Mix(face, edge, .12 * strength);
        var sides = Mix(face, edge, .06 * strength);
        return new(face, face, ends, sides, ends, default, default);
    }

    public static WhatsNewButtonGeometry Geometry(double scale, bool pressed)
    {
        if (!double.IsFinite(scale) || scale is < .5 or > 8) throw new ArgumentOutOfRangeException(nameof(scale));
        double inset = pressed ? Math.Round(scale) : 0;
        return new(inset / scale, Math.Max(1, Math.Round(scale * 4) / 4) / scale,
            Math.Max(.25, Math.Round(5 * scale) - inset) / scale, inset / scale);
    }

    public static (double FontSize, double BaselineCorrection) MatchBatteryVersion(
        double brandSize, double roundedLowercaseInkHeight, double versionInkHeight) =>
        (VersionSize(brandSize, roundedLowercaseInkHeight, versionInkHeight), 0);

    public static double VersionSize(double brandSize, double lowercaseInkHeight, double versionInkHeight)
    {
        if (!double.IsFinite(brandSize) || brandSize <= 0 || !double.IsFinite(lowercaseInkHeight) || lowercaseInkHeight <= 0 ||
            !double.IsFinite(versionInkHeight) || versionInkHeight <= 0) throw new ArgumentOutOfRangeException(nameof(versionInkHeight));
        return brandSize * lowercaseInkHeight / versionInkHeight;
    }

    private static WhatsNewRgb ContrastInk(WhatsNewRgb color)
    {
        static double Linear(byte v) { double c = v / 255d; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        double l = .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        return (l + .05) / .05 >= 1.05 / (l + .05) ? Black : White;
    }
}
