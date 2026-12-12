using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private static void InvokeFeatureButton(Button button)
    {
        if(!button.IsEnabled)throw new InvalidOperationException("The feature action is disabled.");
        var invoke=new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) as IInvokeProvider
            ??throw new InvalidOperationException("The feature action has no Invoke pattern.");
        invoke.Invoke();
    }
    private static IEnumerable<DependencyObject> FeatureChildren(DependencyObject element)
    {
        yield return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
            foreach(var child in FeatureChildren(VisualTreeHelper.GetChild(element,i)))yield return child;
    }
    internal async Task<JsonObject> IconifyFeatureActionAsync(string action,string key,string? query,string? iconId)
    {
        RequireFeatureQa();
        if(action=="open")
        {
            NavigateFromBackend("devices",key);root.UpdateLayout();await Task.Delay(50);
            var card=cards.Single(item=>item.TitleElement is TextBlock title && title.Text==T("settings.iconify_title"));
            InvokeFeatureButton(card.ActionElement as Button??throw new InvalidOperationException("No browse button."));
            await Task.Delay(50);
        }
        var view=iconCatalog??throw new InvalidOperationException("The icon browser is not open.");
        switch(action)
        {
            case "open":case "snapshot":break;
            case "search":case "search-start":
                view.Search.Text=query??"";
                InvokeFeatureButton(((Grid)view.Search.Parent).Children.OfType<Button>().Single());
                break;
            case "select":
                if(iconId is null || !view.ById.ContainsKey(iconId))throw new InvalidOperationException("The requested tile is not on the current page.");
                view.Results.SelectedItem=iconId;break;
            case "apply":InvokeFeatureButton(view.Apply);break;
            case "restore":
                InvokeFeatureButton(FeatureChildren(root).OfType<Button>().Single(button=>button.Content?.ToString()==T("settings.iconify_restore")));
                break;
            default:throw new ArgumentException("Unknown icon browser action.");
        }
        if(action is not ("open" or "snapshot" or "search-start"))
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(50);
            while(CatalogActive(view) && (view.Loading || previewPending) && clock.Elapsed.TotalSeconds<35)await Task.Delay(50);
        }
        // Guarded QA only: reveal the actual results host so real container decoding is observable.
        if(CatalogActive(view)&&view.Panel.IsExpanded&&view.FirstThumbnailMs==0)
        {
            root.UpdateLayout();view.Results.StartBringIntoView(new BringIntoViewOptions{VerticalAlignmentRatio=0});
            if(view.Results.Items.Count>0)view.Results.ScrollIntoView(view.Results.Items[0]);
            root.UpdateLayout();await Task.Delay(50);
        }
        return IconifyFeatureSnapshot();
    }
    internal void BeginFeatureApplyAndExit()
    {
        RequireFeatureQa();
        var view=iconCatalog??throw new InvalidOperationException("The icon browser is not open.");
        InvokeFeatureButton(view.Apply);
    }
    internal JsonObject IconifyFeatureSnapshot()
    {
        RequireFeatureQa();
        if(iconCatalog is not { } view)return new(){["Open"]=false};
        var ids=new JsonArray();foreach(var tile in view.Items.Take(50))ids.Add((JsonNode?)JsonValue.Create(tile.Id));
        return new()
        {
            ["Open"]=CatalogActive(view),["Expanded"]=view.Panel.IsExpanded,["DeviceKey"]=view.DeviceKey,
            ["Query"]=view.Query,["Status"]=view.Status.Text,["Loading"]=view.Loading,["Items"]=ids,
            ["SearchMetrics"]=view.SearchMetrics?.DeepClone(),["ResultsVisibleMs"]=view.ResultsVisibleMs,["FirstThumbnailMs"]=view.FirstThumbnailMs,
            ["Total"]=view.Total,["Start"]=view.Start,["SelectedId"]=view.SelectedId,["ApplyEnabled"]=view.Apply.IsEnabled,
            ["Current"]=view.Current.Text,["Metadata"]=view.Metadata.Text,["Notices"]=view.Notices,
            ["DetailWidth"]=view.Preview80.Source is BitmapImage detail?detail.PixelWidth:0,
            ["ActualWidth"]=view.PreviewActual.Source is BitmapImage actual?actual.PixelWidth:0,
            ["MainPreviewWidth"]=previewImage?.Source is BitmapImage main?main.PixelWidth:0,
            ["PreviewPending"]=previewPending,["CustomIconId"]=SelectedDevice?.CustomIconId,
            ["CustomIconUnavailable"]=SelectedDevice?.CustomIconUnavailable
        };
    }
}
