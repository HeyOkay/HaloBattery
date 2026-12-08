namespace HaloBattery.Settings;
internal sealed partial class UnifiedTrayHost
{
    private HaloBattery.Core.Iconify.IconifyCatalogService? settingsCatalog;
    private long settingsVisibilityGeneration;
    private void OnSettingsVisibilityChanged(bool visible)
    {
        if(disposed)return;
        long generation=++settingsVisibilityGeneration;
        if(visible){CancelUiIdle();memory.SurfaceOpened("settings");return;}
        previewSession?.Suspend();
        if(settingsCatalog is {} catalog)_=SuspendSettingsCatalogAsync(catalog,generation);
        else memory.SurfaceClosed("settings");
        ReconsiderUiIdle();
    }
    private async Task SuspendSettingsCatalogAsync(HaloBattery.Core.Iconify.IconifyCatalogService catalog,long generation)
    {
        try {await catalog.SuspendAsync();}
        catch(OperationCanceledException) { }
        catch(Exception error){Log("Settings catalogue suspension failed "+error);}
        finally
        {
            if(!disposed && generation==settingsVisibilityGeneration && settings is {IsSettingsWindowHidden:true})
                memory.SurfaceClosed("settings");
            ReconsiderUiIdle();
        }
    }
}
