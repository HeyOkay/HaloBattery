namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // Transport/lifetime seam only. Existing hide/save/render implementations
    // and their visual timing remain unchanged.
    // Hide() already dismissed view-only dialogs. Their asynchronous visual
    // close must not retain an invisible WinUI process; durable saves still drain.
    internal bool RemoteWorkPending => pendingReusableHide is {IsCompleted:false} ||
        windowStateWrite is {IsCompleted:false} || (!IsSettingsWindowHidden && iconCatalogDialogOpen);
    // False: accepted settings drained, but the window geometry could not be written. Geometry
    // is view state already attempted when the window hid; like every other caller of
    // FlushWindowStateAsync, idle retirement must not wait on it. Throwing here left the
    // hidden WinUI process resident with no retry, which also held back updates and trimming.
    internal async Task<bool> DrainRemoteWindowWritesAsync()
    {
        if(pendingReusableHide is {} hide)await hide;
        await Bridge.FlushAsync();
        return await FlushWindowStateAsync();
    }
}
