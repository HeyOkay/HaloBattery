using HaloBattery.Core.History;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>Software rendering of the frozen BatteryDayWindow visual contract.</summary>
internal sealed class NativeDayRenderer : IDisposable
{
    private readonly string fontDirectory;
    private SKTypeface? regular,medium,infoFace;
    private NativeDirectWriteTextRasterizer.FontMetrics? mediumMetrics;
    private string? requestedMetricFamily;
    internal string? MediumMetricFamily {get;private set;}
    private SKPath[] device=[];
    private string? deviceKey;
    private float scale=1;
    private (string Title,string Body,string? Family,float Scale,float Width)? infoKey;
    private List<string> infoTitle = [], infoBody = [];
    private string? fallbackFamily;
    private readonly SKPaint paint = new() { IsAntialias = true };
    internal NativeDayRenderer(string? fontDirectory = null) => this.fontDirectory = fontDirectory ?? Path.Combine(AppContext.BaseDirectory, "Assets", "DayFonts");
    internal bool FontsLoaded => regular is not null;
    internal float SummaryHeight { get; private set; } = 26;
    internal float LegendHeight { get; private set; } = 14;
    internal NativeDayLayout.Geometry Geometry {get;private set;}
    internal float Height => Geometry.Height;
    internal SKColor Foreground { get; private set; }
    internal SKColor Secondary { get; private set; }
    internal SKColor Battery { get; private set; }
    internal SKColor Charging { get; private set; }
    internal SKRect InfoBounds { get; private set; }
    internal SKRect InfoTarget {get;private set;}=NativeDayLayout.InfoTarget;
    internal NativeSurfaceText.LineBox MediumFullLine(float size)=>NativeSurfaceText.NominalLine(mediumMetrics!.Value,size,scale);
    internal NativeSurfaceText.LineBox MediumTightLine(float size)=>NativeSurfaceText.NominalLine(mediumMetrics!.Value,size,scale,true);
    internal SKRect NameBounds {get;private set;}
    internal SKRect TodayBounds {get;private set;}

    internal void Prepare(BatteryDayData data,float scale=1)
    {
        this.scale=scale;
        fallbackFamily = data.FontFamily is "Microsoft YaHei UI" or "Microsoft JhengHei UI" or "Yu Gothic UI" ? data.FontFamily : null;
        regular ??= SKTypeface.FromFile(Path.Combine(fontDirectory, "GoogleSans-400.ttf")) ?? throw new InvalidOperationException("Missing original Google Sans regular day font.");
        medium ??= SKTypeface.FromFile(Path.Combine(fontDirectory, "GoogleSans-500.ttf")) ?? throw new InvalidOperationException("Missing original Google Sans medium day font.");
        NativeSurfaceText.RegisterSource(regular,Path.Combine(fontDirectory,"GoogleSans-400.ttf"));
        NativeSurfaceText.RegisterSource(medium,Path.Combine(fontDirectory,"GoogleSans-500.ttf"));
        // Literal accepted composite: "...#Google Sans Medium, Segoe UI".
        // XAML resolves nominal line metrics independently from glyph mapping
        // (CompositeFontFamily::DetermineDefaultLineMetrics). Its medium alias
        // uses the Segoe UI normal fallback metrics, while rendered glyphs and
        // advances remain original Google500. Accepted01A UIA independently
        // pins Full13=22px, Tight36=32px and Tight18=16px at125%. Using the
        // glyph face's metrics here moves header/Today and changes tight boxes.
        string metricFamily=fallbackFamily??"Segoe UI";
        if(mediumMetrics is null||requestedMetricFamily!=metricFamily)
        {
            requestedMetricFamily=metricFamily;
            if(NativeDirectWriteTextRasterizer.TryNominalSystemMetrics(metricFamily,out var nominal))
            {mediumMetrics=nominal;MediumMetricFamily=metricFamily;}
            else
            {mediumMetrics=NativeDirectWriteTextRasterizer.NominalSystemMetrics("Segoe UI");MediumMetricFamily="Segoe UI";}
        }
        infoFace ??= SKTypeface.FromFamilyName("Segoe Fluent Icons");
        SummaryHeight=NativeDayLayout.SummaryHeight(MediumTightLine(36).Height);
        LegendHeight = data.Legend.Length > 0 ? NativeSurfaceText.FullLine(regular,11,scale).Height : 0;
        Geometry=NativeDayLayout.Arrange(SummaryHeight,LegendHeight,scale);
        var g=Geometry;
        float buttonSize=g.Round(28),negativeMargin=g.Round(-10);
        float buttonX=g.Left+g.Round(g.ContentWidth-g.Round(18)-5);
        float buttonY=g.Top+g.Round((g.HeaderHeight-negativeMargin-buttonSize)/2-5);
        InfoTarget=new(buttonX,buttonY,buttonX+buttonSize,buttonY+buttonSize);
        var titleLine=MediumFullLine(13);
        float nameLeft=g.Left+g.Round(26),nameTop=g.Top+g.Round((g.HeaderHeight-titleLine.Height)/2);
        float nameWidth=Math.Min(g.ContentWidth-g.Round(18)-g.Round(26),NativeSurfaceText.DesiredWidth(data.Name,medium,13,1,fallbackFamily));
        NameBounds=new(nameLeft,nameTop,nameLeft+nameWidth,nameTop+titleLine.Height);
        TodayBounds=new(g.Left,g.HeadingTop,g.Left+g.ContentWidth,g.HeadingTop+g.Round(18));
    }
    internal static SKFont Font(SKTypeface face, float size) => new(face, size)
    { Hinting = SKFontHinting.None, Edging = SKFontEdging.Antialias, Subpixel = true, LinearMetrics = true };

