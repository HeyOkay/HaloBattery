using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private static void RequireFeatureQa()
    {
        if (!FeatureVerificationGuard.Allowed)
            throw new InvalidOperationException("Feature diagnostics require the opt-in demo host.");
    }

    internal async Task InvokeWhatsNewForFeatureQaAsync()
    {
        RequireFeatureQa();
        if (IsClosingSettings) throw new InvalidOperationException("Settings is closing.");
        Navigate("about", false); root.UpdateLayout();
        await Task.Delay(50);
        var card = cards.Single(item => item.TitleElement is TextBlock title && title.Text == T("whatsnew.title"));
        var button = card.ActionElement as Button ?? throw new InvalidOperationException("What's New has no action button.");
        var invoke = new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) as IInvokeProvider
            ?? throw new InvalidOperationException("What's New has no native Invoke pattern.");
        invoke.Invoke();
        await Task.Delay(50);
    }

    internal async Task SetFeatureLanguageAsync(string language)
    {
        RequireFeatureQa();
        if (IsClosingSettings) throw new InvalidOperationException("Settings is closing.");
        if (!State.Options.Languages.Any(item => item.Value.GetString() == language))
            throw new ArgumentException("Unknown application language.", nameof(language));
        Bridge.SendCommand("setGlobal", SettingsJson.Object(("key", "language"), ("value", language)));
        await Task.Delay(50); root.UpdateLayout();
        if (State.Language != language) throw new InvalidOperationException("The production language command did not update Settings.");
    }

    internal async Task SetFeatureViewForRetirementCheckAsync()
    {
        RequireFeatureQa();
        if(IsClosingSettings || IsSettingsWindowHidden || pageContentUnloaded)
            throw new InvalidOperationException("Settings must be visible for the view-state check.");
        Navigate("advanced",false);
        foreach(var item in cards.Where(item=>item.Expandable))item.IsExpanded=true;
        root.UpdateLayout();
        if(frame.Content is not Page{Content:ScrollViewer scroll})throw new InvalidOperationException("Settings page has no scroll view.");
        for(int attempt=0;attempt<50;attempt++)
        {
            root.UpdateLayout();scroll.UpdateLayout();
            double target=Math.Min(180,scroll.ScrollableHeight);
            scroll.ChangeView(null,target,null,true);
            if(scroll.IsLoaded && scroll.ViewportHeight>0 && Math.Abs(scroll.VerticalOffset-target)<=1/Scale)
            {CaptureWindowState();await FlushWindowStateAsync();return;}
            await Task.Delay(20);
        }
        throw new InvalidOperationException("Settings scroll position did not settle.");
    }

    internal void RequirePendingStartupForFeatureQa()
    {
        RequireFeatureQa();
        if(startupCompleted)throw new InvalidOperationException("Early-close verification missed startup.");
    }

    internal async Task CloseTwiceWithPendingSaveForFeatureQaAsync()
    {
        RequireFeatureQa();
        if(IsSettingsWindowHidden || pageContentUnloaded || IsClosingSettings)
            throw new InvalidOperationException("Double-close verification requires an open Settings page.");
        await Bridge.FlushAsync();await FlushWindowStateAsync();
        var barrier=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? first=null,second=null;
        windowStateWrite=barrier.Task;
        try
        {
            first=ShutdownSettingsWindowAsync();
            if(first.IsCompleted || !IsSettingsWindowHidden || frame.Content is null)
                throw new InvalidOperationException("Double-close verification missed a pending save.");
            second=ShutdownSettingsWindowAsync();
        }
        finally
        {
            if(ReferenceEquals(windowStateWrite,barrier.Task))windowStateWrite=null;
            barrier.TrySetResult(true);
            if(first is not null)await first;
            if(second is not null)await second;
        }
    }

    internal JsonObject FeatureSettingsSnapshot()
    {
        RequireFeatureQa();
        return new JsonObject
        {
            ["Hwnd"] = WinRT.Interop.WindowNative.GetWindowHandle(this).ToInt64(),
            ["ResizeUnderlayActive"] = settingsResizeUnderlay?.Enabled ?? false,
            ["ResizeUnderlayApplyCount"] = settingsResizeUnderlay?.ApplyCount ?? 0,
            ["ResizeUnderlayError"] = settingsResizeUnderlay?.LastError ?? 0,
            ["NativeSizingActive"] = settingsSizingLoop,
            ["ChromeBatchCount"] = chromeBatchCount,
            ["DragRegionWriteCount"] = dragRegionWriteCount,
            ["WindowStateCaptureCount"] = windowStateCaptureCount,
            ["ResizeCompletionPending"] = resizeCompletionPending,
            ["SpotlightFlushCount"] = spotlightFlushCount,
            ["SpotlightGeometryBuildCount"] = spotlightGeometryBuildCount,
            ["RefreshMetrics"]=Bridge.DirectStateRefreshMetrics(),
            ["PageUnloaded"]=pageContentUnloaded,["PageHostCount"]=pageHosts.Count,
            ["PageBindingCount"]=pageBindings.Count,["CardCount"]=cards.Count,
            ["HasPreviewPresenter"]=previewPresenter is not null,["HasPreviewImage"]=previewImage is not null,
            ["HasPreviewCard"]=previewCard is not null,["HasCatalog"]=iconCatalog is not null,
            ["SavedPage"]=retiredPageState?.Page??normalWindowState.Page,
            ["SavedDeviceKey"]=retiredPageState?.SelectedDeviceKey??normalWindowState.SelectedDeviceKey,
            ["SavedScrollOffset"]=retiredPageState?.ScrollOffset??normalWindowState.ScrollOffset,
            ["SavedExpandedCards"]=retiredPageState?.ExpandedCards??normalWindowState.ExpandedCards,
            ["ScrollOffset"]=frame.Content is Page{Content:ScrollViewer scroll}?scroll.VerticalOffset:0,
            ["ExpandedCards"]=new string(cards.Take(256).Select(item=>item.Expandable&&item.IsExpanded&&!ReferenceEquals(item,iconCatalog?.Panel)?'1':'0').ToArray()),
            ["SelectedDeviceName"]=State.Devices.FirstOrDefault(device=>device.Key==selectedDeviceKey)?.Name,
            ["Language"] = State.Language, ["Version"] = State.Version, ["Page"] = current,
            ["SelectedDeviceKey"] = selectedDeviceKey, ["Closing"] = IsClosingSettings,
            ["PreviewPending"] = previewPending, ["PreviewDeviceKey"] = previewDeviceKey
        };
    }
}
