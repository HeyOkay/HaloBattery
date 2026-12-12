using System.Runtime.InteropServices;
using System.Text;
using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using HarfBuzzSharp;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>HarfBuzz glyph placement with system script fallback; no framework text renderer.</summary>
internal static class NativeSurfaceText
{
    private sealed record Shaped(SKTextBlob Blob,float Width,ushort[] Glyphs,SKPoint[] Positions):IDisposable {public void Dispose()=>Blob.Dispose();}
    private readonly record struct Key(nint Typeface,float Size,string Text,bool StandardLigatures);
    // One independent native font-data copy per live face. The SKFont keeps a
    // native reference to the source face, so its pointer cannot be recycled
    // while it is a cache key; no disposed managed SKTypeface is captured.
    private sealed class FontContext:IDisposable
    {
        internal readonly Blob Data;
        internal readonly Face Face;
        internal readonly HarfBuzzSharp.Font Font;
        private readonly SKFont sourceLifetime;
        private NativeDirectWriteTextRasterizer.FontFace? directWrite;
        internal readonly int Bytes;
        private readonly string sourceSha;
        private readonly int sourceIndex;
        private readonly nint sourceHandle;
        internal long Used;
        internal unsafe FontContext(SKTypeface typeface)
        {
            using var stream=typeface.OpenStream(out int index)??throw new InvalidOperationException("Cannot open the native text typeface.");
            int length=stream.Length;
            if(length<=0||length>64*1024*1024)throw new InvalidOperationException("Text typeface exceeds the bounded font-data budget.");
            nint memory=stream.GetMemoryBase();
            if(memory!=0)Data=new Blob(memory,length,MemoryMode.Duplicate);
            else
            {
                var bytes=new byte[length];
                if(stream.Read(bytes,length)!=length)throw new InvalidOperationException("Truncated native text typeface.");
                fixed(byte* pointer=bytes)Data=new Blob((nint)pointer,length,MemoryMode.Duplicate);
            }
            try
            {
                sourceSha=Convert.ToHexString(SHA256.HashData(Data.AsSpan()));sourceIndex=index;sourceHandle=typeface.Handle;
                Face=new Face(Data,index);
                Font=new HarfBuzzSharp.Font(Face);
                Font.SetFunctionsOpenType();Font.SetScale(65536,65536);
                if(typeface.VariationDesignPositionCount>0)
                    Font.SetVariations(typeface.VariationDesignPosition.Select(axis=>new Variation{Tag=axis.Axis,Value=axis.Value}).ToArray());
                sourceLifetime=new SKFont(typeface,1);
                Bytes=length;
            }
            catch {Font?.Dispose();Face?.Dispose();Data.Dispose();throw;}
        }
        internal NativeDirectWriteTextRasterizer.FontFace DirectWrite(SKTypeface typeface)=>directWrite??=NativeDirectWriteTextRasterizer.CreateFace(typeface,sourceSha,sourceIndex);
        public void Dispose(){directWrite?.Dispose();NativeDirectWriteTextRasterizer.UnregisterSource(sourceHandle);Font.Dispose();Face.Dispose();Data.Dispose();sourceLifetime.Dispose();}
    }
    // Text blobs own their glyph/font data. This bounded cache is cleared when
    // the final transient surface closes, so idle does not retain menu payload.
    private static readonly Dictionary<Key,Shaped> cache=[];
    private static readonly Dictionary<nint,FontContext> fonts=[];
    private static long fontUse;
    [ThreadStatic] private static int physicalSupersampling;
    private static SKBitmap? scratch;
    private static SKCanvas? scratchCanvas;
    private sealed class PhysicalPass(int previous):IDisposable
    {public void Dispose()=>physicalSupersampling=previous;}
    internal static IDisposable BeginPhysicalPass(int supersampling)
    {
        if(supersampling is <1 or >4)throw new ArgumentOutOfRangeException(nameof(supersampling));
        int previous=physicalSupersampling;physicalSupersampling=supersampling;return new PhysicalPass(previous);
    }
    internal static double TotalShapeMilliseconds {get;private set;}
    internal static int CachedFontCount=>fonts.Count;
    internal static int CachedShapeCount=>cache.Count;
    internal static long CachedFontBytes=>fonts.Values.Sum(font=>(long)font.Bytes);
    internal static long PhysicalScratchBytes=>(scratch is null?0:(long)scratch.RowBytes*scratch.Height)+NativeDirectWriteTextRasterizer.ScratchBytes;
    internal static long FontContextCreationCount {get;private set;}
    private static void ClearShapes(){foreach(var value in cache.Values)value.Dispose();cache.Clear();}
    internal static void ClearCache()
    {
        ClearShapes();foreach(var value in fonts.Values)value.Dispose();fonts.Clear();
        NativeDirectWriteTextRasterizer.ClearCache();
        scratchCanvas?.Dispose();scratchCanvas=null;scratch?.Dispose();scratch=null;
    }
    private static FontContext Context(SKTypeface typeface)
    {
        if(fonts.TryGetValue(typeface.Handle,out var context)){context.Used=++fontUse;return context;}
        context=new(typeface){Used=++fontUse};
        while(fonts.Count>=8||fonts.Count>0&&CachedFontBytes+context.Bytes>96L*1024*1024)
        {
            nint key=fonts.MinBy(pair=>pair.Value.Used).Key;
            foreach(var shape in cache.Where(pair=>pair.Key.Typeface==key).ToArray()){shape.Value.Dispose();cache.Remove(shape.Key);}
            fonts[key].Dispose();fonts.Remove(key);
        }
        fonts.Add(typeface.Handle,context);FontContextCreationCount++;return context;
    }
    internal static float Measure(string text,SKTypeface typeface,float size,string? fallbackFamily=null,bool standardLigatures=false)=>ForRuns(text,typeface,(run,face)=>Shape(run,face,size,standardLigatures).Width,fallbackFamily);
    internal readonly record struct LineBox(float Height,float Baseline,float RawHeight,float RawBaseline);
    // Source policy: microsoft-ui-xaml CompositeFontFamily.cpp266-423 and
    // TextBlock.cpp1603-1615,2845-2858. TextBlock ceilings its desired size,
    // then adds the height adjustment to its rendering baseline. Tight is
    // cap-height to baseline, independent of the actual string's ink bounds.
    internal static LineBox FullLine(SKTypeface face,float size,float scale=1)=>LineMetrics(face,size,scale,false);
    internal static LineBox TightLine(SKTypeface face,float size,float scale=1)=>LineMetrics(face,size,scale,true);
    private static LineBox LineMetrics(SKTypeface face,float size,float scale,bool tight)
    {
        var metrics=NativeDirectWriteTextRasterizer.Metrics(Context(face).DirectWrite(face));
        return NominalLine(metrics,size,scale,tight);
    }
    internal static LineBox NominalLine(NativeDirectWriteTextRasterizer.FontMetrics metrics,float size,float scale,bool tight=false)
    {
        float factor=size/metrics.UnitsPerEm;
        float baseline=(tight?metrics.CapHeight:metrics.Ascent)*factor;
        float rawHeight=(tight?metrics.CapHeight:metrics.Ascent+metrics.Descent+metrics.LineGap)*factor;
        float height=LayoutCeiling(rawHeight,scale);
        return new(height,baseline+height-rawHeight,rawHeight,baseline);
    }
    internal static float DesiredWidth(string text,SKTypeface face,float size,float scale=1,string? fallbackFamily=null,bool standardLigatures=false)=>LayoutCeiling(Measure(text,face,size,fallbackFamily,standardLigatures),scale);
    internal static float LayoutRound(float value,float scale=1){scale=ValidScale(scale);return MathF.Floor(value*scale+.5f)/scale;}
    internal static float LayoutCeiling(float value,float scale=1){scale=ValidScale(scale);return MathF.Ceiling(value*scale)/scale;}
    private static float ValidScale(float scale)=>float.IsFinite(scale)&&scale is >=.5f and <=8?scale:1;
    internal static void RegisterSource(SKTypeface typeface,string path)=>NativeDirectWriteTextRasterizer.RegisterSource(typeface,path);
    internal static void Draw(SKCanvas canvas,string text,SKTypeface typeface,float size,float x,float baseline,SKColor color,string? fallbackFamily=null,bool standardLigatures=false)
    {
        ForRuns(text,typeface,(run,face)=>
        {
            var shaped=Shape(run,face,size,standardLigatures);
            var directWrite=Context(face).DirectWrite(face);
            NativeDirectWriteTextRasterizer.Draw(canvas,directWrite,shaped.Glyphs,shaped.Positions,size,x,baseline,color,Math.Max(1,physicalSupersampling));
            x+=shaped.Width;return shaped.Width;
        },fallbackFamily);
    }
    internal static void DrawPhysicalBitmap(SKCanvas canvas,SKBitmap bitmap,SKRect bounds,SKPaint paint)
    {
        if(physicalSupersampling>1)DrawPhysical(canvas,bounds,target=>target.DrawBitmap(bitmap,bounds,new SKSamplingOptions(SKFilterMode.Linear),paint));
        else canvas.DrawBitmap(bitmap,bounds,new SKSamplingOptions(SKFilterMode.Linear),paint);
    }
    private static void DrawPhysical(SKCanvas canvas,SKRect localBounds,Action<SKCanvas> render)
    {
        int factor=physicalSupersampling;
        var physical=canvas.TotalMatrix;
        physical.ScaleX/=factor;physical.SkewX/=factor;physical.TransX/=factor;
        physical.SkewY/=factor;physical.ScaleY/=factor;physical.TransY/=factor;
        var bounds=physical.MapRect(localBounds);bounds.Inflate(2,2);
        var clip=canvas.DeviceClipBounds;
        int left=Math.Max((int)MathF.Floor(bounds.Left),(int)MathF.Floor(clip.Left/(float)factor));
        int top=Math.Max((int)MathF.Floor(bounds.Top),(int)MathF.Floor(clip.Top/(float)factor));
        int right=Math.Min((int)MathF.Ceiling(bounds.Right),(int)MathF.Ceiling(clip.Right/(float)factor));
        int bottom=Math.Min((int)MathF.Ceiling(bounds.Bottom),(int)MathF.Ceiling(clip.Bottom/(float)factor));
        int width=right-left,height=bottom-top;
        if(width<=0||height<=0)return;
        if(width>4096||height>4096||(long)width*height>4_194_304)throw new InvalidOperationException("Physical text exceeds the bounded raster budget.");
        if(scratch is null||scratch.Width<width||scratch.Height<height)
        {
            int capacityWidth=Math.Max(width,scratch?.Width??0),capacityHeight=Math.Max(height,scratch?.Height??0);
            if((long)capacityWidth*capacityHeight>4_194_304){capacityWidth=width;capacityHeight=height;}
            scratchCanvas?.Dispose();scratch?.Dispose();
            scratch=new SKBitmap(new SKImageInfo(capacityWidth,capacityHeight,SKColorType.Bgra8888,SKAlphaType.Premul));scratchCanvas=new(scratch);
        }
        var target=scratchCanvas!;target.Clear(SKColors.Transparent);target.Save();
        physical.TransX-=left;physical.TransY-=top;target.SetMatrix(physical);render(target);target.Restore();target.Flush();
        // Every final physical pixel becomes a constant factor-by-factor block.
        // Exact BOX reduction recovers its premultiplied alpha/color verbatim.
        // The original canvas still owns clip, z-order and SaveLayer opacity.
        canvas.Save();canvas.ResetMatrix();
        canvas.DrawBitmap(scratch,new SKRect(0,0,width,height),new SKRect(left*factor,top*factor,right*factor,bottom*factor),new SKSamplingOptions(SKFilterMode.Nearest));
        canvas.Restore();
    }
    private static float ForRuns(string text,SKTypeface preferred,Func<string,SKTypeface,float> consume,string? fallbackFamily)
    {
        if(text.Length==0)return 0;
        // Keep complete shaping clusters on the preferred face where possible.
        // A whole-script fallback avoids splitting Arabic/Indic joining runs.
        if(Contains(preferred,text))return consume(text,preferred);
        using var requested=string.IsNullOrEmpty(fallbackFamily)?null:SKTypeface.FromFamilyName(fallbackFamily,preferred.FontStyle);
        float width=0;var run=new StringBuilder();SKTypeface current=preferred;SKTypeface? owned=null;
        var elements=StringInfo.GetTextElementEnumerator(text);
        while(elements.MoveNext())
        {
            string element=elements.GetTextElement();bool usePreferred=Contains(preferred,element);bool useRequested=!usePreferred&&requested is not null&&Contains(requested,element);
            if(usePreferred&&current==preferred||useRequested&&current==requested||!usePreferred&&!useRequested&&current!=preferred&&Contains(current,element)){run.Append(element);continue;}
            if(run.Length>0){width+=consume(run.ToString(),current);run.Clear();}
            owned?.Dispose();owned=null;current=preferred;
            if(useRequested)current=requested!;
            else if(!usePreferred){int missing=element.EnumerateRunes().First(rune=>!Contains(preferred,rune.ToString())).Value;owned=SKFontManager.Default.MatchCharacter(fallbackFamily??preferred.FamilyName,preferred.FontStyle,null,missing);current=owned??preferred;}
            run.Append(element);
        }
        if(run.Length>0)width+=consume(run.ToString(),current);owned?.Dispose();return width;
    }
    private static Shaped Shape(string text,SKTypeface typeface,float size,bool standardLigatures)
    {
        var key=new Key(typeface.Handle,size,text,standardLigatures);if(cache.TryGetValue(key,out var result))return result;
        long shapeStart=Stopwatch.GetTimestamp();
        try
        {
        var context=Context(typeface);
        using var buffer=new HarfBuzzSharp.Buffer();buffer.AddUtf16(text);buffer.GuessSegmentProperties();context.Font.Shape(buffer,[Feature.Parse(standardLigatures?"liga=1":"liga=0"),Feature.Parse(standardLigatures?"clig=1":"clig=0")]);
        var infos=buffer.GlyphInfos;var positions=buffer.GlyphPositions;var glyphs=new ushort[infos.Length];var points=new SKPoint[infos.Length];float advance=0,y=0,factor=size/65536f;
        for(int i=0;i<infos.Length;i++){glyphs[i]=(ushort)infos[i].Codepoint;points[i]=new(advance+positions[i].XOffset*factor,-y-positions[i].YOffset*factor);advance+=positions[i].XAdvance*factor;y+=positions[i].YAdvance*factor;}
        using var skFont=new SKFont(typeface,size){Hinting=SKFontHinting.None,Subpixel=true,LinearMetrics=true,Edging=SKFontEdging.Antialias};
        var blob=SKTextBlob.CreatePositioned(MemoryMarshal.AsBytes(glyphs.AsSpan()),SKTextEncoding.GlyphId,skFont,points)??throw new InvalidOperationException("Cannot shape text.");
        result=new(blob,Math.Abs(advance),glyphs,points);if(cache.Count>=256)ClearShapes();cache[key]=result;return result;
        }
        finally{TotalShapeMilliseconds+=Stopwatch.GetElapsedTime(shapeStart).TotalMilliseconds;}
    }
    private static bool Contains(SKTypeface face,string text){using var font=new SKFont(face);return font.ContainsGlyphs(text);}
    internal static unsafe Blob ReadTable(SKTypeface typeface,uint tag)
    {
        // HarfBuzz probes optional/absent tables while constructing its font.
        // An exception must never unwind through that unmanaged callback.
        try
        {
            if(typeface.GetTableSize(tag)==0||!typeface.TryGetTableData(tag,out byte[] bytes)||bytes.Length==0)return Blob.Empty;
            // Pinned HarfBuzzSharp14.4.0 Blob.FromStream creates a ReadOnly
            // blob over a managed array that stops being pinned on return.
            // Duplicate copies synchronously while this fixed scope is alive;
            // the returned blob owns native bytes for its complete lifetime.
            fixed(byte* pointer=bytes)return new Blob((nint)pointer,bytes.Length,MemoryMode.Duplicate);
        }
        catch(Exception){return Blob.Empty;}
    }
}