    internal void Draw(SKCanvas canvas, BatteryDayData data, float scale, SKColor accent, float infoOpacity)
    {
        Prepare(data,scale);
        Foreground = data.Light ? new(32, 32, 32) : new(243, 243, 243);
        Secondary = data.Light ? new(102, 102, 102) : new(183, 183, 183);
        SKColor background = data.Light ? new(248, 248, 248) : new(37, 37, 37);
        Battery = new(Blend(accent.Red, background.Red), Blend(accent.Green, background.Green), Blend(accent.Blue, background.Blue));
        Charging = data.Light ? new(88, 199, 109) : new(112, 207, 131);
        // Same immutable brush value as the accepted shell contour in BOTH
        // themes (ShellAnimatedSurface.UpdateTheme), never a lighter grid.
        var grid=NativeMenuVisualContract.Contour;
        var g=Geometry;float R(float value)=>g.Round(value);

        DrawPictogram(canvas, data, scale);
        Text(canvas,data.Name,NameBounds.Left,NameBounds.Top,13,true,Foreground,g.ContentWidth-R(18)-R(26));
        var infoLine=NativeSurfaceText.FullLine(infoFace!,16,scale);
        float infoCell=R(20),infoLeft=InfoTarget.Left+R((InfoTarget.Width-infoCell)/2),infoTop=InfoTarget.Top+R((InfoTarget.Height-infoCell)/2);
        Text(canvas,"\uE946",infoLeft+R((infoCell-NativeSurfaceText.DesiredWidth("\uE946",infoFace!,16,scale))/2),infoTop+R((infoCell-infoLine.Height)/2),16,false,Secondary,infoCell,infoFace);
        float summaryTop = g.SummaryTop;
        string number = NativeDayLayout.Number(data);
        float numberWidth = DesiredWidth(number,36,true), percentWidth = NativeDayLayout.HasPercent(data) ? DesiredWidth("%",18,true) : 0;
        float numberX = g.SummaryRight-R(numberWidth+(NativeDayLayout.HasPercent(data)?percentWidth+2:0));
        // Both copy lines use tight bounds; the numeric pair shares its bottom.
        TightText(canvas,data.Remaining,g.Left,summaryTop,13,false,Foreground,Math.Max(0,numberX-g.Left-R(14)));
        TightText(canvas,data.Status,g.Left,summaryTop+g.SummaryHeight,11,false,Secondary,Math.Max(0,numberX-g.Left-R(14)),bottom:true);
        TightText(canvas,number,numberX,summaryTop+g.SummaryHeight,36,true,Foreground,numberWidth+1,bottom:true);
        if(NativeDayLayout.HasPercent(data))TightText(canvas,"%",numberX+R(numberWidth+2),summaryTop+g.SummaryHeight,18,true,Foreground,percentWidth,bottom:true);
        Text(canvas,data.Today,g.Left,g.HeadingTop,13,true,Foreground,g.ContentWidth);

        canvas.Save();canvas.Translate(g.Left,g.PlotTop);
        foreach (int value in new[] { 100, 50, 0 })
        {
            float y = NativeDayLayout.PlotInsetBottom - value * NativeDayLayout.PlotHeight / 100;
            Line(canvas,new(0,y),new(NativeDayLayout.PlotWidth,y),grid,1);
            string label = value + "%";
            // Source Measure() occurs BEFORE Place() joins the label to its
            // XamlRoot. RootScale returns1 for that detached measurement;
            // Canvas coordinates retain fractions. Attached glyph raster still
            // uses the real monitor scale and final baselineY snapping.
            float measuredWidth=NativeSurfaceText.DesiredWidth(label,regular!,10,1,fallbackFamily);
            float measuredHeight=NativeSurfaceText.FullLine(regular!,10,1).Height;
            Text(canvas,label,311-measuredWidth/2,y-measuredHeight/2,10,false,Secondary,30);
        }
        DrawBars(canvas,data,Battery,Charging,paint);
        if (!NativeDayLayout.HasHistory(data))
        {
            var lines = Wrap(data.NoHistory, 13, false, NativeDayLayout.PlotWidth);
            float height=BlockHeight(lines,13,false),top=R(NativeDayLayout.PlotInsetTop+Math.Max(0,(75-height)/2));
            DrawLines(canvas,lines,0,top,13,false,Secondary,NativeDayLayout.PlotWidth,center:true);
        }
        var forecast = NativeDayLayout.Projection(data);
        if (forecast.Length > 0)
        {
            using var builder = new SKPathBuilder(); builder.MoveTo(forecast[0]); foreach (var point in forecast.Skip(1)) builder.LineTo(point); builder.Close();
            using var path = builder.Detach(); paint.Color = Battery.WithAlpha(61); canvas.DrawPath(path, paint);
            // XAML StrokeDashArray is expressed in multiples of stroke width.
            using var dash = SKPathEffect.CreateDash([3*1.3f,3*1.3f],0);
            paint.PathEffect = dash; Line(canvas, forecast[0], forecast[1], Battery.WithAlpha(179), 1.3f); paint.PathEffect = null;
        }
        float marker = (float)(NativeDayLayout.Progress(data) * NativeDayLayout.PlotWidth);
        // Literal source Canvas.SetLeft(progress*294), not a layout-quantized
        // marker. At125%,progress1/3 is x147.5physical including plotLeft25.
        Line(canvas,new(marker,7),new(marker,84),Foreground.WithAlpha(166),1);
        foreach (var tick in NativeDayLayout.Ticks(data))
            Text(canvas,tick.Label,NativeDayLayout.TickLeft(tick.Position,DesiredWidth(tick.Label,10,false),scale),R(85),10,false,Secondary,294);
        canvas.Restore();
        float legendX=g.Left,legendTop=g.LegendTop;
        for (int i = 0; i < Math.Min(3, data.Legend.Length); i++)
        {
            paint.Color = (i == 1 ? Charging : Battery).WithAlpha(i == 2 ? (byte)77 : (byte)255);
            float dot=R(7);canvas.DrawOval(new SKRect(legendX,legendTop+R((LegendHeight-dot)/2),legendX+dot,legendTop+R((LegendHeight-dot)/2)+dot),paint);
            Text(canvas,data.Legend[i],legendX+R(dot+5),legendTop,11,false,Secondary,float.PositiveInfinity);
            legendX+=R(dot+5+DesiredWidth(data.Legend[i],11,false))+16;
            legendX=g.Left+R(legendX-g.Left);
        }
        if (infoOpacity > 0) DrawInfo(canvas, data, infoOpacity);
    }

