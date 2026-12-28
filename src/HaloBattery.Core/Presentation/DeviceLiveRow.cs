using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Presentation;

/// <summary>
/// The one rule for "this row is drawn as a live device" in the taskbar widget: its One Ring selection, the arrival
/// animation, the caption and the fallback ring. A row is live when it is online, or when its polling is paused with
/// a level it holds (a keyboard asked only after typing, e.g. the Lofree Hyzen, ATK/VGN or MCHOSE K99, keeps its last
/// level with <c>Online=false, PollingPaused=true</c> while it waits for typing; #943, #952 review). A truly offline row, or a
/// paused row with no level yet, is not live, so it never becomes the One Ring device or gets a number. That includes the
/// Hyzen's asleep row (<c>Online=false, Asleep=true</c>, not paused) once the receiver says the keyboard is asleep (#943).
/// The tray icon's style (TrayPreferences: Online || PollingPaused) also keeps a paused row with no level un-greyed;
/// that decides how an icon looks, not whether a row is shown or picked.
/// </summary>
public static class DeviceLiveRow
{
    public static bool ShownAsLive(DeviceStatus status) =>
        status.Online || status.PollingPaused && status.Level is >= 0 and <= 100;
}
