namespace HaloBattery.Core.Rendering;

/// <summary>Four active state cycles maximum. Invalidating level/DPI/theme releases old managed frames.
/// Cached frames are immutable borrowed buffers; callers must never mutate them.</summary>
public sealed class IconAnimationCache(IconRenderer renderer) : IDisposable
{
    private readonly Dictionary<IconRenderOptions, RenderedIcon[]> cycles = new();
    private readonly Dictionary<IconRenderOptions, SafeHIcon[]> handles = new();
    private readonly object gate = new();
    private bool disposed;
    private static bool SameState(IconRenderOptions a,IconRenderOptions b)=>
        a.Level==b.Level && a.Charging==b.Charging && a.Online==b.Online && a.Size==b.Size && a.Kind==b.Kind &&
        a.LightTaskbar==b.LightTaskbar && a.LowThreshold==b.LowThreshold && a.Filled==b.Filled && a.Percentage==b.Percentage &&
        a.RingOnly==b.RingOnly && a.ClassicRing==b.ClassicRing && a.ForceActive==b.ForceActive && a.Brand==b.Brand &&
        a.BrandColor==b.BrandColor && a.CustomSvg==b.CustomSvg && a.Ring==b.Ring;
    private static int FrameIndex(double phase)
    {
        if(!double.IsFinite(phase)) throw new ArgumentOutOfRangeException(nameof(phase));
        double normalized=phase-Math.Floor(phase);
        // Clock-derived i/90 values can land one ULP below the exact frame boundary.
        return (int)Math.Floor(normalized*IconRenderer.ChargingFrames+1e-8)%IconRenderer.ChargingFrames;
    }
    private IconRenderOptions Key(IconRenderOptions options)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(!double.IsFinite(options.AnimationPhase)) throw new ArgumentOutOfRangeException(nameof(options));
        foreach(var key in cycles.Keys) if(SameState(key,options)) return key;
        return options.AnimationPhase==0?options:options with {AnimationPhase=0};
    }
    public int CycleCount { get { lock(gate) return cycles.Count; } }
    public RenderedIcon GetFrame(IconRenderOptions options)
    {
        int frame=FrameIndex(options.AnimationPhase);
        lock(gate)
        {
            var key=Key(options);
            if(!cycles.TryGetValue(key,out var frames))
            {
                if(cycles.Count==4) Clear();
                frames=new RenderedIcon[IconRenderer.ChargingFrames];
                for(int i=0;i<frames.Length;i++) frames[i]=renderer.Render(key with { AnimationPhase=i/(double)frames.Length });
                cycles.Add(key,frames);
            }
            return frames[frame];
        }
    }
    /// <summary>Borrowed handle: never Dispose it. Clear/eviction/Dispose owns DestroyIcon.
    /// Call on the same serialized UI thread as Shell_NotifyIcon to avoid invalidating an in-use handle.</summary>
    public SafeHIcon GetHIcon(IconRenderOptions options)
    {
        int frame=FrameIndex(options.AnimationPhase);
        lock(gate)
        {
            var key=Key(options);
            if(!handles.TryGetValue(key,out var icons))
            {
                _=GetFrame(key);
                icons=new SafeHIcon[IconRenderer.ChargingFrames];
                try { for(int i=0;i<icons.Length;i++) icons[i]=SafeHIcon.Create(cycles[key][i]); }
                catch { foreach(var icon in icons) icon?.Dispose(); throw; }
                handles.Add(key,icons);
            }
            return icons[frame];
        }
    }
    public SafeHIcon GetHIconAt(IconRenderOptions options, int frame)
    {
        if (frame is < 0 or >= IconRenderer.ChargingFrames) throw new ArgumentOutOfRangeException(nameof(frame));
        lock (gate)
        {
            var key = Key(options);
            if (!handles.ContainsKey(key)) _ = GetHIcon(options);
            return handles[key][frame];
        }
    }
    public void Clear()
    {
        lock(gate) { foreach(var cycle in handles.Values) foreach(var icon in cycle) icon.Dispose(); handles.Clear(); cycles.Clear(); }
    }
    public void RetainStates(IEnumerable<IconRenderOptions> active)
    {
        lock (gate)
        {
            var states = active.ToArray();
            foreach (var key in cycles.Keys.Where(key => !states.Any(state => SameState(key,state))).ToArray())
            {
                if (handles.Remove(key,out var native)) foreach (var icon in native) icon.Dispose();
                cycles.Remove(key);
            }
        }
    }
    public void Dispose() { lock(gate) { Clear(); disposed=true; } }
}