    private void DrawInfo(SKCanvas canvas, BatteryDayData data, float opacity)
    {
        // Anchored left of the information target, wholly contained in the card.
        // The pointer can never be covered by the explanatory surface.
        var g=Geometry;float R(float value)=>g.Round(value);
        float width=R(248),right=Math.Max(12,NativeDayLayout.Width-g.Round(1)-InfoTarget.Left+6),top=InfoTarget.Top;
        float left=NativeDayLayout.Width-g.Round(1)-R(right)-width,padding=9;
        float border=R(1),contentWidth=width-2*border-2*padding;
        var key=(data.InfoTitle,data.InfoBody,fallbackFamily,scale,contentWidth);
        if (infoKey != key)
        {
            infoKey = key;
            infoTitle=Wrap(data.InfoTitle,12,true,contentWidth);
            infoBody=Wrap(data.InfoBody,11.5f,false,contentWidth);
        }
        var title = infoTitle; var body = infoBody;
        float titleHeight=BlockHeight(title,12,true),bodyHeight=BlockHeight(body,11.5f,false);
        float height=Math.Min(Height-top-12,R(2*border+14+titleHeight+4+bodyHeight));
        InfoBounds = new(left, top, left + width, top + height);
        using var fadePaint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255)) };
        canvas.SaveLayer(fadePaint);
        paint.Color = data.Light ? new(249, 249, 249) : new(43, 43, 43); canvas.DrawRoundRect(InfoBounds, 4, 4, paint);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=border;paint.Color=data.Light?new(0,0,0,15):new(0,0,0,51);
        var outline=InfoBounds;outline.Inflate(-border/2,-border/2);canvas.DrawRoundRect(outline,4-border/2,4-border/2,paint);paint.Style=SKPaintStyle.Fill;
        canvas.ClipRect(new(left+border,top+border,left+width-border,top+height-border));
        float y=top+border+R(6);
        DrawLines(canvas,title,left+border+R(padding),y,12,true,Foreground,contentWidth);
        y+=titleHeight+R(4);
        DrawLines(canvas,body,left+border+R(padding),y,11.5f,false,Foreground,contentWidth);
        canvas.Restore();
    }
    private static byte Blend(byte accent, byte surface) => (byte)Math.Round(accent * .44 + surface * .56);
    internal static void DrawBars(SKCanvas canvas,BatteryDayData data,SKColor battery,SKColor charging,SKPaint paint)
    {
        // Keep the48-bin geometry continuous through the final AA raster. A
        // separately snapped x/width produces alternating hard gaps at125/150%
        // and snapping y/height turns small real level changes into plateaus.
        // This is the requested graph-quality improvement over XAML's layout
        // snapping, not smoothing/interpolation of the underlying history.
        paint.IsAntialias=true;paint.Style=SKPaintStyle.Fill;
        foreach(var bar in NativeDayLayout.Bars(data))
        {
            paint.Color=(bar.Charging?charging:battery).WithAlpha((byte)Math.Round(255*bar.Opacity));
            var bounds=bar.Bounds;
            canvas.DrawRoundRect(bounds,bounds.Width/2,bounds.Width/2,paint);
        }
    }
    private void Line(SKCanvas canvas, SKPoint start, SKPoint end, SKColor color, float thickness)
    {
        paint.Color = color; paint.Style = SKPaintStyle.Stroke; paint.StrokeWidth = thickness;
        canvas.DrawLine(start, end, paint); paint.Style = SKPaintStyle.Fill;
    }
    private void DrawPictogram(SKCanvas canvas, BatteryDayData data, float scale)
    {
        string glyph=DeviceKind(data.Kind);
        if(deviceKey!=glyph)
        {
            foreach(var path in device)path.Dispose();
            device=NativeDayLucide.Paths(glyph);deviceKey=glyph;
        }
        var g=Geometry;float size=g.Round(18),top=g.Top+g.Round((g.HeaderHeight-size)/2);
        canvas.Save();canvas.Translate(g.Left,top);canvas.Scale(size/24);
        paint.Color=Foreground;paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.5f;
        paint.StrokeCap=SKStrokeCap.Round;paint.StrokeJoin=SKStrokeJoin.Round;
        foreach(var path in device)canvas.DrawPath(path,paint);
        paint.Style=SKPaintStyle.Fill;paint.StrokeCap=SKStrokeCap.Butt;paint.StrokeJoin=SKStrokeJoin.Miter;
        canvas.Restore();
    }
    internal static string DeviceKind(string kind) => kind switch
    {
        "mouse" => "mouse", "keyboard" => "keyboard", "headset" => "headphones", "microphone" => "mic", "speaker" => "speaker", "webcam" => "webcam",
        "health" => "heart-pulse", "smart_home" => "house", "watch" => "watch", "phone" => "smartphone", "display" => "tv-minimal", "tracker" => "radar",
        "gamepad" or "dualshock" or "dualsense" => "gamepad-2", _ => "bluetooth"
    };
    private float Width(string text, float size, bool weight) => NativeSurfaceText.Measure(text, weight ? medium! : regular!, size, fallbackFamily);
    private float LineHeight(float size)=>NativeSurfaceText.FullLine(regular!,size,scale).Height;
    private float DesiredWidth(string text,float size,bool weight)=>NativeSurfaceText.DesiredWidth(text,weight?medium!:regular!,size,scale,fallbackFamily);
    private NativeSurfaceText.LineBox LineMetrics(float size,bool weight)=>weight?MediumFullLine(size):NativeSurfaceText.FullLine(regular!,size,scale);
    private float BlockHeight(List<string> lines,float size,bool weight)=>NativeSurfaceText.LayoutCeiling(lines.Count*LineMetrics(size,weight).RawHeight,scale);
    private void DrawLines(SKCanvas canvas,List<string> lines,float left,float top,float size,bool weight,SKColor color,float width,bool center=false)
    {
        var face=weight?medium!:regular!;var metric=LineMetrics(size,weight);
        float baseline=top+metric.RawBaseline+BlockHeight(lines,size,weight)-lines.Count*metric.RawHeight;
        foreach(string line in lines)
        {
            NativeSurfaceText.Draw(canvas,line,face,size,left+(center?(width-Width(line,size,weight))/2:0),baseline,color,fallbackFamily);
            baseline+=metric.RawHeight;
        }
    }
    private void Text(SKCanvas canvas, string text, float x, float top, float size, bool weight, SKColor color, float maxWidth, SKTypeface? custom = null)
    {
        if (maxWidth <= 0 || text.Length == 0) return;
        var face = custom ?? (weight ? medium! : regular!);
        string fitted = Fit(text, face, size, maxWidth);
        var metric=custom is null?LineMetrics(size,weight):NativeSurfaceText.FullLine(custom,size,scale);
        NativeSurfaceText.Draw(canvas,fitted,face,size,x,top+metric.Baseline,color,fallbackFamily);
    }
    private void TightText(SKCanvas canvas, string text, float x, float edge, float size, bool weight, SKColor color, float maxWidth, bool bottom = false)
    {
        var face = weight ? medium! : regular!;
        var line=weight?MediumTightLine(size):NativeSurfaceText.TightLine(regular!,size,scale);
        NativeSurfaceText.Draw(canvas,Fit(text,face,size,maxWidth),face,size,x,edge+(bottom?line.Baseline-line.Height:line.Baseline),color,fallbackFamily);
    }
    private string Fit(string text, SKTypeface face, float size, float width)
    {
        if (width <= 0) return "";
        if (NativeSurfaceText.Measure(text, face, size, fallbackFamily) <= width) return text;
        const string ellipsis = "\u2026";
        if (NativeSurfaceText.Measure(ellipsis, face, size, fallbackFamily) > width) return "";
        var elements = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        int lo = 0, hi = elements.Length;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; int end = mid == elements.Length ? text.Length : elements[mid]; if (NativeSurfaceText.Measure(text[..end] + ellipsis, face, size, fallbackFamily) <= width) lo = mid; else hi = mid - 1; }
        return text[..(lo == elements.Length ? text.Length : elements[lo])] + ellipsis;
    }
    private List<string> Wrap(string text,float size,bool weight,float width)=>NativeDayLayout.WrapLines(text,width,line=>Width(line,size,weight));
    internal void ReleaseTransientAssets()
    {
        foreach(var path in device)path.Dispose();device=[];deviceKey=null;regular?.Dispose();regular=null;medium?.Dispose();medium=null;mediumMetrics=null;requestedMetricFamily=null;MediumMetricFamily=null;infoFace?.Dispose();infoFace=null;
        infoKey = null; infoTitle.Clear(); infoBody.Clear();
    }
    public void Dispose() { ReleaseTransientAssets();paint.Dispose(); }
}
