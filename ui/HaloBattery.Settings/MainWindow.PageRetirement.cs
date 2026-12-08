using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private bool pageContentUnloaded, pageThemeDirty;
    private long pageRetirementGeneration;
    private SettingsWindowState? retiredPageState;
    private string? retiredPageLanguage;

    private void UnloadSettingsPage(SettingsWindowState saved)
    {
        // A cancelled reopen may have created a fresh editor while still hidden.
        // Commit accepted text before dropping the delegate that owns its TextBox.
        pendingEditorCommit?.Invoke();pendingEditorCommit=null;
        if(frame.Content is not Page page)return;
        retiredPageState=saved;retiredPageLanguage=State.Language;
        CancelSettingsViewRestore();StopIconCatalog();
        ResetPageEntry();ResetContentWheelObservation();ResetCardSpotlights();StopPageEntryWheelFilter();
        // Dispose only controls owned by this page/footer. Header and rail retain
        // their existing controls and spotlight epoch across a normal hide.
        // Weak-table keys can outlive their WinRT projection after NativeAOT GC.
        // Only loaded controls in the strong active set have a live native owner;
        // unloaded entries are ephemerons and do not keep their page alive.
        foreach(var surface in activeControlSpotlights.ToArray())
        {
            if(surface.Disposed){activeControlSpotlights.Remove(surface);continue;}
            var owner=surface.Owner;
            bool owned=false;
            for(DependencyObject? node=owner;node is not null;node=VisualTreeHelper.GetParent(node))
                if(ReferenceEquals(node,page)){owned=true;break;}
            if(owned){surface.Dispose();controlSpotlights.Remove(owner);}
        }
        previewTimer?.Stop();previewGeneration++;previewPending=false;previewDirty=true;
        previewCard?.DetachAction();previewPresenter?.Dispose();
        previewImage=null;previewPresenter=null;previewCard=null;previewPage=null;previewDeviceKey=null;pageError=null;
        pageBindings.Clear();cards.Clear();pageHosts.Clear();AttachSpotlightScroll();
        generalExitPage=null;generalExitButton=null;
        pageContentUnloaded=true;
        frame.Content=null;frame.BackStack.Clear();frame.ForwardStack.Clear();
    }

    private async Task<bool> RestoreUnloadedSettingsPageAsync(string? requestedPage,string? requestedKey)
    {
        long generation=pageRetirementGeneration;
        var saved=retiredPageState??normalWindowState;
        CancelSettingsViewRestore();
        string next=requestedPage??saved.Page;
        if(!State.Pages.Any(page=>page.Id==next))next="general";
        string? key=requestedKey??saved.SelectedDeviceKey;
        selectedDeviceKey=State.Devices.Any(device=>device.Key==key)?key:
            State.Devices.Any(device=>device.Key==State.SelectedDeviceKey)?State.SelectedDeviceKey:State.Devices.FirstOrDefault()?.Key;
        bool restore=next==saved.Page && (next is not ("devices" or "icons") || selectedDeviceKey==saved.SelectedDeviceKey);
        bool refreshTheme=pageThemeDirty || ReadDarkTheme()!=dark;
        bool refreshChrome=refreshTheme || retiredPageLanguage!=State.Language;
        if(refreshTheme){ApplyTheme();pageThemeDirty=false;}
        current=next;cards.Clear();frame.Content=BuildPage(next);AttachSpotlightScroll();BuildNavigation();
        if(refreshChrome)BuildHeader();
        restoredSettingsView=new(TaskCreationOptions.RunContinuationsAsynchronously);
        pendingSettingsView=restore?saved:null;
        if(restore && saved.ExpandedCards.Length==cards.Count)
            for(int index=0;index<cards.Count;index++)
                if(cards[index].Expandable && !ReferenceEquals(cards[index],iconCatalog?.Panel))
                    cards[index].IsExpanded=saved.ExpandedCards[index]=='1';
        root.UpdateLayout();
        if(restore && saved.ScrollOffset>0)
        {
            RestoreSettingsViewStateAfterNavigation();
            await WaitForRestoredSettingsViewAsync();
        }
        else
        {
            if(frame.Content is Page{Content:ScrollViewer scroll})scroll.ChangeView(null,0,null,true);
            pendingSettingsView=null;restoredSettingsView.TrySetResult(true);
        }
        if(generation!=pageRetirementGeneration || IsClosingSettings)return false;
        pageContentUnloaded=false;retiredPageState=null;retiredPageLanguage=null;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,UpdateMinimumWidth);
        return true;
    }
}
