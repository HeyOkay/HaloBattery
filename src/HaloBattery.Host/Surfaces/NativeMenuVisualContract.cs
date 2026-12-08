using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

// CustomTrayMenuWindow.cs is the accepted source of these values. Glyph
// outlines come from the same Segoe icon face, never replacement line art.
internal static class NativeMenuVisualContract
{
    internal const string CheckGlyph = "\uE73E", ChevronGlyph = "\uE76C";
    internal const float CheckSize = 12, ChevronSize = 10;
    internal static SKColor Contour => new(117, 117, 117, 102);
    internal static SKColor Foreground(bool light) => light ? new(26, 26, 26) : new(242, 242, 242);
    internal static SKColor Muted(bool light) => light ? new(102, 102, 102) : new(183, 183, 183);
    internal static SKColor Hover(bool light) => light ? new(0, 0, 0, 18) : new(255, 255, 255, 26);
    internal static SKColor EditorFill(bool light)
    {
        int tint = light ? 243 : 32, value = light ? 0 : 255, alpha = light ? 18 : 26;
        byte gray = (byte)Math.Round(value * (alpha / 255d) + tint * (1 - alpha / 255d));
        return new(gray, gray, gray);
    }
    internal static SKColor HintFallback(bool light) => light ? new(249, 249, 249) : new(44, 44, 44);
    internal static float ChildWidthReservation(float chevronWidth) => 16 + chevronWidth;
    internal static bool Highlight(int index, int? selected, int? child, bool editing) => !editing && (selected ?? child) == index;
    internal static SKRect NameBounds(float left, float right, float titleTop, float titleHeight, float titleWidth) =>
        new(left - 4, titleTop - 4, left + Math.Max(0, Math.Min(right, left + titleWidth) - left) + 4, titleTop + titleHeight + 4);
    internal static SKRect EditorBounds(float width, SKRect name, float titleLine) =>
        new(name.Left, name.Top, name.Left + Math.Max(20, width - name.Left - 10), name.Top + titleLine + 8);
}
