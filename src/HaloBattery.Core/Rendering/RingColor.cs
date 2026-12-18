using System.Globalization;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace HaloBattery.Core.Rendering;

/// <summary>How the ring arc and the percentage text are coloured (#590 "Ring colour").</summary>
public enum RingColorMode
{
    /// <summary>The original rule: white/black from "Icon colour", red and amber warnings, charging green.</summary>
    Default,
    /// <summary>Green above 50 %, amber from the red cut-off up to 50 %, red at or below the cut-off.</summary>
    Level,
    /// <summary>One colour (Windows accent or a custom colour) for the normal ring; warnings and charging keep theirs.</summary>
    Fixed,
}

/// <summary>
/// The one ring colour rule shared by the tray icon, the percentage text, the taskbar widget and the
/// Settings preview. <see cref="Default"/> (the zero value) reproduces the original rule exactly, so
/// default output stays byte-identical. Only the arc and the number take this colour; the device
/// glyph keeps the white/black foreground chosen by "Icon colour".
/// </summary>
public readonly record struct RingColor(RingColorMode Mode, uint Rgb = 0)
{
    public static RingColor Default => default;
    public static RingColor ByLevel => new(RingColorMode.Level);
    public static RingColor Fixed(uint rgb) => new(RingColorMode.Fixed, rgb & 0xFFFFFF);

    public static readonly SKColor ChargingGreen = new(16, 196, 80);
    public static readonly SKColor LowRed = new(232, 17, 35);
    public static readonly SKColor WarningAmber = new(255, 185, 0);

    /// <summary>Arc colour for a reading. Charging green and the low-battery red/amber warnings keep
    /// priority in every mode; an unknown level falls back to the neutral foreground.</summary>
    public SKColor Arc(int? level, bool charging, int low, SKColor foreground)
    {
        if (charging) return ChargingGreen;
        int red = Math.Max(low, 10);
        if (level <= red) return LowRed;
        if (Mode == RingColorMode.Level) return level is null ? foreground : level > 50 ? ChargingGreen : WarningAmber;
        if (level <= red + 10) return WarningAmber;
        return Mode == RingColorMode.Fixed && level.HasValue ? new SKColor((byte)(Rgb >> 16), (byte)(Rgb >> 8), (byte)Rgb) : foreground;
    }
}

/// <summary>Config side of "Ring colour": <c>ring_color</c> and <c>ring_color_custom</c>.</summary>
public static class RingColorSettings
{
    public const string ModeKey = "ring_color";
    public const string CustomKey = "ring_color_custom";
    /// <summary>Starting colour of "Custom" before a colour is saved (the Windows default accent blue).</summary>
    public const uint StartingCustom = 0x0078D4;
    public static IReadOnlyList<string> Modes { get; } = Array.AsReadOnly(new[] { "default", "level", "accent", "custom" });

    /// <summary>The saved mode, or "default" for a missing, mistyped or unknown value (tolerated, never rejected on load).</summary>
    public static string Mode(JsonObject config) =>
        config[ModeKey] is JsonValue value && value.TryGetValue<string>(out string? mode) && Modes.Contains(mode, StringComparer.Ordinal) ? mode : "default";

    /// <summary>Exactly "#" followed by six hex digits.</summary>
    public static bool TryParseHex(string? text, out uint rgb)
    {
        rgb = 0;
        return text is { Length: 7 } && text[0] == '#'
            && uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
    }

    public static string Hex(uint rgb) => "#" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>
    /// The resolved ring as a cache key ("" for the original rule). It changes with the colour itself, so an
    /// accent change alone (the same "accent" setting) gives a new key (#590 review).
    /// </summary>
    public static string PreviewKey(RingColor ring) => ring == RingColor.Default ? "" : ring.Mode + ":" + Hex(ring.Rgb);

    /// <summary>The saved custom colour: <see cref="StartingCustom"/> when none is saved, null when the saved value is invalid.</summary>
    public static uint? Custom(JsonObject config)
    {
        if (!config.ContainsKey(CustomKey)) return StartingCustom;
        return config[CustomKey] is JsonValue value && value.TryGetValue<string>(out string? text) && TryParseHex(text, out uint rgb) ? rgb : null;
    }

    /// <summary>Resolve the setting for rendering. <paramref name="accent"/> is the Windows accent colour (0xRRGGBB),
    /// read by the tray only while "accent" is chosen; null when unavailable.</summary>
    public static RingColor Resolve(JsonObject config, uint? accent) => Mode(config) switch
    {
        "level" => RingColor.ByLevel,
        "accent" => accent is uint rgb ? RingColor.Fixed(rgb) : RingColor.Default,
        "custom" => Custom(config) is uint rgb ? RingColor.Fixed(rgb) : RingColor.Default,
        _ => RingColor.Default,
    };

    /// <summary>One Diagnostics line naming the rule that produced the ring colour.</summary>
    public static string Describe(JsonObject config, uint? accent)
    {
        string mode = Mode(config);
        switch (mode)
        {
            case "level": return "level";
            case "accent": return accent is uint rgb ? $"accent {Hex(rgb)} (from Windows)" : "accent (Windows colour unavailable, using default)";
            case "custom":
                if (!config.ContainsKey(CustomKey)) return $"custom {Hex(StartingCustom)} (no colour saved, starting colour)";
                return Custom(config) is uint custom ? "custom " + Hex(custom)
                    : $"custom (invalid colour {config[CustomKey]?.ToJsonString() ?? "null"} ignored, using default)";
            default:
                return config[ModeKey] is null ? "default" : config[ModeKey] is JsonValue value && value.TryGetValue<string>(out string? text) && text == "default"
                    ? "default" : $"default (unknown setting {config[ModeKey]!.ToJsonString()})";
        }
    }
}
