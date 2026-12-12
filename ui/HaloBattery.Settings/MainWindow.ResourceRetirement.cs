namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    internal bool ReuseSettingsWindow {get;set;}
    private bool destroySettingsWindow;
    internal Task DestroySettingsWindowAsync()
    {
        destroySettingsWindow=true;
        return ShutdownSettingsWindowAsync();
    }
    private Task? pendingReusableHide;
    private long pendingReusableHideGeneration;

    private Task HideReusableSettingsAsync()
    {
        // Repeated native close requests share the same save/unload operation.
        // A reopen increments the generation, so a later close can cancel that restore.
        if(IsSettingsWindowHidden && pendingReusableHide is {IsCompleted:false} &&
            pendingReusableHideGeneration==pageRetirementGeneration)return pendingReusableHide;
        long generation=++pageRetirementGeneration;
        pendingReusableHideGeneration=generation;
        return pendingReusableHide=RetireReusableSettingsAsync(generation);
    }

    private async Task RetireReusableSettingsAsync(long generation)
    {
        try
        {
            bool alreadyHidden=IsSettingsWindowHidden && startupCompleted;
            if(alreadyHidden)CancelSettingsViewRestore();
            else {CaptureWindowState();windowStateTimer.Stop();}
            pendingEditorCommit?.Invoke();pendingEditorCommit=null;
            if(!alreadyHidden)
            {
                IsSettingsWindowHidden=true;AppWindow.Hide();
                if(!startupCompleted)CompleteHiddenSettingsStartup();
                OnSettingsWindowHidden();
            }
            var savedPage=pageContentUnloaded?retiredPageState??normalWindowState:normalWindowState;
            await Bridge.FlushAsync();await FlushWindowStateAsync();
            // Closing the splash may finish page creation while the window is hidden.
            if(startupCompleted && !pagesInitializing && generation==pageRetirementGeneration &&
                IsSettingsWindowHidden && !IsClosingSettings)UnloadSettingsPage(savedPage);
        }
        finally
        {
            if(pendingReusableHideGeneration==generation)pendingReusableHide=null;
        }
    }
    private void CompleteHiddenSettingsStartup()
    {
        // A user may close the splash before its first compositor frame. Finish
        // preparing the hidden view without waiting for a visible render event.
        CancelStartupSplash();showAfterStartup=null;
        buildingStartupContent=true;
        try {ApplyState(State);}finally{buildingStartupContent=false;}
        root.Children.Remove(startupSplash);
        startupCompleted=true;pagesInitializing=false;startupRevealing=false;
        SetStartupChromeVisibility();body.IsHitTestVisible=true;
        var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(body);
        visual.StopAnimation("Opacity");visual.Opacity=1;
    }
}
