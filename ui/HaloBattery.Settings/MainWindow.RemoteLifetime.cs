namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    // Transport/lifetime seam only. Existing hide/save/render implementations
    // and their visual timing remain unchanged.
    internal bool RemoteWorkPending => pendingReusableHide is {IsCompleted:false} ||
        windowStateWrite is {IsCompleted:false} || iconCatalogDialogOpen;
    internal async Task DrainRemoteWindowWritesAsync()
    {
        if(pendingReusableHide is {} hide)await hide;
        await Bridge.FlushAsync();
        if(!await FlushWindowStateAsync())throw new IOException("Could not save the Settings window state.");
    }
}
