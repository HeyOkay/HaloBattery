using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private async Task VerifyGeneralFooter(List<object> checks)
    {
        void Check(string name,bool passed,object? actual=null)
        {checks.Add(new{name,passed,actual});if(!passed)throw new InvalidOperationException("Fixture check failed: "+name);}
        Navigate("general",false);await Task.Delay(100);root.UpdateLayout();
        Check("updates remain in General",VerificationDescendants(frame).OfType<TextBlock>().Any(t=>t.Text==T("settings.updates")));
        var quit=generalExitButton!;var scroll=pageHosts.Single().scroll;var grid=generalExitPage!;
        Check("Exit is in the scrolling General page only",quit is not null&&VerificationDescendants(scroll).Contains(quit)&&ReferenceEquals(scroll.Content,grid));
        Check("General has Auto cards and Star button rows",grid.RowDefinitions.Count==2&&grid.RowDefinitions[0].Height.IsAuto&&grid.RowDefinitions[1].Height.IsStar&&Grid.GetRow(quit)==1);
        Check("full viewport remains available without overlay or shadow",overscrollHost.Children.Count==2&&overscrollHost.RowDefinitions.Count==1&&quit!.Shadow is null);
        var oldMaxHeight=scroll.MaxHeight;scroll.MaxHeight=300;root.UpdateLayout();await Task.Delay(50);
        Check("General MinHeight follows a height-only viewport change",Math.Abs(grid.MinHeight-scroll.ViewportHeight)<=1/Scale);
        scroll.ChangeView(null,0,null,true);await Task.Delay(50);
        var beforeY=quit!.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point()).Y;
        scroll.ChangeView(null,scroll.ScrollableHeight,null,true);await Task.Delay(50);
        var afterY=quit.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point()).Y;
        Check("Exit scrolls with cards instead of overlaying them",scroll.VerticalOffset>0&&Math.Abs((beforeY-afterY)-scroll.VerticalOffset)<=1/Scale);
        Check("Exit follows the last card with normal padding",cards.Last(c=>c.IsLoaded&&c.Visibility==Visibility.Visible).TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0,cards.Last(c=>c.IsLoaded&&c.Visibility==Visibility.Visible).ActualHeight)).Y<afterY);
        scroll.MaxHeight=oldMaxHeight;root.UpdateLayout();await Task.Delay(50);
        Check("General min-height returns to the actual retained scroll viewport",Math.Abs(grid.MinHeight-scroll.ViewportHeight)<=1/Scale);
        VisualStateManager.GoToState(quit,"PointerOver",false);
        var backgrounds=VerificationDescendants(quit).Select(node=>node switch{Border b=>b.Background as SolidColorBrush,Panel p=>p.Background as SolidColorBrush,ContentPresenter c=>c.Background as SolidColorBrush,_=>null}).Where(brush=>brush is not null).Select(brush=>brush!.Color.ToString()).ToArray();
        Check("Exit hover uses discharged device red",backgrounds.Contains("#FFE81123"),backgrounds);
        VisualStateManager.GoToState(quit,"Normal",false);
        int before=Bridge.FixtureCommands.Count;
        ((IInvokeProvider)new ButtonAutomationPeer(quit).GetPattern(PatternInterface.Invoke)).Invoke();
        for(int i=0;Bridge.FixtureCommands.Count==before&&i<100;i++)await Task.Delay(20);
        Check("General Exit invokes the existing quit command",Bridge.FixtureCommands.Count==before+1&&JsonDocument.Parse(Bridge.FixtureCommands.Last()).RootElement.GetProperty("name").GetString()=="quit");
        foreach(var page in new[]{"devices","icons","notifications","advanced","about"})
        {
            Navigate(page,false);await Task.Delay(50);root.UpdateLayout();
            Check(page+" has no Exit button or reserved footer",generalExitButton is null&&generalExitPage is null&&!VerificationDescendants(frame).OfType<Button>().Any(button=>AutomationProperties.GetName(button)==T("settings.quit")));
            Check(page+" retains original bottom padding",pageHosts.Single().content.Padding.Bottom==36);
        }
        Navigate("advanced",false);await Task.Delay(80);
        var warning=VerificationDescendants(frame).OfType<Border>().FirstOrDefault(b=>b.Background is SolidColorBrush brush&&brush.Color.ToString()==(dark?"#FF433519":"#FFFFF4CE"));
        Check("experimental warning has no outline",warning is not null&&warning.BorderThickness==new Thickness(0));
    }
}
