namespace HaloBattery.Settings;

internal sealed partial class TrayContextMenu
{
    internal Task DrainRemoteRetirementsAsync() => Task.WhenAll(
        owned.Where(window=>window.IsRetiring).Select(window=>window.RetireAsync(false)).ToArray());
}
