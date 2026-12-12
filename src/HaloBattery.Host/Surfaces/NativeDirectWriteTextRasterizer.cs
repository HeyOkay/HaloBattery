using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SkiaSharp;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace HaloBattery.Host.Surfaces;

// ABI source: installed Windows SDK10.0.26100.0, um/dwrite.h:
// IDWriteFactory4717-4830 (system collection3,file7,face9), FontCollection1459
// (family4/find5), FontList1502+FontFamily1548 (matching font7), Font1610
// (face13), FontFace1047 (glyph indices11,tables12/13), GlyphRun3038-3086,
// GlyphRunAnalysis4646-4683 (bounds3,alpha4). dwrite_1.h Factory1 adds slots24-25;
// dwrite_2.h Factory2:857-984 adds26-30; analysis30 explicitly selects grayscale.
// FontFace2:673-759 adds recommendation34 (IID d8b768ff-64bc-4e66-982b-ec8e87f693f7).
// dwrite.h RenderingParams1007-1042 getters3-7; Factory CreateRenderingParams10;
// dwrite_1.h RenderingParams1:1410 getter8; outline threshold ANTIALIASED=0:516.
// dwrite_3.h FontFace5:2692-2739 (axes53/54,resource56), FontResource2744-2911
// (CreateFontFace13) preserves the source variable-font axis coordinates.
// No RCW, projection, GDI text, GPU device or COM reflection is involved.
internal static unsafe class NativeDirectWriteTextRasterizer
{
    private static readonly Guid Factory2Id=new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    private static readonly Guid Face5Id=new("98eff3a5-b667-479a-b145-e2fa5b9fdc29");
    private static readonly Guid Face2Id=new("d8b768ff-64bc-4e66-982b-ec8e87f693f7");
    private static readonly Guid RenderingParams1Id=new("94413cf4-a6fc-4248-8b50-6674348fcad3");
    private static readonly Dictionary<nint,string> sources=[];
    private static readonly HashSet<FontFace> live=[];
    private static nint factory,collection,renderingParams;
    private static float gamma,enhancedContrast,clearTypeLevel;
    private static float? grayscaleContrast;
    private static int pixelGeometry,parameterRenderingMode;
    private static byte[] alpha=[];
    private static SKBitmap? mask;
    internal static long ScratchBytes=>alpha.LongLength+(mask is null?0:(long)mask.RowBytes*mask.Height)+NativeDirectWriteAlphaCorrection.CacheBytes;
    [ThreadStatic] private static int evidenceRenderingMode,evidenceGridFit;
    private sealed class GridFitEvidence(int rendering,int grid):IDisposable
    {public void Dispose(){evidenceRenderingMode=rendering;evidenceGridFit=grid;}}
    internal static IDisposable UseGridFitForEvidence(int mode)
    {
        if(mode is not (1 or 2))throw new ArgumentOutOfRangeException(nameof(mode));
        return UseFixedModesForEvidence(mode==1?4:5,mode);
    }
    internal static IDisposable UseFixedModesForEvidence(int renderingMode,int gridFitMode)
    {
        if(renderingMode is not (4 or 5)||gridFitMode is not (1 or 2))throw new ArgumentOutOfRangeException(nameof(renderingMode));
        var prior=new GridFitEvidence(evidenceRenderingMode,evidenceGridFit);evidenceRenderingMode=renderingMode;evidenceGridFit=gridFitMode;return prior;
    }
    internal static int LiveFaceCount=>live.Count;
    internal static bool HasRenderingParameters=>renderingParams!=0;
    internal static string Engine=>"DirectWrite2-Auto-Grayscale-1x1";
    internal const int RenderingMode=0,MeasuringMode=0,GridFitMode=0,AntialiasMode=1,TextureType=0;
    internal readonly record struct Recommendation(int Rendering,int GridFit,float Size,Matrix Transform,string Requested,
        int RecommendedRendering,int RecommendedGridFit,string? RasterFallback);
    [StructLayout(LayoutKind.Sequential)] internal struct Matrix {internal float M11,M12,M21,M22,Dx,Dy;}
    [StructLayout(LayoutKind.Sequential)] internal struct Offset {internal float Advance,Ascender;}
    [StructLayout(LayoutKind.Sequential)] internal struct Axis {internal uint Tag;internal float Value;}
    [StructLayout(LayoutKind.Sequential)] internal struct GlyphRun
    {
        internal nint Face;internal float EmSize;internal uint Count;
        internal ushort* Indices;internal float* Advances;internal Offset* Offsets;
        internal int Sideways;internal uint BidiLevel;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect {internal int Left,Top,Right,Bottom;}
    // dwrite.h DWRITE_FONT_METRICS and IDWriteFontFace::GetMetrics(slot8).
    [StructLayout(LayoutKind.Sequential)] internal struct FontMetrics
    {
        internal ushort UnitsPerEm,Ascent,Descent;internal short LineGap;
        internal ushort CapHeight,XHeight;internal short UnderlinePosition;
        internal ushort UnderlineThickness;internal short StrikePosition;internal ushort StrikeThickness;
    }
    internal static FontMetrics Metrics(FontFace face)=>Metrics(face.Handle);
    private static FontMetrics Metrics(nint handle)
    {
        FontMetrics result=default;
        ((delegate* unmanaged[Stdcall]<nint,FontMetrics*,void>)Slot(handle,8))(handle,&result);
        if(result.UnitsPerEm==0)throw new InvalidOperationException("Invalid DirectWrite font metrics.");
        return result;
    }
    // Nominal composite-family line metrics are not shaped/rendered glyphs.
    // Query only the existing DirectWrite system face, copy20bytes and release
    // it; no HarfBuzz data/blob/font context is needed for this layout fallback.
    internal static FontMetrics NominalSystemMetrics(string family)
    {
        EnsureFactory();nint face=CreateSystemFace(family,400,5,0);
        try{return Metrics(face);}finally{Release(face);}
    }
    internal static bool TryNominalSystemMetrics(string family,out FontMetrics metrics)
    {
        EnsureFactory();nint face=0;metrics=default;
        try
        {
            face=CreateSystemFace(family,400,5,0,allowMissing:true);
            if(face==0)return false;
            metrics=Metrics(face);return true;
        }
        // Same opt-out as XAML LookupNominalFontFace, never request a font
        // download. dwrite_3.h defines DWRITE_E_REMOTEFONT=0x8898500D.
        catch(COMException error) when(error.ErrorCode==unchecked((int)0x8898500D)){return false;}
        finally{Release(face);}
    }
    private static nint CreateSystemFace(string family,int weight,int stretch,int style,bool allowMissing=false)
    {
        if(collection==0){nint system=0;Check(((delegate* unmanaged[Stdcall]<nint,nint*,int,int>)Slot(factory,3))(factory,&system,0));collection=system;}
        uint index=0;int exists=0;
        fixed(char* name=family)Check(((delegate* unmanaged[Stdcall]<nint,char*,uint*,int*,int>)Slot(collection,5))(collection,name,&index,&exists));
        if(exists==0)
        {
            if(allowMissing)return 0;
            throw new InvalidOperationException("DirectWrite cannot resolve the source text family: "+family);
        }
        nint fontFamily=0,font=0,face=0;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Slot(collection,4))(collection,index,&fontFamily));
            Check(((delegate* unmanaged[Stdcall]<nint,int,int,int,nint*,int>)Slot(fontFamily,7))(fontFamily,weight,stretch,style,&font));
            Check(((delegate* unmanaged[Stdcall]<nint,nint*,int>)Slot(font,13))(font,&face));
            return face;
        }
        finally{Release(font);Release(fontFamily);}
    }

    internal sealed class FontFace:IDisposable
    {
        internal nint Handle;
        internal nint Recommended;
        internal readonly string Source;
        internal readonly bool GlyphIdentityVerified;
        internal readonly string SourceSha;
        internal readonly Axis[] Axes;
        internal readonly bool ThinFont;
        internal readonly List<Recommendation> Recommendations=[];
        internal FontFace(nint handle,string source,string sourceSha,Axis[] axes,string family)
        {Recommended=Query(handle,Face2Id);Handle=handle;Source=source;SourceSha=sourceSha;Axes=axes;ThinFont=NativeDirectWriteAlphaCorrection.IsThinFamily(family);GlyphIdentityVerified=true;live.Add(this);}
        public void Dispose(){if(Handle==0)return;Release(Recommended);Recommended=0;Release(Handle);Handle=0;live.Remove(this);}
    }
    internal static void RegisterSource(SKTypeface typeface,string path)
    {
        path=Path.GetFullPath(path);
        if(sources.TryGetValue(typeface.Handle,out var registered)&&StringComparer.OrdinalIgnoreCase.Equals(registered,path))return;
        if(!File.Exists(path))throw new FileNotFoundException("Missing original text typeface.",path);
        sources[typeface.Handle]=path;
    }
    internal static void UnregisterSource(nint handle)=>sources.Remove(handle);
    private static nint Slot(nint pointer,int index)=>((nint*)(*(nint*)pointer))[index];
    private static void Check(int result)=>Marshal.ThrowExceptionForHR(result);
    private static void Release(nint pointer){if(pointer!=0)((delegate* unmanaged[Stdcall]<nint,uint>)Slot(pointer,2))(pointer);}
    private static nint Query(nint pointer,Guid id)
    {
        nint result=0;
        Check(((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)Slot(pointer,0))(pointer,&id,&result));
        return result;
    }
    private static nint OptionalQuery(nint pointer,Guid id)
    {
        nint result=0;int error=((delegate* unmanaged[Stdcall]<nint,Guid*,nint*,int>)Slot(pointer,0))(pointer,&id,&result);
        if(error==unchecked((int)0x80004002))return 0;Check(error);return result;
    }
    private static void EnsureFactory()
    {
        if(factory!=0)return;Guid id=Factory2Id;nint result=0;
        Check(DWriteCreateFactory(0,&id,&result));factory=result;
    }
    private static void EnsureRenderingParameters()
    {
        EnsureFactory();if(renderingParams!=0)return;nint value=0;
        Check(((delegate* unmanaged[Stdcall]<nint,nint*,int>)Slot(factory,10))(factory,&value));renderingParams=value;
        gamma=((delegate* unmanaged[Stdcall]<nint,float>)Slot(value,3))(value);
        enhancedContrast=((delegate* unmanaged[Stdcall]<nint,float>)Slot(value,4))(value);
        clearTypeLevel=((delegate* unmanaged[Stdcall]<nint,float>)Slot(value,5))(value);
        pixelGeometry=((delegate* unmanaged[Stdcall]<nint,int>)Slot(value,6))(value);
        parameterRenderingMode=((delegate* unmanaged[Stdcall]<nint,int>)Slot(value,7))(value);
        nint extended=OptionalQuery(value,RenderingParams1Id);
        try{grayscaleContrast=extended==0?null:((delegate* unmanaged[Stdcall]<nint,float>)Slot(extended,8))(extended);}
        finally{Release(extended);}
    }
    private static Recommendation Resolve(FontFace face,float size,Matrix transform)
    {
        EnsureRenderingParameters();int mode=0,grid=0;string requested="Auto";
        if(evidenceRenderingMode!=0){mode=evidenceRenderingMode;grid=evidenceGridFit;requested="EvidenceFixed";}
        else
        {
            // The matrix already contains final physical DPI. Passing96 here
            // avoids scaling a125/150% run for a second time.
            Check(((delegate* unmanaged[Stdcall]<nint,float,float,float,Matrix*,int,int,int,nint,int*,int*,int>)Slot(face.Recommended,34))
                (face.Recommended,size,96,96,&transform,0,0,MeasuringMode,renderingParams,&mode,&grid));
        }
        int recommendedMode=mode,recommendedGrid=grid;string? fallback=null;
        if(mode==6)
        {
            // dwrite.h DWRITE_RENDERING_MODE_OUTLINE is a legitimate large-em
            // recommendation, but dwrite_2.h Factory2::CreateGlyphRunAnalysis
            // explicitly forbids OUTLINE. This CPU Alpha8 backend needs a mask,
            // so use the documented large-size, both-axis AA raster mode5,
            // without grid fitting (outline semantics). Keep the original
            // recommendation visible: this is an explicit backend fallback,
            // not a claim that DirectWrite recommended NaturalSymmetric.
            mode=5;grid=1;fallback="OUTLINE6 requires vector geometry; Alpha8 backend uses NaturalSymmetric5/Disabled1";
        }
        if(mode is <1 or >5||grid is not (1 or 2))throw new InvalidOperationException($"DirectWrite Auto returned unsupported raster/grid-fit modes {recommendedMode}/{recommendedGrid}.");
        var recommendation=new Recommendation(mode,grid,size,transform,requested,recommendedMode,recommendedGrid,fallback);
        int existing=-1;
        for(int i=0;i<face.Recommendations.Count;i++)
        {
            var item=face.Recommendations[i];
            if(item.Size==size&&item.Transform.M11==transform.M11&&item.Transform.M12==transform.M12&&item.Transform.M21==transform.M21&&item.Transform.M22==transform.M22&&item.Requested==requested){existing=i;break;}
        }
        if(existing>=0)face.Recommendations[existing]=recommendation;
        else{if(face.Recommendations.Count>=16)face.Recommendations.RemoveAt(0);face.Recommendations.Add(recommendation);}
        return recommendation;
    }
    internal static FontFace CreateFace(SKTypeface typeface,string sourceSha,int sourceIndex)
    {
        EnsureFactory();nint face=0;string provenance;
        try
        {
            if(sources.TryGetValue(typeface.Handle,out string? path))
            {
                if(!StringComparer.Ordinal.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),sourceSha))
                    throw new InvalidOperationException("Registered DirectWrite asset bytes differ from the source typeface.");
                nint file=0;
                fixed(char* filename=path)Check(((delegate* unmanaged[Stdcall]<nint,char*,nint,nint*,int>)Slot(factory,7))(factory,filename,0,&file));
                try
                {
                    int supported=0;uint fileType=0,faceType=0,count=0;
                    Check(((delegate* unmanaged[Stdcall]<nint,int*,uint*,uint*,uint*,int>)Slot(file,5))(file,&supported,&fileType,&faceType,&count));
                    if(supported==0||count!=1)throw new InvalidOperationException("Original day font is not a single supported face.");
                    Check(((delegate* unmanaged[Stdcall]<nint,uint,uint,nint*,uint,uint,nint*,int>)Slot(factory,9))(factory,faceType,1,&file,0,0,&face));
                }
                finally {Release(file);}
                provenance=path;
            }
            else
            {
                string family=typeface.FamilyName;
                int style=typeface.FontSlant switch {SKFontStyleSlant.Italic=>2,SKFontStyleSlant.Oblique=>1,_=>0};
                face=CreateSystemFace(family,typeface.FontWeight,typeface.FontWidth,style);
                provenance="SystemFontCollection:"+family;
            }
            // Algorithmic bold/oblique would silently change the approved face.
            if(((delegate* unmanaged[Stdcall]<nint,uint>)Slot(face,6))(face)!=0)
                throw new InvalidOperationException("DirectWrite selected unverified font simulations.");
            if(typeface.VariationDesignPositionCount>0)ApplySourceAxes(ref face,typeface);
            uint faceIndex=((delegate* unmanaged[Stdcall]<nint,uint>)Slot(face,5))(face);
            if(faceIndex!=(uint)(sourceIndex&0xffff))throw new InvalidOperationException("DirectWrite collection face index differs from the source typeface.");
            VerifyIdentity(face,typeface);
            var axes=typeface.VariationDesignPositionCount>0?typeface.VariationDesignPosition.Select(axis=>new Axis{Tag=BinaryPrimitives.ReverseEndianness((uint)axis.Axis),Value=axis.Value}).ToArray():[];
            var result=new FontFace(face,provenance,sourceSha,axes,typeface.FamilyName);face=0;return result;
        }
        finally {Release(face);}
    }
    private static void ApplySourceAxes(ref nint face,SKTypeface typeface)
    {
        nint extended=Query(face,Face5Id),resource=0,replacement=0;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint,nint*,int>)Slot(extended,56))(extended,&resource));
            var axes=typeface.VariationDesignPosition.Select(axis=>new Axis{Tag=BinaryPrimitives.ReverseEndianness((uint)axis.Axis),Value=axis.Value}).ToArray();
            fixed(Axis* values=axes)
                Check(((delegate* unmanaged[Stdcall]<nint,uint,Axis*,uint,nint*,int>)Slot(resource,13))(resource,0,values,(uint)axes.Length,&replacement));
            uint count=((delegate* unmanaged[Stdcall]<nint,uint>)Slot(replacement,53))(replacement);
            if(count>64)throw new InvalidOperationException("Unbounded DirectWrite font axes.");
            var actual=new Axis[count];
            fixed(Axis* values=actual)Check(((delegate* unmanaged[Stdcall]<nint,Axis*,uint,int>)Slot(replacement,54))(replacement,values,count));
            foreach(var expected in axes)
                if(!actual.Any(axis=>axis.Tag==expected.Tag&&Math.Abs(axis.Value-expected.Value)<.01f))
                    throw new InvalidOperationException("DirectWrite variable-font axes differ from the source typeface.");
            Release(face);face=replacement;replacement=0;
        }
        finally {Release(replacement);Release(resource);Release(extended);}
    }
    internal static void VerifyIdentity(nint face,SKTypeface typeface)
    {
        // Compare the actual cmap bytes, not a family-name guess. This also
        // rejects a different collection face before consuming HarfBuzz IDs.
        foreach(uint tag in new[]{0x636d6170u,0x68656164u,0x6e616d65u}) // cmap,head,name
        {
            byte[] expected=typeface.GetTableData(tag);nint data=0,context=0;uint size=0;int exists=0;
            Check(((delegate* unmanaged[Stdcall]<nint,uint,nint*,uint*,nint*,int*,int>)Slot(face,12))(face,BinaryPrimitives.ReverseEndianness(tag),&data,&size,&context,&exists));
            try
            {
                if(exists==0||size!=expected.Length||!new ReadOnlySpan<byte>((void*)data,(int)size).SequenceEqual(expected))
                    throw new InvalidOperationException("DirectWrite and Skia source-table identity differs.");
            }
            finally {if(context!=0)((delegate* unmanaged[Stdcall]<nint,nint,void>)Slot(face,13))(face,context);}
        }
        uint[] probes=[0x41,0x4d,0x6f,0x30,0x32,0x72,0x0416,0x4e2d,0xe946];var glyphs=new ushort[probes.Length];
        fixed(uint* characters=probes)fixed(ushort* indices=glyphs)
            Check(((delegate* unmanaged[Stdcall]<nint,uint*,uint,ushort*,int>)Slot(face,11))(face,characters,(uint)probes.Length,indices));
        using var font=new SKFont(typeface);
        for(int i=0;i<probes.Length;i++)
        {
            string value=char.ConvertFromUtf32((int)probes[i]);var source=font.GetGlyphs(value);
            if(source.Length!=1||source[0]!=glyphs[i])throw new InvalidOperationException("DirectWrite and Skia glyph indices differ.");
        }
    }
    internal static void Draw(SKCanvas canvas,FontFace face,ushort[] glyphs,SKPoint[] positions,float size,float x,float baseline,SKColor color,int supersampling=1)
    {
        if(supersampling is <1 or >4)throw new ArgumentOutOfRangeException(nameof(supersampling));
        if(glyphs.Length==0)return;
        if(glyphs.Length!=positions.Length)throw new ArgumentException("Inconsistent shaped glyph run.");
        var offsets=new Offset[glyphs.Length];var advances=new float[glyphs.Length];
        for(int i=0;i<offsets.Length;i++)offsets[i]=new(){Advance=positions[i].X,Ascender=-positions[i].Y};
        var source=canvas.TotalMatrix;
        source.ScaleX/=supersampling;source.SkewX/=supersampling;source.TransX/=supersampling;
        source.SkewY/=supersampling;source.ScaleY/=supersampling;source.TransY/=supersampling;
        // Put the baseline translation into the same local-to-physical matrix
        // as the glyph offsets. A zero analysis origin avoids mixing DIP and
        // device translations and preserves fractional DPI/baseline phases.
        var transform=new Matrix{M11=source.ScaleX,M12=source.SkewY,M21=source.SkewX,M22=source.ScaleY,
            Dx=source.TransX+source.ScaleX*x+source.SkewX*baseline,Dy=source.TransY+source.SkewY*x+source.ScaleY*baseline};
        transform.Dy=MathF.Floor(transform.Dy+.5f); // Accepted WinUI renderer snaps final baselineY.
        var recommendation=Resolve(face,size,transform);
        nint analysis=0;
        fixed(ushort* ids=glyphs)fixed(float* widths=advances)fixed(Offset* deltas=offsets)
        {
        // Keep every borrowed run array pinned until analysis is released,
        // including allocations made while obtaining its alpha texture.
        try
        {
            var run=new GlyphRun{Face=face.Handle,EmSize=size,Count=(uint)glyphs.Length,Indices=ids,Advances=widths,Offsets=deltas};
            Check(((delegate* unmanaged[Stdcall]<nint,GlyphRun*,Matrix*,int,int,int,int,float,float,nint*,int>)Slot(factory,30))
                (factory,&run,&transform,recommendation.Rendering,MeasuringMode,recommendation.GridFit,AntialiasMode,0,0,&analysis));
            Rect bounds=default;
            Check(((delegate* unmanaged[Stdcall]<nint,int,Rect*,int>)Slot(analysis,3))(analysis,TextureType,&bounds));
            // CreateAlphaTexture explicitly permits a subset of the analysis
            // bounds (SDK dwrite.h4669). Keep the original transform/baseline;
            // only bound the allocated mask to potentially visible pixels.
            // Round outward so a fractional clip never drops a covered pixel.
            var clip=canvas.DeviceClipBounds;
            bounds.Left=Math.Max(bounds.Left,(int)Math.Floor(clip.Left/(double)supersampling));
            bounds.Top=Math.Max(bounds.Top,(int)Math.Floor(clip.Top/(double)supersampling));
            bounds.Right=Math.Min(bounds.Right,(int)Math.Ceiling(clip.Right/(double)supersampling));
            bounds.Bottom=Math.Min(bounds.Bottom,(int)Math.Ceiling(clip.Bottom/(double)supersampling));
            int width=bounds.Right-bounds.Left,height=bounds.Bottom-bounds.Top;
            if(width<=0||height<=0)return;
            if(width>4096||height>4096||(long)width*height>4_194_304)throw new InvalidOperationException("DirectWrite text exceeds the bounded mask budget.");
            int bytes=checked(width*height);if(alpha.Length<bytes)alpha=new byte[bytes];
            fixed(byte* destination=alpha)
                Check(((delegate* unmanaged[Stdcall]<nint,int,Rect*,byte*,uint,int>)Slot(analysis,4))(analysis,TextureType,&bounds,destination,(uint)bytes));
            // CreateAlphaTexture returns raw coverage, unlike D2D DrawGlyphRun.
            // Apply the source-backed, foreground-dependent grayscale transfer
            // once, before the existing final-layer Alpha8 composition.
            var correction=NativeDirectWriteAlphaCorrection.Lookup(color,gamma,grayscaleContrast??enhancedContrast,face.ThinFont);
            for(int i=0;i<bytes;i++)alpha[i]=correction[alpha[i]];
            if(mask is null||mask.Width<width||mask.Height<height)
            {
                int capacityWidth=Math.Max(width,mask?.Width??0),capacityHeight=Math.Max(height,mask?.Height??0);
                if((long)capacityWidth*capacityHeight>4_194_304){capacityWidth=width;capacityHeight=height;}
                mask?.Dispose();mask=new(new SKImageInfo(capacityWidth,capacityHeight,SKColorType.Alpha8,SKAlphaType.Premul));
            }
            int stride=mask.RowBytes;byte* pixels=(byte*)mask.GetPixels();
            fixed(byte* values=alpha)for(int y=0;y<height;y++)Buffer.MemoryCopy(values+y*width,pixels+y*stride,stride,width);
            using var paint=new SKPaint{Color=color,IsAntialias=false};
            canvas.Save();canvas.ResetMatrix();
            // Keep coverage asAlpha8 until the actual destination layer blend.
            // A colored BGRA intermediate would round premultiplication before
            // SaveLayer compositing and can change RGB by1 despite equal alpha.
            // Nearest replication+BOX preserves this1x coverage exactly.
            canvas.DrawBitmap(mask,new SKRect(0,0,width,height),new SKRect(bounds.Left*supersampling,bounds.Top*supersampling,bounds.Right*supersampling,bounds.Bottom*supersampling),new SKSamplingOptions(SKFilterMode.Nearest),paint);
            canvas.Restore();
        }
        finally {Release(analysis);}
        }
    }
    internal static void ClearCache()
    {
        if(LiveFaceCount!=0)throw new InvalidOperationException("DirectWrite faces must retire before their shared factory.");
        mask?.Dispose();mask=null;alpha=[];NativeDirectWriteAlphaCorrection.ClearCache();sources.Clear();Release(collection);collection=0;Release(renderingParams);renderingParams=0;Release(factory);factory=0;
    }
    internal static JsonObject Diagnostics()=>new()
    {
        ["Backend"]="DirectWriteCPU",["Engine"]=Engine,["RenderingMode"]="Auto",["MeasuringMode"]="Natural",["GridFitMode"]="Auto",["AntialiasMode"]="Grayscale",["Texture"]="1x1",
        ["BaselineY"]="floor(finalPhysicalY+0.5)",["RecommendationDpi"]=96,["DpiInPhysicalMatrix"]=true,
        ["RenderingParameters"]=renderingParams==0?null:new JsonObject{["Source"]="Factory.CreateRenderingParams/current-user",["Monitor"]=null,["Gamma"]=gamma,["EnhancedContrast"]=enhancedContrast,["GrayscaleEnhancedContrast"]=grayscaleContrast,["ClearTypeLevel"]=clearTypeLevel,["PixelGeometry"]=pixelGeometry,["RequestedRenderingMode"]=parameterRenderingMode,["AlphaTransfer"]="Microsoft Terminal grayscale gamma/contrast CPU port; encoded-target ratios; once before Alpha8 destination blend",["AlphaLookupBytes"]=NativeDirectWriteAlphaCorrection.CacheBytes},
        ["Faces"]=new JsonArray(live.Select(face=>(JsonNode)new JsonObject{["Source"]=face.Source,["SourceSHA256"]=face.SourceSha,["GlyphIdentityVerified"]=face.GlyphIdentityVerified,["ThinFontContrastBoost"]=face.ThinFont,
            ["Resolved"]=new JsonArray(face.Recommendations.Select(item=>(JsonNode)new JsonObject{["Requested"]=item.Requested,["RenderingMode"]=item.Rendering,["GridFitMode"]=item.GridFit,["RecommendedRenderingMode"]=item.RecommendedRendering,["RecommendedGridFitMode"]=item.RecommendedGridFit,["RasterFallback"]=item.RasterFallback,["SizeDip"]=item.Size,["PhysicalScaleX"]=item.Transform.M11,["PhysicalScaleY"]=item.Transform.M22,["BaselinePhysicalX"]=item.Transform.Dx,["BaselinePhysicalY"]=item.Transform.Dy}).ToArray()),
            ["Axes"]=new JsonArray(face.Axes.Select(axis=>(JsonNode)new JsonObject{["Tag"]=axis.Tag,["Value"]=axis.Value}).ToArray())}).ToArray())
    };
    [DllImport("dwrite.dll",ExactSpelling=true)] private static extern int DWriteCreateFactory(uint type,Guid* iid,nint* factory);
}
