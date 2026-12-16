using System.Text.Json;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tray.Shell;

public sealed record CustomIconSelection(string AssetId, string IconId, bool Available);

// Owns only the selected artwork and its bounded charging cycles. NativeTrayHost
// acquires its own leases before these source handles can be evicted.
internal sealed class SelectedIconRuntime : IDisposable
{
    private sealed record Asset(VerifiedPreviewGlyphData? Glyph, string Name);
    private readonly string profile, catalog;
    private readonly SelectedIconRenderer renderer;
    private readonly Dictionary<string,Asset> assets = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Id,IconRenderOptions Options),SafeHIcon[]> cycles = new();
    internal SelectedIconRuntime(IconRenderer baseRenderer,string profileDirectory,string catalogDirectory)
    { renderer=new(baseRenderer);profile=profileDirectory;catalog=catalogDirectory; }
    private Asset Load(string id)
    {
        if(assets.TryGetValue(id,out var found))return found;
        var glyph=VerifiedPreviewGlyph.Load(profile,id,catalog);string name="";
        if(glyph is not null)
        {
            try
            {
                using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(profile,"iconify","assets",id,"metadata.json")));
                name=document.RootElement.GetProperty("icon_id").GetString()??"";
            }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { glyph=null; }
        }
        if(assets.Count>=8)assets.Remove(assets.Keys.First());
        found=new(glyph,name);assets[id]=found;return found;
    }
    internal CustomIconSelection Selection(string id) {var asset=Load(id);return new(id,asset.Name.Length>0?asset.Name:id,asset.Glyph is not null);}
    internal VerifiedPreviewGlyphData? Glyph(string id) => Load(id).Glyph;
    internal bool Available(string id)=>Load(id).Glyph is not null;
    internal SafeHIcon Render(IconRenderOptions options,string id)=>SafeHIcon.Create(renderer.Render(options,Load(id).Glyph));
    internal SafeHIcon[] Frames(IconRenderOptions options,string id)
    {
        var key=(id,options with {AnimationPhase=0});
        if(cycles.TryGetValue(key,out var found))return found;
        if(cycles.Count>=4)ClearFrames();
        var frames=new SafeHIcon[IconRenderer.ChargingFrames];
        try
        {
            var glyph=Load(id).Glyph;
            for(int i=0;i<frames.Length;i++)frames[i]=SafeHIcon.Create(renderer.Render(options with {AnimationPhase=i/(double)frames.Length},glyph));
            cycles.Add(key,frames);return frames;
        }
        catch {foreach(var frame in frames)frame?.Dispose();throw;}
    }
    internal void Retain(IEnumerable<(string Id,IconRenderOptions Options)> states)
    {
        var active=states.Select(value=>(value.Id,value.Options with {AnimationPhase=0})).ToHashSet();
        foreach(var key in cycles.Keys.Where(key=>!active.Contains(key)).ToArray())
        {foreach(var frame in cycles[key])frame.Dispose();cycles.Remove(key);}
    }
    internal void ClearFrames() {foreach(var frames in cycles.Values)foreach(var frame in frames)frame.Dispose();cycles.Clear();}
    internal void Invalidate() {ClearFrames();assets.Clear();}
    public void Dispose() {Invalidate();renderer.Dispose();}
}
