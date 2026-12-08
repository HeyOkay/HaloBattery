using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace HaloBattery.Tray.Notifications;

public sealed class NativeNotificationState : IUserNotificationState
{
    // Same 2/3/4 policy as Python; quiet-time ballons also use NIIF_RESPECT_QUIET_TIME.
    // https://learn.microsoft.com/windows/win32/api/shellapi/ne-shellapi-query_user_notification_state
    public bool FullscreenAppRunning() => QueryCurrentThread();

    // Called on the selected owner. Native policy and error behavior are unchanged.
    internal static bool QueryCurrentThread()
    {
        try
        {
            if (PInvoke.SHQueryUserNotificationState(out var state).Value != 0) return false;
            return IsFullscreenState((int)state);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
    public static bool IsFullscreenState(int state) => state is 2 or 3 or 4;
}
