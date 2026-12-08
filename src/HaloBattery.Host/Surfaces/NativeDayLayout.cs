using HaloBattery.Core.History;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

// Literal DIP geometry of the accepted BatteryDayWindow. No history or ETA
// semantics live here; DayModelBuilder remains the one presentation authority.
internal static class NativeDayLayout
{
    internal const float Width = 360, Left = 20, Top = 18, PlotWidth = 294, PlotHeight = 75;
    internal const float PlotInsetTop = 9, PlotInsetBottom = 84, AxisSize = 10;
    internal const int HoverDelayMs = 150, FadeInMs = 250, FadeOutMs = 200;
    internal static float InfoEasing(double progress)
    {
        // Literal source Composition cubic(.33,0,.67,1), including its x
        // inversion. SmoothStep(progress) alone assumes controls1/3 and2/3.
        double x=Math.Clamp(progress,0,1),t=x;
        for(int i=0;i<5;i++)t-=((.99*t+.03*t*t-.02*t*t*t)-x)/(.99+.06*t-.06*t*t);
        return (float)(t*t*(3-2*t));
    }
    internal static readonly SKRect InfoTarget = new(317, 15, 345, 43);
    internal static float SummaryHeight(float tightNumberHeight) => Math.Max(26, tightNumberHeight);
    internal static float HeadingTop(float summaryHeight) => Top + 22 + 11 + summaryHeight + 11;
    internal static float PlotTop(float summaryHeight) => HeadingTop(summaryHeight) + 18 + 5;
    internal static float LegendTop(float summaryHeight) => PlotTop(summaryHeight) + 102 + 6;
    internal static float Height(float summaryHeight, float legendHeight) => LegendTop(summaryHeight) + legendHeight + 12;
    // FrameworkElement rounds total margins per axis, explicit sizes and child
    // visual offsets; TextBlock separately ceilings its measured desired size.
    internal readonly record struct Geometry(float Scale,float Left,float Top,float ContentWidth,float HeaderHeight,
        float SummaryTop,float SummaryRight,float SummaryHeight,float HeadingTop,float PlotTop,float LegendTop,float Height)
    {
        internal float Round(float value)=>NativeSurfaceText.LayoutRound(value,Scale);
    }
    internal static Geometry Arrange(float summaryHeight,float legendHeight,float scale)
    {
        float R(float value)=>NativeSurfaceText.LayoutRound(value,scale);
        float border=R(1),left=border+R(19),top=border+R(17),header=R(22),summary=R(Math.Max(26,summaryHeight));
        float heading=top+header+R(22)+summary,plot=heading+R(18)+R(5),legend=plot+R(102)+R(6);
        float height=2*border+R(28)+header+R(22)+summary+R(18)+R(5)+R(102)+R(6)+legendHeight;
        float content=Width-2*border-R(38);
        return new(scale,left,top,content,header,top+header+R(11),left+content-R(38),summary,heading,plot,legend,height);
    }
    internal static double Progress(BatteryDayData data) => double.IsFinite(data.Progress) ? Math.Clamp(data.Progress, 0, 1) : 0;
    internal static string Number(BatteryDayData data) => data.Level is >= 0 and <= 100
        ? (data.Approximate ? "~" : "") + data.Level.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "?";
    internal static bool HasPercent(BatteryDayData data) => data.Level is >= 0 and <= 100;

    internal readonly record struct Bar(SKRect Bounds, bool Charging, float Opacity);
    internal static Bar[] Bars(BatteryDayData data)
    {
        var result = new List<Bar>(48);
        double progress = Progress(data);
        for (int i = 0; i < Math.Min(48, data.Bins.Length); i++)
        {
            var bin = data.Bins[i];
            if (bin is null || bin.Forecast || bin.Level is not double level || !double.IsFinite(level) || level is < 0 or > 100) continue;
            double x = i * PlotWidth / 48d + .8;
            double width = Math.Min(PlotWidth / 48d - 1.6, PlotWidth * progress - x);
            if (width <= 0) continue;
            float height = (float)(level * PlotHeight / 100);
            result.Add(new(new((float)x, PlotInsetBottom - height, (float)(x + width), PlotInsetBottom), bin.Charging, bin.Approximate ? .65f : 1));
        }
        return result.ToArray();
    }

