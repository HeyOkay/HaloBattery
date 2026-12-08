using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HaloBattery.Settings;

public sealed partial class MainWindow
{
    private Grid? generalExitPage;
    private Button? generalExitButton;
    private const double GeneralExitRightInset=36,GeneralExitBottomInset=28;

    private void BuildGeneralExitPage(Grid page,StackPanel cardsContent)
    {
        Grid.SetRow(cardsContent,0);
        page.RowDefinitions.Add(new(){Height=GridLength.Auto});
        page.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        var quit=ActionButton("settings.quit","quit");
        AutomationProperties.SetName(quit,T("settings.quit"));
        quit.HorizontalAlignment=HorizontalAlignment.Right;quit.VerticalAlignment=VerticalAlignment.Bottom;
        quit.Margin=new(0,0,GeneralExitRightInset,GeneralExitBottomInset);
        quit.Resources["ButtonBackgroundPointerOver"]=Brush(ExitHoverBackground);
        quit.Resources["ButtonBackgroundPressed"]=Brush(ExitPressedBackground);
        quit.Resources["ButtonForegroundPointerOver"]=Brush("#FFFFFF");
        quit.Resources["ButtonForegroundPressed"]=Brush("#FFFFFF");
        Grid.SetRow(quit,1);page.Children.Add(quit);
        generalExitPage=page;generalExitButton=quit;
    }
    private void UpdateGeneralExitViewport(ScrollViewer scroll)
    {
        // Navigate can transfer this content into its previous ScrollViewer.
        // Always read the actual owner, never capture the discarded fresh one.
        if(scroll.Content is not Grid page||!ReferenceEquals(page,generalExitPage))return;
        double height=scroll.ViewportHeight;
        if(double.IsFinite(height)&&height>=0&&page.MinHeight!=height)page.MinHeight=height;
    }
}
