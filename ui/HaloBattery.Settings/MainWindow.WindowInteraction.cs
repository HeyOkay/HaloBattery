using Microsoft.UI.Xaml;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private SettingsResizeUnderlay? settingsResizeUnderlay;
    private bool settingsSizingLoop;
    private bool windowChromeDeferred, windowStateCaptureDeferred, resizeCompletionPending;
    private long chromeBatchCount, dragRegionWriteCount, windowStateCaptureCount;

    private void HandleSettingsResizeMessage(uint message)
    {
        if (message == 0x0231 && !closing) // WM_ENTERSIZEMOVE.
        {
            settingsSizingLoop = true;
            windowStateCaptureDeferred = true;
            windowStateTimer.Stop();
            StopSpotlightFrame();
            StopPointerFrameClock();
        }
        else if (message is 0x0232 or 0x001F or 0x0082) // Exit, cancel, destroy.
        {
            var wasSizing = settingsSizingLoop;
            settingsSizingLoop = false;
            if (wasSizing && message != 0x0082) QueueResizeCompletion();
        }
    }

    private void EndResizeForLifecycle()
    {
        // The caller captures synchronously before setting hidden/closing flags.
        settingsSizingLoop = false;
        windowStateCaptureDeferred = false;
    }

    private void QueueResizeCompletion()
    {
        if (closing || resizeCompletionPending) return;
        resizeCompletionPending = true;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            resizeCompletionPending = false;
            if (closing || settingsSizingLoop || IsSettingsWindowHidden) return;
            if (windowStateCaptureDeferred)
            {
                windowStateCaptureDeferred = false;
                CaptureWindowState();
            }
            if (windowChromeDeferred || windowMinimumPending)
            {
                windowChromeDeferred = false;
                QueueWindowChromeRefresh();
            }
            InvalidateCardSpotlightGeometry();
        })) resizeCompletionPending = false;
    }

    private bool windowChromePending,windowMinimumPending;
    private XamlRoot? windowLayoutRoot;
    private double windowLayoutScale;
#if HALO_BATTERY_VERIFICATION
    private WindowInteractionMetrics? windowInteractionMetrics;
    private sealed class WindowInteractionMetrics
    {
        internal long LayoutCalls,PageLayouts,ChromeBatches,NativePositionEvents,RailFrames;
    }
#endif

    private void QueueWindowChromeRefresh(bool updateMinimum=false)
    {
        if(closing) return;
        windowMinimumPending|=updateMinimum;
        if(IsSettingsWindowHidden) return;
        if(settingsSizingLoop) { windowChromeDeferred=true;return; }
        if(windowChromePending) return;
        windowChromePending=true;
        if(!DispatcherQueue.TryEnqueue(()=>
        {
            windowChromePending=false;
            if(closing) { windowMinimumPending=false;return; }
            if(IsSettingsWindowHidden) return;
            if(settingsSizingLoop) { windowChromeDeferred=true;return; }
            var minimum=windowMinimumPending;windowMinimumPending=false;
#if HALO_BATTERY_VERIFICATION
            if(windowInteractionMetrics is {} metrics) metrics.ChromeBatches++;
#endif
            UpdateMaximizeButton();
            chromeBatchCount++;
            if(minimum) UpdateMinimumWidth();
            else { PositionPill();UpdateDragRegion(); }
        })) { windowChromePending=false;windowMinimumPending=false; }
    }

    private void AttachWindowLayoutRoot()
    {
        if(ReferenceEquals(windowLayoutRoot,root.XamlRoot)) return;
        DetachWindowLayoutRoot();
        windowLayoutRoot=root.XamlRoot;
        if(windowLayoutRoot is null) return;
        windowLayoutScale=windowLayoutRoot.RasterizationScale;
        windowLayoutRoot.Changed+=OnWindowLayoutRootChanged;
    }

    private void DetachWindowLayoutRoot()
    {
        if(windowLayoutRoot is not null) windowLayoutRoot.Changed-=OnWindowLayoutRootChanged;
        windowLayoutRoot=null;
    }

    private void OnWindowLayoutRootChanged(XamlRoot sender,XamlRootChangedEventArgs args)
    {
        if(closing || sender.RasterizationScale==windowLayoutScale) return;
        windowLayoutScale=sender.RasterizationScale;
        CaptureWindowState();
        QueueWindowChromeRefresh(updateMinimum:true);
    }
}