    internal static bool HasHistory(BatteryDayData data) => data.Bins.Take(48).Any(bin => bin is { Forecast: false, Level: double level } && double.IsFinite(level) && level is >= 0 and <= 100);
    internal static SKPoint[] Projection(BatteryDayData data)
    {
        double progress = Progress(data);
        if (!HasHistory(data) || data.Level is not (>= 0 and <= 100) || data.ForecastEnd is not double end || !double.IsFinite(end) || end <= progress || end > 1 ||
            data.ForecastEndLevel is not double level || !double.IsFinite(level) || level is < 0 or > 100) return [];
        float x1 = (float)(PlotWidth * progress), x2 = (float)(PlotWidth * end);
        return [new(x1, PlotInsetBottom - data.Level.Value * PlotHeight / 100), new(x2, PlotInsetBottom - (float)level * PlotHeight / 100),
            new(x2, PlotInsetBottom), new(x1, PlotInsetBottom)];
    }
    internal static float TickLeft(double position, float width, float scale)
    {
        scale = float.IsFinite(scale) && scale is >= .5f and <= 8 ? scale : 1;
        float maximum = Math.Max(0, MathF.Floor((PlotWidth - width) * scale) / scale);
        return Math.Clamp(MathF.Round(((float)position * PlotWidth - width / 2) * scale) / scale, 0, maximum);
    }
    internal static DayAxisTick[] Ticks(BatteryDayData data) => (data.TimeTicks.Length > 0 ? data.TimeTicks :
        [new(0, "00"), new(.25, "06"), new(.5, "12"), new(.75, "18"), new(1, "24")])
        .Take(12).Where(t => double.IsFinite(t.Position) && t.Position is >= 0 and <= 1 && !string.IsNullOrEmpty(t.Label)).ToArray();

    // Preserve Text property whitespace and explicit paragraph breaks. Wrapping
    // at a long token uses complete graphemes, never cuts a surrogate/combining
    // sequence. Full locale-specific XAML line-breaking remains separately
    // audited; this routine does not claim to implement all of Unicode UAX14.
    internal static List<string> WrapLines(string text,float width,Func<string,float> measure)
    {
        var lines=new List<string>();
        foreach(string paragraph in text.Replace("\r\n","\n",StringComparison.Ordinal).Replace('\r','\n').Split('\n'))
        {
            if(paragraph.Length==0){lines.Add("");continue;}
            string line="";
            foreach(System.Text.RegularExpressions.Match token in System.Text.RegularExpressions.Regex.Matches(paragraph,@"[ \t]+|[^ \t]+"))
            {
                string word=token.Value,next=line+word;
                if(measure(next)<=width){line=next;continue;}
                if(line.Length>0){lines.Add(line.TrimEnd(' ','\t'));line="";}
                if(word.All(ch=>ch is ' ' or '\t'))continue;
                var iterator=System.Globalization.StringInfo.GetTextElementEnumerator(word);
                while(iterator.MoveNext())
                {
                    string element=iterator.GetTextElement();
                    if(line.Length>0&&measure(line+element)>width){lines.Add(line);line=element;}
                    else line+=element;
                }
            }
            lines.Add(line);
        }
        return lines;
    }

    // Same taskbar-edge rule as BatteryDayPlacement, with the caller's12DIP gap.
    internal static (int X, int Y) Place(int centerX, int centerY, int width, int height, int left, int top, int right, int bottom,
        int taskbarLeft, int taskbarTop, int taskbarRight, int taskbarBottom, float scale)
    {
        if (right <= left || bottom <= top || width < 0 || height < 0) throw new ArgumentException("Invalid popup working area or size");
        long gap = (long)Math.Round(12 * (float.IsFinite(scale) && scale is >= .5f and <= 8 ? scale : 1));
        long x = (long)centerX - width / 2, y = (long)centerY - height - gap;
        if (taskbarRight > taskbarLeft && taskbarBottom > taskbarTop)
        {
            if ((long)taskbarRight - taskbarLeft > (long)taskbarBottom - taskbarTop)
                y = taskbarTop > top ? taskbarTop - height - gap : taskbarBottom + gap;
            else { y = (long)centerY - height / 2; x = taskbarLeft > left ? taskbarLeft - width - gap : taskbarRight + gap; }
        }
        x = (long)right - left < width + 2 * gap ? left : Math.Clamp(x, left + gap, right - width - gap);
        y = (long)bottom - top < height ? top : Math.Clamp(y, top, (long)bottom - height);
        return ((int)x, (int)y);
    }
}
