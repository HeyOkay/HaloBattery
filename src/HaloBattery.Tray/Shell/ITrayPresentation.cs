using HaloBattery.Tray.Notifications;
namespace HaloBattery.Tray.Shell;

public sealed record TrayAnchor(int Left, int Top, int Right, int Bottom);
public sealed record TrayDeviceView(string Key, string Name, string State, int? Level, bool Charging, bool Online, string Kind);
public interface ITrayPresentation
{
    void BindDispatchOwner(Func<Func<bool>, bool> owner) { }
    void Dispatch(Action action);
    void ShowFlyout(TrayDeviceView device, TrayAnchor anchor);
    void ShowSettings(TrayDeviceView device);
    void ShowContextMenu(TrayDeviceView device, TrayAnchor anchor);
    void Notify(BatteryNotification notification);
    void PreviewCapsule(string label) { }
    void ClearBatteryWarning(string deviceKey) { }
    void Exit();
    /// <summary>
    /// Python SettingsHost.busy_for_update (#631): true while Settings or another UI surface would be
    /// interrupted by an automatic update restart. Read on the dispatch thread. Unknown presentations
    /// report busy, so they never authorize an automatic restart.
    /// </summary>
    bool BusyForUpdate => true;
    /// <summary>
    /// #962: the taskbar widget's Diagnostics lines, as its host last computed them on its own thread
    /// (never sampled at report time), with the age of that capture worked out when this is read.
    /// Empty when no widget runs.
    /// </summary>
    IReadOnlyList<string> WidgetReport => [];
}
