using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>One read-only custom header hint, never a standard tooltip control.</summary>
internal sealed class NativeMenuHint : NativeSkiaSurface
{
    private readonly SKTypeface face=SKTypeface.FromFamilyName("Segoe UI Variable Small",SKFontStyle.Normal);
    private readonly List<string> lines=[];private readonly string? fallback;private readonly float layoutScale;private readonly NativeSurfaceText.LineBox line;private bool disposed;
    internal int Width {get;}internal int Height {get;}
    internal NativeMenuHint(Action<Action> post,string text,float scale,string? fallback,float maximumWidth=320):base(post)
    {
        this.fallback=fallback;layoutScale=scale;line=NativeSurfaceText.FullLine(face,11,scale);
        float maximum=Math.Max(1,Math.Min(320,maximumWidth)),available=Math.Max(1,maximum-16-2/scale);
        string current="";
        foreach(var word in text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate=current.Length==0?word:current+" "+word;if(NativeSurfaceText.DesiredWidth(candidate,face,11,scale,fallback,true)<=available){current=candidate;continue;}
            if(current.Length>0)lines.Add(current);current="";
            foreach(var rune in word.EnumerateRunes()){candidate=current+rune;if(current.Length>0&&NativeSurfaceText.DesiredWidth(candidate,face,11,scale,fallback,true)>available){lines.Add(current);current="";}current+=rune;}
        }
        if(current.Length>0||lines.Count==0)lines.Add(current);
        Width=(int)Math.Ceiling(Math.Min(maximum,lines.Select(value=>NativeSurfaceText.DesiredWidth(value,face,11,scale,fallback,true)).Max()+16+2/scale)*scale);
        Height=(int)Math.Ceiling((line.Height*lines.Count+10+2/scale)*scale);
    }
    protected override bool IsInputTransparent=>true;
    protected override float CornerRadiusDip=>4;
    protected override float BorderWidthDip=>1/Scale;
    protected override bool HasNativeShadow=>false;
    protected override bool HasDropShadow=>false;
    protected override bool HasSystemAcrylic=>false;
    protected override bool HasGrain=>false;
    protected override int OpenDurationMs=>120;
    protected override string MaterialKind=>"ToolTipBackgroundBrush canonical fallback; in-app Acrylic parity unresolved";
    protected override SKColor SurfaceFill=>NativeMenuVisualContract.HintFallback(Light);
    protected override NativeSurfaceFrame EvaluateMotion(bool entering,bool fadeOnly,double progress,double startOpacity,double startTranslation)
    {double t=Math.Clamp(progress,0,1),eased=t*t*(3-2*t);return new(entering?eased:startOpacity*(1-eased),0);}
    protected override void Draw(SKCanvas canvas,SKRect bounds,float scale)
    {
        float stroke=1/scale,left=8+stroke,top=5+stroke;
        canvas.Save();canvas.ClipRect(new(left,top,bounds.Right-left,bounds.Bottom-top));
        for(int i=0;i<lines.Count;i++)NativeSurfaceText.Draw(canvas,lines[i],face,11,NativeSurfaceText.LayoutRound(left,layoutScale),NativeSurfaceText.LayoutRound(NativeSurfaceText.LayoutRound(top+i*line.Height,layoutScale)+line.Baseline,layoutScale),NativeMenuVisualContract.Foreground(Light),fallback,true);canvas.Restore();
    }
    public override void Dispose(){if(disposed)return;disposed=true;base.Dispose();face.Dispose();}
}
