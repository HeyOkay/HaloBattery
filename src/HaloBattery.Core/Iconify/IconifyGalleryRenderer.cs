using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Core.Iconify;

public sealed partial class IconifyCatalogService
{
    private byte[] GalleryPreview(SearchCandidate candidate,IconRenderOptions state,int requestedSize,out int workSize)
    {
        var (prefix,name)=IconifyJson.Parts(candidate.Id);var entry=Entry(prefix);
        if(!IconifyJson.Digest(candidate.Fingerprint))throw new CatalogFailure("license_unverified","Invalid reviewed search fingerprint.");
        var source=sources.GetValueOrDefault(candidate.Fingerprint)??CachedSource(candidate.Fingerprint)??throw new CatalogFailure("offline","Icon source is not cached.");
        if(IconifyJson.Hash(source)!=candidate.Fingerprint)throw new CatalogFailure("license_unverified","Cached source fingerprint mismatch.");
        int size=requestedSize is 16 or 20 or 24 or 32?requestedSize:80;
        bool active=state.Online&&(state.Level.HasValue||state.Charging||state.ForceActive);
        string? builtin=Builtin(candidate.Id);
        var glyph=IconifySvgMaster.Gallery(Svg(source),size,state.LightTaskbar,active,state.ClassicRing,builtin);workSize=glyph.WorkSize;
        state=state with{Size=size,RingOnly=false,Percentage=false,Brand="default",BrandColor=false,CustomSvg=null};
        byte[] ring;
        if(size is 16 or 20 or 24 or 32)
        {
            using var renderer=new IconRenderer();var pixels=renderer.Render(state with{Kind=glyph.Builtin?builtin!:"",RingOnly=!glyph.Builtin,Filled=glyph.Builtin?false:state.Filled});
            using var bitmap=new SKBitmap(new SKImageInfo(size,size,SKColorType.Bgra8888,SKAlphaType.Premul));Marshal.Copy(pixels.BgraPremultiplied,0,bitmap.GetPixels(),pixels.BgraPremultiplied.Length);ring=Encode(bitmap);
        }
        else
        {
            var renderer=previewRenderer??=new SettingsPreviewRenderer();
            ring=Convert.FromBase64String(renderer.Render(state with{RingOnly=!glyph.Builtin},false,builtinKind:glyph.Builtin?builtin:null).Png);
        }
        if(!glyph.Builtin)
        {
            using var background=SKBitmap.Decode(ring);using var layer=SKBitmap.Decode(glyph.Png!);
            using var canvas=new SKCanvas(background);
            canvas.DrawBitmap(layer,new SKRect(0,0,layer.Width,layer.Height),new SKSamplingOptions(SKFilterMode.Nearest));
            canvas.Flush();ring=Encode(background);
        }
        if(requestedSize==size)return ring;
        using var decoded=SKBitmap.Decode(ring);using var target=new SKBitmap(new SKImageInfo(requestedSize,requestedSize,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(target)){canvas.Clear(SKColors.Transparent);canvas.DrawBitmap(decoded,new SKRect(0,0,requestedSize,requestedSize),new SKSamplingOptions(SKCubicResampler.Mitchell));}
        return Encode(target);
    }
    private JsonObject GalleryAttribution(string id)
    {
        var (prefix,name)=IconifyJson.Parts(id);var entry=Entry(prefix);
        return new(){["id"]=id,["name"]=name,["collection"]=IconifyJson.Text(entry,"name"),["author"]=IconifyJson.Text(entry["author"],"name"),["license"]=IconifyJson.Text(entry["license"],"title",IconifyJson.Text(entry["license"],"spdx"))};
    }
}
