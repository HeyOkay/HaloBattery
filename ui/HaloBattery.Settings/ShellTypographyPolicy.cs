namespace HaloBattery.Settings;

internal readonly record struct ShellFontBinding(string Family, ushort Weight);

// The restored original day flyout uses its own saved font bindings.
internal static class ShellTypographyPolicy
{
    internal const string CanonicalFamily = "Segoe UI Variable Text, Segoe UI";

    internal static ShellFontBinding MenuBinding(bool header, string? language = null) =>
        new(Family(language), header ? (ushort)600 : (ushort)400);

    internal static ShellFontBinding MenuDetailBinding(string? language = null) =>
        new(Family(language).Replace("Segoe UI Variable Text", "Segoe UI Variable Small", StringComparison.Ordinal), 400);

    // Latin/Cyrillic always use the system text face. Keep the existing explicit
    // script-specific fallback faces before the final legacy Segoe UI fallback.
    private static string Family(string? hint) => hint switch
    {
        "zh-CN" or "Microsoft YaHei UI" => "Segoe UI Variable Text, Microsoft YaHei UI, Microsoft YaHei, Segoe UI",
        "zh-TW" or "Microsoft JhengHei UI" => "Segoe UI Variable Text, Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI",
        "ja" or "Yu Gothic UI" => "Segoe UI Variable Text, Yu Gothic UI, Meiryo UI, Meiryo, Segoe UI",
        _ => CanonicalFamily
    };

}
