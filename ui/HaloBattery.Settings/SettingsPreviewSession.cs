using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Settings;

// A Settings window owns its preview buffers/verified masters. Closing the window
// releases this cache; the native tray renderer and its handles are independent.
internal sealed partial class SettingsPreviewSession(RemoteTrayRuntime runtime) : IDisposable
{
    private SettingsPreviewRenderer? renderer;
    private readonly Dictionary<string, VerifiedPreviewGlyphData?> glyphs = new(StringComparer.Ordinal);
    private bool disposed;
    internal string? LastAssetId {get;private set;}
    internal string? LastPng {get;private set;}
    internal SettingsPreviewFrame Render(string? key, bool transition)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var options = runtime.SettingsPreviewOptions(key, out var assetId);
        VerifiedPreviewGlyphData? glyph = null;
        if (assetId is not null && !glyphs.TryGetValue(assetId, out glyph))
        {
            glyph = VerifiedPreviewGlyph.Load(runtime.Paths.DataDirectory, assetId, Path.Combine(AppContext.BaseDirectory, "Assets", "IconifyRegistry"));
            if (glyphs.Count >= 4) glyphs.Remove(glyphs.Keys.First());
            glyphs.Add(assetId, glyph);
        }
        var frame=(renderer??=new()).Render(options, transition, glyph?.MasterPng, glyph?.Mode, glyph?.BuiltinKind, glyph?.RendererRevision);
        LastAssetId=assetId;LastPng=frame.Png;return frame;
    }
    internal void Invalidate() { if (!disposed) glyphs.Clear(); }
    internal void Suspend()
    {
        glyphs.Clear();LastPng=null;LastAssetId=null;renderer?.Dispose();renderer=null;
    }
    public void Dispose()
    {
        if (disposed) return;
        Suspend(); disposed = true;
    }
}
