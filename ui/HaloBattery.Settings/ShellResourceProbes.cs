namespace HaloBattery.Settings;

// Accessors used only by the explicit nonce-protected demo diagnostics path.
public sealed partial class BatteryDayWindow
{
    internal ShellAnimatedSurface? ResourceProbeSurface => animatedSurface;
}
internal sealed partial class CustomTrayMenuWindow
{
    internal ShellAnimatedSurface ResourceProbeSurface => surface;
}
internal sealed partial class TrayContextMenu
{
    internal ShellAnimatedSurface[] ResourceProbeSurfaces => levels.Select(level => level.ResourceProbeSurface).ToArray();
}
