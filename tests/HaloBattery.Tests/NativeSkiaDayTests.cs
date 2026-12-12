using System.Runtime.CompilerServices;
using HaloBattery.Core.History;
using HaloBattery.Host.Surfaces;
using SkiaSharp;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class NativeSkiaDayTests
{
    private static BatteryDayData Model(int? level = 52) => new("test", "Test mouse", "mouse", level, false,
        "About 9 hours remaining", "On battery", "Today", "12:00", ["Battery level", "Charging", "Estimate"],
        "Battery history", "This graph shows the last day.\n\nEstimates assume continuous use.", "No history yet", false,
        Enumerable.Range(0, 48).Select(i => new DayBin(i < 24 ? 75 - i : null, Observed: i < 24)).ToArray(), .5);

    [Theory]
    [InlineData(null, false, "?", false)]
    [InlineData(-1, false, "?", false)]
    [InlineData(101, false, "?", false)]
    [InlineData(0, false, "0", true)]
    [InlineData(100, false, "100", true)]
    [InlineData(52, true, "~52", true)]
    public void SummarySeparatesOnePercentFromNumber(int? value, bool approximate, string expected, bool percent)
    {
        var data = Model(value) with { Approximate = approximate };
        Assert.Equal(expected, NativeDayLayout.Number(data));
        Assert.Equal(percent, NativeDayLayout.HasPercent(data));
        Assert.DoesNotContain("%", NativeDayLayout.Number(data));
    }
    [Fact]
    public void BarsNeverCrossMarkerAndForecastBinsAreNeverHistory()
    {
        var bins = Enumerable.Range(0, 48).Select(i => new DayBin(100, Forecast: i >= 24)).ToArray();
        var data = Model() with { Bins = bins, Progress = .451 };
        var bars = NativeDayLayout.Bars(data);
        Assert.NotEmpty(bars);
        Assert.All(bars, b => { Assert.True(b.Bounds.Right <= NativeDayLayout.PlotWidth * .451 + .0001); Assert.True(b.Bounds.Width > 0); });
        Assert.Equal(22, bars.Length);
        Assert.Equal(0, bars[0].Bounds.Top + 0 - NativeDayLayout.PlotInsetTop);
    }
    [Fact]
    public void InvalidBinsAreRejectedWithoutLosingZeroAndHundred()
    {
        var data = Model() with { Bins = [new(0), new(100), new(-1), new(101), new(double.NaN), new(double.PositiveInfinity), new(null), new(80, Forecast: true)], Progress = 1 };
        var bars = NativeDayLayout.Bars(data);
        Assert.Equal(2, bars.Length);
        Assert.Equal(0, bars[0].Bounds.Height);
        Assert.Equal(75, bars[1].Bounds.Height);
    }
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void BarPitchAndIntegratedGapStayUniformAcrossPhysicalPixelPhases(float scale)
    {
        var data=Model() with {Bins=Enumerable.Range(0,48).Select(_=>new DayBin(50)).ToArray(),Progress=1};
        var bars=NativeDayLayout.Bars(data);
        using var bitmap=RenderBars(data,scale);
        WriteBarEvidence(bitmap,scale,"equal-48",new{Levels=new[]{50d},Count=48,PitchDip=6.125,WidthDip=4.525,GapDip=1.6});
        float expectedWidth=(294f/48-1.6f)*scale,expectedPitch=294f/48*scale;
        int y=(int)(65*scale);
        for(int i=1;i<bars.Length-1;i++)
        {
            var bounds=bars[i].Bounds;
            Assert.Equal(expectedPitch,(bounds.Left-bars[i-1].Bounds.Left)*scale,.0001f);
            Assert.Equal(1.6f*scale,(bounds.Left-bars[i-1].Bounds.Right)*scale,.0001f);
            double centre=(bounds.Left+bounds.Right)*scale/2;
            double cellLeft=centre-expectedPitch/2,cellRight=centre+expectedPitch/2;
            double coverage=0,moment=0;
            for(int x=0;x<bitmap.Width;x++)
            {
                if(x+.5<cellLeft||x+.5>=cellRight)continue;
                double alpha=bitmap.GetPixel(x,y).Alpha/255d;
                coverage+=alpha;moment+=alpha*(x+.5);
            }
            // Quantised A8 /4x-box coverage may vary by a fraction of a
            // supersample; integer-snapped width/positions fail these bounds.
            Assert.InRange(coverage,expectedWidth-.12,expectedWidth+.12);
            Assert.InRange(moment/coverage,centre-.10,centre+.10);
            Assert.InRange(expectedPitch-coverage,1.6*scale-.12,1.6*scale+.12);
        }
    }
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void FractionalLevelChangesRemainContinuousAcrossSuccessiveRenderedStates(float scale)
    {
        double? firstArea=null,previousArea=null;float? previousTop=null;
        // A real0.2% change is less than one physical pixel at every tested
        // scale. It must change AA coverage, not wait for an integer-height step.
        double expectedAreaStep=(294d/48-1.6)*scale*(.2*75/100)*scale;
        double physicalWidth=(294d/48-1.6)*scale;
        // A translated rounded cap changes its sampling phase. Two independent
        // half-supersample edge phases span one4x scanline, width/4 pixel-squared.
        // Both A8 stages (high raster and BOX result) can additionally round the
        // changing cap+fringe support by one alpha unit between two states.
        // Compare cumulative area, not each tiny step against an unjustified
        // fixed area epsilon: analytic area is linear, sampled cap area is not.
        double capPixels=(Math.Ceiling(physicalWidth)+2)*(Math.Ceiling(physicalWidth/2)+2);
        double areaBudget=physicalWidth/4+2*capPixels/255;
        using var stateEvidence=CreateBarStateEvidence(scale);
        List<double>? evidenceAreas=stateEvidence is null?null:[];
        for(int step=0;step<9;step++)
        {
            double level=70+step*.2;
            var data=Model() with {Bins=[new DayBin(level)],Progress=1};
            var bar=Assert.Single(NativeDayLayout.Bars(data));
            Assert.Equal((float)(level*.75),bar.Bounds.Height,.00001f);
            Assert.Equal(84,bar.Bounds.Bottom);
            using var bitmap=RenderBars(data,scale);
            double area=0;
            for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++)area+=bitmap.GetPixel(x,y).Alpha/255d;
            if(stateEvidence is not null)
            {
                AddBarStateEvidence(stateEvidence,bitmap,scale,step);
                evidenceAreas!.Add(area);
            }
            if(previousArea is double prior)
            {
                Assert.Equal(.15f,(previousTop!.Value-bar.Bounds.Top),.00001f);
                Assert.True(area>prior,"A fractional real level change must not render an identical snapped bar.");
                double expected=step*expectedAreaStep;
                Assert.InRange(area-firstArea!.Value,expected-areaBudget,expected+areaBudget);
            }
            firstArea??=area;previousArea=area;previousTop=bar.Bounds.Top;
        }
        if(stateEvidence is not null)WriteBarEvidence(stateEvidence,scale,"nine-states",new
        {Levels=Enumerable.Range(0,9).Select(i=>70+i*.2).ToArray(),Areas=evidenceAreas,ExpectedAreaStep=expectedAreaStep,AreaBudget=areaBudget,
            CellWidth=BarStateCellWidth(scale),SourceCropTop=BarStateCropTop(scale),Order="Left-to-right successive test states; no history interpolation"});
    }
    private static string? BarEvidenceDirectory()
    {
        string? root=Environment.GetEnvironmentVariable("HALOBATTERY_TEXT_EVIDENCE_ROOT");
        if(string.IsNullOrEmpty(root))return null;
        root=Path.GetFullPath(root);
        if(!root.StartsWith("D:\\",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Bar evidence must be on D:.");
        return Path.Combine(root,"fractional-bars");
    }
    private static int BarStateCellWidth(float scale)=>(int)Math.Ceiling(7.325*scale)+4;
    private static int BarStateCropTop(float scale)=>(int)Math.Floor((84-71.6*.75-2)*scale);
    private static SKBitmap? CreateBarStateEvidence(float scale)
    {
        if(BarEvidenceDirectory() is null)return null;
        var bitmap=new SKBitmap(BarStateCellWidth(scale)*9,(int)Math.Ceiling(86*scale)-BarStateCropTop(scale));
        using var canvas=new SKCanvas(bitmap);canvas.Clear(new SKColor(32,32,32));return bitmap;
    }
    private static void AddBarStateEvidence(SKBitmap sheet,SKBitmap state,float scale,int step)
    {
        int width=BarStateCellWidth(scale)-4,top=BarStateCropTop(scale),height=sheet.Height;
        using var image=SKImage.FromBitmap(state);using var canvas=new SKCanvas(sheet);
        canvas.DrawImage(image,new SKRect(0,top,width,top+height),new SKRect(step*BarStateCellWidth(scale)+2,0,step*BarStateCellWidth(scale)+2+width,height),new SKSamplingOptions(SKFilterMode.Nearest));
    }
    private static void WriteBarEvidence(SKBitmap bitmap,float scale,string name,object measurements)
    {
        string? root=BarEvidenceDirectory();if(root is null)return;
        Directory.CreateDirectory(root);
        string stem=Path.Combine(root,name+"-"+(scale*100).ToString("0",System.Globalization.CultureInfo.InvariantCulture));
        using var display=new SKBitmap(bitmap.Width,bitmap.Height);
        using(var canvas=new SKCanvas(display))
        {canvas.Clear(new SKColor(32,32,32));using var image=SKImage.FromBitmap(bitmap);canvas.DrawImage(image,0,0,new SKSamplingOptions(SKFilterMode.Nearest));}
        using var physical=SKImage.FromBitmap(display);
        using(var png=physical.Encode(SKEncodedImageFormat.Png,100))File.WriteAllBytes(stem+"-1x.png",png.ToArray());
        using var enlarged=new SKBitmap(bitmap.Width*4,bitmap.Height*4);
        using(var canvas=new SKCanvas(enlarged))canvas.DrawImage(physical,new SKRect(0,0,enlarged.Width,enlarged.Height),new SKSamplingOptions(SKFilterMode.Nearest));
        using(var image=SKImage.FromBitmap(enlarged))using(var png=image.Encode(SKEncodedImageFormat.Png,100))File.WriteAllBytes(stem+"-4x.png",png.ToArray());
        File.WriteAllText(stem+".json",System.Text.Json.JsonSerializer.Serialize(new
        {Scale=scale,Width=bitmap.Width,Height=bitmap.Height,Foreground="#FFFFFF",Background="#202020",PhysicalRaster="Existing4x AA geometry then BOX to1x",Enlargement="Nearest4x exact pixel replication; no rerender",Measurements=measurements},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
    }
    private static SKBitmap RenderBars(BatteryDayData data,float scale)
    {
        int width=(int)Math.Ceiling(294*scale),height=(int)Math.Ceiling(90*scale);
        using var high=SKSurface.Create(new SKImageInfo(width*4,height*4,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var low=SKSurface.Create(new SKImageInfo(width,height,SKColorType.Bgra8888,SKAlphaType.Premul));
        high.Canvas.Clear(SKColors.Transparent);high.Canvas.Scale(scale*4);
        using var paint=new SKPaint();
        NativeDayRenderer.DrawBars(high.Canvas,data,SKColors.White,SKColors.White,paint);
        NativeSurfaceRaster.DownsampleBox(high,low,4);
        using var image=low.Snapshot();return SKBitmap.FromImage(image);
    }
    [Fact]
    public void ProjectionIsOneContinuousAreaWithValidBoundedEndpoints()
    {
        var data = Model() with { ForecastEnd = .8, ForecastEndLevel = 0 };
        var area = NativeDayLayout.Projection(data);
        Assert.Equal(4, area.Length);
        Assert.Equal(147, area[0].X);
        Assert.Equal(235.2f, area[1].X, .001f);
        Assert.Equal(84, area[1].Y);
        Assert.Equal(84, area[2].Y);
        Assert.Empty(NativeDayLayout.Projection(data with { ForecastEnd = .4 }));
        Assert.Empty(NativeDayLayout.Projection(data with { ForecastEnd = double.NaN }));
        Assert.Empty(NativeDayLayout.Projection(data with { ForecastEndLevel = -1 }));
        Assert.Empty(NativeDayLayout.Projection(data with { Bins = [] }));
    }
    [Theory]
    [InlineData(1)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2)]
    public void RollingAxisLabelsStayInsidePlotAtEveryDpi(float scale)
    {
        Assert.Equal(0, NativeDayLayout.TickLeft(0, 24, scale));
        float right = NativeDayLayout.TickLeft(1, 24, scale);
        Assert.True(right >= 0 && right + 24 <= 294);
        Assert.Equal(MathF.Round(right * scale), right * scale, .001f);
        var data = Model() with { TimeTicks = [new(0, "06:00"), new(.25, "12:00"), new(double.NaN, "bad"), new(2, "bad")] };
        Assert.Equal(2, NativeDayLayout.Ticks(data).Length);
    }
    [Fact]
    public void BottomTaskbarGapIsTwelveDipAt125Percent()
    {
        var pos = NativeDayLayout.Place(1850, 1050, 450, 300, 0, 0, 1920, 1020, 0, 1020, 1920, 1080, 1.25f);
        Assert.Equal(705, pos.Y);
        Assert.Equal(1455, pos.X);
    }
    [Fact]
    public void NegativeMonitorAndOversizeRemainInWorkingArea()
    {
        var pos = NativeDayLayout.Place(-1900, 500, 450, 300, -1920, 0, 0, 1080, -1960, 0, -1920, 1080, 1);
        Assert.Equal(-1908, pos.X);
        Assert.Equal(350, pos.Y);
        Assert.Equal((-1920, 0), NativeDayLayout.Place(-1900, 500, 5000, 2000, -1920, 0, 0, 1080, 0, 0, 0, 0, 1));
    }
    [Theory]
    [InlineData("headset", "headphones")]
    [InlineData("phone", "smartphone")]
    [InlineData("dualshock", "gamepad-2")]
    [InlineData("unknown", "bluetooth")]
    public void CardUsesAcceptedDevicePictogram(string kind, string glyph) => Assert.Equal(glyph, NativeDayRenderer.DeviceKind(kind));

    [Theory]
    [InlineData(1f,36f)]
    [InlineData(1.25f,36f)]
    [InlineData(1.5f,18f)]
    public void TightLineUsesOriginalFontCapHeightRatherThanChangingInkBounds(float scale,float size)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string path=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts","GoogleSans-500.ttf");
            using var face=SKTypeface.FromFile(path);NativeSurfaceText.RegisterSource(face,path);
            var tight=NativeSurfaceText.TightLine(face,size,scale);
            // Pinned original OS/2 capHeight716 / unitsPerEm1000.
            Assert.Equal(.716f*size,tight.RawHeight,.0001f);
            Assert.Equal(tight.RawHeight,tight.RawBaseline);
            Assert.Equal(MathF.Ceiling(.716f*size*scale)/scale,tight.Height,.0001f);
            Assert.Equal(tight.Height,tight.Baseline,.0001f);
            using var font=NativeDayRenderer.Font(face,size);font.MeasureText("gj",out var descenders);font.MeasureText("72",out var digits);
            Assert.NotEqual(descenders.Bottom,digits.Bottom);
            // Both strings still use this same baseline, never their ink bottom.
            Assert.Equal(tight,NativeSurfaceText.TightLine(face,size,scale));
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void FullLineIncludesSourceTextBlockHeightCeilingInItsBaseline(float scale)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string path=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts","GoogleSans-400.ttf");
            using var face=SKTypeface.FromFile(path);NativeSurfaceText.RegisterSource(face,path);
            var full=NativeSurfaceText.FullLine(face,13,scale);
            Assert.Equal(13*1.252f,full.RawHeight,.0001f);
            Assert.Equal(13*.966f,full.RawBaseline,.0001f);
            Assert.Equal(full.RawBaseline+full.Height-full.RawHeight,full.Baseline,.0001f);
            float measured=NativeSurfaceText.Measure("02:39",face,10);
            Assert.Equal(MathF.Ceiling(measured*scale)/scale,NativeSurfaceText.DesiredWidth("02:39",face,10,scale));
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Theory]
    [InlineData(9f,156f)]
    [InlineData(46.5f,202f)]
    [InlineData(84f,249f)]
    public void DetachedAxisMeasureAndAttachedGlyphBaselineMatchAccepted125PercentPositions(float axisY,float expectedBaseline)
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string path=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts","GoogleSans-400.ttf");
            using var face=SKTypeface.FromFile(path);NativeSurfaceText.RegisterSource(face,path);
            var detached=NativeSurfaceText.FullLine(face,10,1);
            var attached=NativeSurfaceText.FullLine(face,10,1.25f);
            Assert.Equal(13,detached.Height);Assert.Equal(12.8f,attached.Height);
            // TextBlock measured before Place/parenting has RootScale1. The
            // final Draw still uses monitorDPI; no per-label pixel offsets.
            float baseline=MathF.Floor((112+axisY-detached.Height/2+attached.Baseline)*1.25f+.5f);
            Assert.Equal(expectedBaseline,baseline);
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void CurrentTimeMarkerKeepsItsFractionalPhysicalCenterAt125Percent()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string fonts=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts");
            using var renderer=new NativeDayRenderer(fonts);var data=Model() with{Progress=1d/3};renderer.Prepare(data,1.25f);
            using var bitmap=new SKBitmap(450,309);using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);canvas.Scale(1.25f);
            renderer.Draw(canvas,data,1.25f,new(96,180,240),0);
            // Accepted sourcecentroid147.5. An extra DIPround moves it148 and
            // incorrectly splits fullopacity between columns147 and148.
            Assert.True(bitmap.GetPixel(147,160).Alpha>bitmap.GetPixel(148,160).Alpha);
            Assert.True(bitmap.GetPixel(147,160).Alpha>bitmap.GetPixel(146,160).Alpha);
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void AcceptedUiaMediumCompositeMetricsPlaceHeaderAndTodayWithoutStringOffsets()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            string fonts=Path.Combine(RepositoryRoot(),"ui","HaloBattery.Settings","Assets","OriginalDayFonts");
            using var renderer=new NativeDayRenderer(fonts);renderer.Prepare(Model(72) with{Name="Demo mouse"},1.25f);
            var full=renderer.MediumFullLine(13);
            // Actual accepted01A UIA, sourceVisibleRect1978,1056,450,309:
            // name58,25,100,22; Today25,111,400,23, numericheight32,pct16.
            Assert.Equal(58,renderer.NameBounds.Left*1.25f,.0001f);
            Assert.Equal(25,renderer.NameBounds.Top*1.25f,.0001f);
            Assert.Equal(100,renderer.NameBounds.Width*1.25f,.0001f);
            Assert.Equal(22,renderer.NameBounds.Height*1.25f,.0001f);
            Assert.Equal(25,renderer.TodayBounds.Left*1.25f,.0001f);
            Assert.Equal(111,renderer.TodayBounds.Top*1.25f,.0001f);
            Assert.Equal(400,renderer.TodayBounds.Width*1.25f,.0001f);
            Assert.Equal(23,renderer.TodayBounds.Height*1.25f,.0001f);
            Assert.Equal(43,NativeSurfaceText.LayoutRound(renderer.NameBounds.Top+full.Baseline,1.25f)*1.25f);
            Assert.Equal(129,NativeSurfaceText.LayoutRound(renderer.TodayBounds.Top+full.Baseline,1.25f)*1.25f);
            Assert.Equal(32,renderer.MediumTightLine(36).Height*1.25f);
            Assert.Equal(16,renderer.MediumTightLine(18).Height*1.25f);
            Assert.Equal(247.2f,renderer.Height,.0001f);
            // Metrics-onlyfallback never creates another HarfBuzzfont copy.
            Assert.Equal(2,NativeSurfaceText.CachedFontCount);
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void NominalMetricQueryReleasesItsFaceAndRetainsNoGlyphData()
    {
        NativeSurfaceText.ClearCache();
        try
        {
            var metrics=NativeDirectWriteTextRasterizer.NominalSystemMetrics("Segoe UI");
            Assert.Equal(2048,metrics.UnitsPerEm);
            Assert.Equal(2210,metrics.Ascent);
            Assert.Equal(514,metrics.Descent);
            Assert.Equal(1434,metrics.CapHeight);
            Assert.Equal(0,NativeDirectWriteTextRasterizer.LiveFaceCount);
            Assert.Equal(0,NativeSurfaceText.CachedFontCount);
            Assert.Equal(0,NativeSurfaceText.CachedFontBytes);
            Assert.False(NativeDirectWriteTextRasterizer.TryNominalSystemMetrics("HaloBattery.Test.Missing.Nominal.Family.9d193b0",out var missing));
            Assert.Equal(0,missing.UnitsPerEm);
        }
        finally{NativeSurfaceText.ClearCache();}
    }
    [Fact]
    public void OriginalRoundedComponentsReconstructAccepted125PercentCardHeight()
    {
        // Accepted01A trace: visible450x309, actual360x247.2 DIP. This
        // checks source component layout, rather than a self-rendered PNG.
        var geometry=NativeDayLayout.Arrange(26.4f,14.4f,1.25f);
        Assert.Equal(247.2f,geometry.Height,.0001f);
        Assert.Equal(20,geometry.Left);
        Assert.Equal(17.6f,geometry.Top,.0001f);
        Assert.Equal(26.4f,geometry.SummaryHeight);
        Assert.Equal(320,geometry.ContentWidth);
        Assert.Equal(301.6f,geometry.SummaryRight,.0001f);
        Assert.Equal(88.8f,geometry.HeadingTop,.0001f);
    }
    [Theory]
    [InlineData("mouse")]
    [InlineData("keyboard")]
    [InlineData("gamepad-2")]
    [InlineData("bluetooth")]
    public void ReviewedCardPathsRenderDirectlyWithoutIntegerRasterIntermediate(string glyph)
    {
        var paths=NativeDayLucide.Paths(glyph);
        try
        {
            Assert.NotEmpty(paths);
            using var bitmap=new SKBitmap(30,30);using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);canvas.Scale(18.4f/24);
            using var ink=new SKPaint{Color=SKColors.White,Style=SKPaintStyle.Stroke,StrokeWidth=1.5f,StrokeCap=SKStrokeCap.Round,StrokeJoin=SKStrokeJoin.Round,IsAntialias=true};
            foreach(var path in paths)canvas.DrawPath(path,ink);
            Assert.Contains(bitmap.Pixels,pixel=>pixel.Alpha>0&&pixel.Alpha<255);
        }
        finally{foreach(var path in paths)path.Dispose();}
    }
    [Fact]
    public void WrapRetainsExplicitWhitespaceParagraphsAndCompleteGraphemes()
    {
        Assert.Equal(new[]{"A  B","","C"},NativeDayLayout.WrapLines("A  B\r\n\rC",20,text=>text.Length));
        Assert.Equal(new[]{"ab","cd"},NativeDayLayout.WrapLines("ab cd",3,text=>text.Length));
        Assert.Equal(new[]{"你好","世界"},NativeDayLayout.WrapLines("你好世界",2,text=>text.Length));
        string cluster="e\u0301";
        Assert.Equal(new[]{cluster,cluster},NativeDayLayout.WrapLines(cluster+cluster,1,text=>System.Globalization.StringInfo.ParseCombiningCharacters(text).Length));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(.25)]
    [InlineData(.5)]
    [InlineData(.75)]
    [InlineData(1)]
    public void InfoFadeEvaluatesTheOriginalCubicIncludingItsTimeCoordinate(double progress)
    {
        double low=0,high=1;
        for(int i=0;i<48;i++)
        {
            double t=(low+high)/2,one=1-t,x=3*one*one*t*.33+3*one*t*t*.67+t*t*t;
            if(x<progress)low=t;else high=t;
        }
        double parameter=(low+high)/2;
        double expected=3*(1-parameter)*parameter*parameter+parameter*parameter*parameter;
        Assert.Equal((float)expected,NativeDayLayout.InfoEasing(progress),.000001f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoftwareFrameContainsGridMarkerAndContainedTooltip(bool light)
    {
        var data = Model() with { Light = light, ForecastEnd = .8, ForecastEndLevel = 0 };
        string fonts = Path.Combine(RepositoryRoot(), "ui", "HaloBattery.Settings", "Assets", "OriginalDayFonts");
        using var renderer = new NativeDayRenderer(fonts); renderer.Prepare(data);
        using var bitmap = new SKBitmap(360, (int)Math.Ceiling(renderer.Height));
        using var canvas = new SKCanvas(bitmap); canvas.Clear(SKColors.Transparent);
        renderer.Draw(canvas, data, 1, new(96, 180, 240), 0);
        int plotY = (int)NativeDayLayout.PlotTop(renderer.SummaryHeight);
        Assert.True(bitmap.GetPixel(20 + 147, plotY + 45).Alpha > 0);
        Assert.True(bitmap.GetPixel(20 + 200, plotY + 84).Alpha > 0);
        canvas.Clear(SKColors.Transparent); renderer.Draw(canvas, data, 1, new(96, 180, 240), 1);
        Assert.True(renderer.InfoBounds.Left >= 12 && renderer.InfoBounds.Right < NativeDayLayout.InfoTarget.Left);
        Assert.True(renderer.InfoBounds.Bottom <= renderer.Height - 12);
        Assert.True(bitmap.GetPixel(70, 20).Alpha > 0);
        NativeSurfaceText.ClearCache();
    }
    private static string RepositoryRoot([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
