using System.Runtime.InteropServices;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Host.Surfaces;

// Keep the native tracking tooltip, including its font, wrapping and accessibility.
// On Windows 11 the compositor supplies the material behind the text.
internal readonly record struct WidgetTooltipStyle(bool Light, bool Transparent, bool HighContrast)
{
    private const uint SetBackground = 0x400 + 19, SetTextColor = 0x400 + 20, SetMargin = 0x400 + 26;
    private const int CustomDraw = -12, PrePaint = 1, SkipDefault = 4;
    private const uint CalculateRect = 0x400, GetFont = 0x31;
    private int TextColor => Light ? 0x1b1b1b : 0xffffff;

    internal static unsafe WidgetTooltipStyle Current(bool light, bool transparent)
    {
        var contrast = new ContrastInfo { Size = (uint)sizeof(ContrastInfo) };
        bool highContrast = !SystemParametersInfoW(0x42, contrast.Size, ref contrast, 0)
            || (contrast.Flags & 1) != 0; // SPI_GETHIGHCONTRAST, HCF_HIGHCONTRASTON
        return new(light, transparent, highContrast);
    }

    internal static RECT Margins(uint dpi)
    {
        int Dip(int size) => (int)Math.Round(size * dpi / 96d, MidpointRounding.AwayFromZero);
        int side = Dip(10);
        // TTM_SETMARGIN adds to the unthemed control's physical insets.
        // Its inclusive text rectangle already contributes one extra pixel at right and bottom.
        return new(side - 2, Dip(7) - 1, side - 3, Dip(9) - 2);
    }

    internal unsafe bool Apply(nint window, uint dpi)
    {
        if (HighContrast) return false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            SetWindowTheme(window, Light ? "Explorer" : "DarkMode_Explorer", null);
            return false;
        }

        // Visual styles ignore TTM_SETMARGIN. Set up an opaque native fallback
        // before requesting acrylic, so failed composition still leaves readable text.
        if (SetWindowTheme(window, "", "") < 0) return false;
        var margins = Margins(dpi);
        SendMessageW(window, SetMargin, 0, (nint)(&margins));
        SendMessageW(window, SetBackground, Light ? 0xf9f9f9u : 0x2c2c2cu, 0);
        SendMessageW(window, SetTextColor, (uint)TextColor, 0);
        return ConfigureTipFrame(window, Light, Transparent);
    }

    // Comctl32 also sends CDDS_PREPAINT to measure the label. Taking over
    // DT_CALCRECT would truncate long labels and move the anchor after layout.
    internal static bool ShouldPaint(int stage, uint flags) =>
        stage == PrePaint && (flags & CalculateRect) == 0;

    internal unsafe nint OnNotify(nint window, nint text, nint data, ref bool acrylic)
    {
        var draw = (TooltipCustomDraw*)data;
        if (draw == null || draw->Header.Source != window || draw->Header.Code != CustomDraw
            || !ShouldPaint(draw->Stage, draw->Flags)) return 0;
        if (PaintText(window, text, *draw)) return SkipDefault;

        acrylic = false;
        DisableAcrylic(window);
        return 0;
    }

    private unsafe bool PaintText(nint window, nint text, in TooltipCustomDraw draw)
    {
        const int TopDownDib = 2, CompositedText = 0x2000, ExplicitColor = 1;
        if (!GetClientRect(window, out var client)) return false;
        nint theme = OpenThemeData(0, "WINDOW");
        if (theme == 0) return false;
        try
        {
            nint paint = BeginBufferedPaint(draw.DC, ref client, TopDownDib, 0, out nint dc);
            if (paint == 0) return false;
            bool painted = false;
            try
            {
                if (BufferedPaintClear(paint, 0) < 0) return false;
                nint previous = SelectObject(dc, SendMessageW(window, GetFont, 0, 0));
                if (previous == 0) return false;
                var options = new TextOptions
                {
                    Size = sizeof(TextOptions), Flags = CompositedText | ExplicitColor, Color = TextColor
                };
                var label = draw.Area;
                painted = DrawThemeTextEx(theme, dc, 0, 0, text, -1, draw.Flags, ref label, ref options) >= 0;
                SelectObject(dc, previous);
            }
            finally { painted &= EndBufferedPaint(paint, painted) >= 0; }
            return painted;
        }
        finally { CloseThemeData(theme); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ContrastInfo
    {
        public uint Size, Flags;
        public nint Scheme;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyHeader
    {
        public nint Source, Id;
        public int Code;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TooltipCustomDraw
    {
        public NotifyHeader Header;
        public int Stage;
        public nint DC;
        public RECT Area;
        public nuint Item;
        public uint State;
        public nint Param;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextOptions
    {
        public int Size, Flags, Color, Border, Shadow, ShadowType;
        public POINT Offset;
        public int BorderWidth, FontProperty, ColorProperty, State, Overlay, GlowSize;
        public nint Callback, Param;
    }

    [DllImport("user32", ExactSpelling = true)]
    private static extern bool SystemParametersInfoW(uint action, uint size, ref ContrastInfo info, uint flags);
    [DllImport("uxtheme", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetWindowTheme(nint hwnd, string theme, string? names);
    [DllImport("uxtheme", ExactSpelling = true)]
    private static extern nint BeginBufferedPaint(nint target, ref RECT area, int format, nint options, out nint dc);
    [DllImport("uxtheme", ExactSpelling = true)]
    private static extern int BufferedPaintClear(nint paint, nint rect);
    [DllImport("uxtheme", ExactSpelling = true)]
    private static extern int EndBufferedPaint(nint paint, bool update);
    [DllImport("uxtheme", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint OpenThemeData(nint window, string name);
    [DllImport("uxtheme", ExactSpelling = true)]
    private static extern int CloseThemeData(nint theme);
    [DllImport("uxtheme", ExactSpelling = true)]
    private static extern int DrawThemeTextEx(nint theme, nint dc, int part, int state, nint text, int length,
        uint flags, ref RECT area, ref TextOptions options);
}
