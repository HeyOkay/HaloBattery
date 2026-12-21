using System.Runtime.CompilerServices;

namespace HaloBattery.AppHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Even malformed combined arguments must preserve headless pre-XAML
        // probe/help. No WinUI type or runtime call occurs in the parent branch.
        if (args.Contains("--probe") || args.Contains("--help")) return HaloBattery.Host.NativeEntry.Run(args);
        return args.Contains("--settings") ? RunSettings(args) : HaloBattery.Host.NativeEntry.Run(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunSettings(string[] args) => HaloBattery.Settings.WinUiEntry.Run(args,
        static () => new HaloBattery.Host.Surfaces.WidgetPreview());
}
