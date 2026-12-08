using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace HaloBattery.Settings;

public sealed partial class BatteryDayWindow
{
    // Read-only actual visual tree evidence for the nonce-protected demo seam.
    internal JsonObject PlotForSmoke()
    {
        var lines=plot.Children.OfType<Line>().ToArray();
        var levels=lines.Where(line=>line.X2==PlotWidth&&line.Y2==0).ToArray();
        var marker=lines.LastOrDefault(line=>line.Y2==PlotHeight+2&&line.X2==0);
        var ticks=new JsonArray();
        foreach(var label in plot.Children.OfType<TextBlock>().Where(text=>Canvas.GetTop(text)==PlotBottom+1))
            ticks.Add((JsonNode)new JsonObject{["Label"]=label.Text,["X"]=Canvas.GetLeft(label),["Width"]=label.DesiredSize.Width});
        double markerX=marker is null?double.NaN:Canvas.GetLeft(marker);
        return new JsonObject
        {
            ["CurrentTime"]=model.Time,["Progress"]=model.Progress,["MarkerX"]=double.IsFinite(markerX)?markerX:null,["PlotWidth"]=PlotWidth,
            ["GridLineCount"]=levels.Length,["GridSharesFrameBrush"]=levels.All(line=>ReferenceEquals(line.Stroke,surface.BorderBrush)),
            ["GridSharesFrameThickness"]=levels.All(line=>line.StrokeThickness==surface.BorderThickness.Left),
            ["GridColor"]=grid.Color.ToString(),["Ticks"]=ticks,
            ["ForecastEnd"]=model.ForecastEnd,
        };
    }
}
