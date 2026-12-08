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
    void Exit();
}
