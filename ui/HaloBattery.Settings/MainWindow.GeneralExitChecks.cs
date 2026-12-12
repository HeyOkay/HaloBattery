using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    internal async Task<JsonObject> CheckGeneralExitForFeatureAsync(JsonObject request)
    {
        RequireFeatureQa();
        if(IsClosingSettings||IsSettingsWindowHidden||pageContentUnloaded)throw new InvalidOperationException("Settings must be visible.");
        bool rebuild=false;
        if(request["light"] is JsonValue light)
        {
            var theme=light.GetValue<bool>()?"light":"dark";
            if(themeOverride!=theme){themeOverride=theme;ApplyTheme();BuildHeader();rebuild=true;}
        }
        string page=request["page"]?.GetValue<string>()??current;
        if(!State.Pages.Any(item=>item.Id==page))throw new ArgumentException("Unknown Settings page.");
        if(current!=page||rebuild)Navigate(page,false);
        string mode=request["mode"]?.GetValue<string>()??"tall";
        if(mode is not ("tall" or "low"))throw new ArgumentException("Unknown QA window mode.");
        int height=(int)Math.Round((mode=="low"?560:900)*Scale);
        if(AppWindow.Size.Height!=height)AppWindow.Resize(new SizeInt32(AppWindow.Size.Width,height));
        await Task.Delay(120);root.UpdateLayout();
        var (content,scroll)=pageHosts.Single();root.UpdateLayout();
        string position=request["position"]?.GetValue<string>()??"end";
        for(int attempt=0;attempt<80;attempt++)
        {
            root.UpdateLayout();
            double target=position=="middle"?scroll.ScrollableHeight/2:position=="start"?0:position=="snapshot"?scroll.VerticalOffset:scroll.ScrollableHeight;
            scroll.ChangeView(null,target,null,true);await Task.Delay(20);
            if(Math.Abs(scroll.VerticalOffset-target)<=1/Scale&&Math.Abs(scroll.ViewportHeight-scroll.ActualHeight)<=1/Scale)break;
        }
        root.UpdateLayout();
        Rect Bounds(FrameworkElement element){var point=element.TransformToVisual(root).TransformPoint(new Point());return new(point.X,point.Y,element.ActualWidth,element.ActualHeight);}
        static JsonObject Box(Rect value)=>new(){["X"]=value.X,["Y"]=value.Y,["Width"]=value.Width,["Height"]=value.Height,["Bottom"]=value.Bottom,["Right"]=value.Right};
        var viewport=Bounds(scroll);var panel=Bounds(overscrollHost);var quit=generalExitButton;
        var exit=quit is null?new Rect():Bounds(quit);
        FrameworkElement? last=(FrameworkElement?)cards.LastOrDefault(item=>item.IsLoaded&&item.Visibility==Visibility.Visible)??content.Children.OfType<FrameworkElement>().LastOrDefault(item=>item.IsLoaded&&item.Visibility==Visibility.Visible);
        var lastBounds=last is null?new Rect():Bounds(last);
        bool inScroll=false;
        if(quit is not null)for(DependencyObject? node=quit;node is not null;node=VisualTreeHelper.GetParent(node))if(ReferenceEquals(node,scroll)){inScroll=true;break;}
        bool visible=quit is {IsLoaded:true,Visibility:Visibility.Visible}&&exit.Bottom>viewport.Top&&exit.Top<viewport.Bottom;
        bool buttonHit=visible&&VisualTreeHelper.FindElementsInHostCoordinates(new Point(exit.X+exit.Width/2,exit.Y+exit.Height/2),root).Any(item=>ReferenceEquals(item,quit));
        int actualButtons=SettingsParityControls().OfType<Button>().Count(item=>item.Content is string text&&text==T("settings.quit"));
        var grid=generalExitPage;
        var result=new JsonObject
        {
            ["Hwnd"]=hwnd.ToInt64(),["Pid"]=Environment.ProcessId,["Page"]=current,["Light"]=!dark,["Theme"]=dark?"dark":"light",["WindowMode"]=mode,["WindowHeightDip"]=AppWindow.Size.Height/Scale,["XamlRootScale"]=Scale,
            ["RootBounds"]=Box(new(0,0,root.ActualWidth,root.ActualHeight)),["PanelBounds"]=Box(panel),["ScrollBounds"]=Box(viewport),["ExitBounds"]=quit is null?null:Box(exit),["LastCardBounds"]=Box(lastBounds),
            ["ExitPresent"]=quit is not null,["ExitButtonCount"]=actualButtons,["ExitVisible"]=visible,["ExitInScroll"]=inScroll,["ButtonHitTestable"]=buttonHit,["QuitEnabled"]=quit?.IsEnabled??false,
            ["LastCardAboveExit"]=quit is not null&&lastBounds.Bottom<=exit.Top-8,["NoOverlay"]=overscrollHost.Children.Count==2,["ShadowPresent"]=quit?.Shadow is not null,
            ["FooterRemoved"]=overscrollHost.RowDefinitions.Count==1&&Math.Abs(viewport.Height-panel.Height)<=1/Scale,
            ["ScrollOffset"]=scroll.VerticalOffset,["ScrollableHeight"]=scroll.ScrollableHeight,["ViewportHeight"]=scroll.ViewportHeight,["ExtentHeight"]=scroll.ExtentHeight,["BottomPadding"]=content.Padding.Bottom,
            ["GridIdentity"]=grid is null?0:RuntimeHelpers.GetHashCode(grid),["GridMinHeight"]=grid?.MinHeight??0,["ExpectedGridMinHeight"]=scroll.ViewportHeight,["GridBounds"]=grid is null?null:Box(Bounds(grid)),
            ["Rows"]=grid is null?new JsonArray():new JsonArray(grid.RowDefinitions.Select(row=>(JsonNode)JsonValue.Create(row.Height.IsAuto?"Auto":row.Height.IsStar?"Star":"Pixel")!).ToArray()),
            ["ExitRightInset"]=GeneralExitRightInset,["ExitBottomInset"]=GeneralExitBottomInset,["OuterPanelCornerRadius"]=card.CornerRadius.TopLeft,
            ["Pages"]=new JsonArray(State.Pages.Select(item=>(JsonNode)JsonValue.Create(item.Id)!).ToArray())
        };
        if(request["invokeExit"]?.GetValue<bool>()==true)
        {
            if(quit is null)throw new InvalidOperationException("Exit only exists on General.");
            var invoke=new ButtonAutomationPeer(quit).GetPattern(PatternInterface.Invoke) as IInvokeProvider??throw new InvalidOperationException("Exit has no Invoke provider.");
            invoke.Invoke();result["AutomationPeerInvoked"]=true;result["Accepted"]=true;
        }
        return result;
    }
}
