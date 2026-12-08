using System.Runtime.CompilerServices;
using System.Text.Json;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tests;

[Collection("NativeRendering")]
public sealed class RenderingParityTests
{
    [Fact]
    public void PythonReferencesPreserveRingDensityGlyphCoverageAndBrightness()
    {
        using var renderer=new IconRenderer();
        using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Here(),"RenderingReferences","reference.json")));
        double worstDelta=0,worstCoverage=0;
        foreach(var reference in document.RootElement.EnumerateArray())
        {
            int size=reference.GetProperty("size").GetInt32();
            string kind=reference.GetProperty("kind").GetString()!;
            byte[] expected=Convert.FromHexString(reference.GetProperty("bgra").GetString()!);
            byte[] actual=renderer.Render(new(reference.GetProperty("level").GetInt32(),
                reference.GetProperty("charging").GetBoolean(),reference.GetProperty("online").GetBoolean(),size,
                kind.Length==0?"mouse":kind,reference.GetProperty("light").GetBoolean(),RingOnly:kind.Length==0)).BgraPremultiplied;
            double delta=expected.Zip(actual,(a,b)=>Math.Abs(a-b)).Average();
            double expectedInk=0,actualInk=0;
            for(int i=3;i<actual.Length;i+=4){ expectedInk+=expected[i]; actualInk+=actual[i]; }
            double coverage=Math.Abs(actualInk/expectedInk-1);
            worstDelta=Math.Max(worstDelta,delta); worstCoverage=Math.Max(worstCoverage,coverage);
            Assert.True(delta<=.2,$"{reference.GetProperty("name")}: premultiplied MAE {delta:F3}");
            Assert.True(coverage<=.006,$"{reference.GetProperty("name")}: alpha coverage delta {coverage:P2}");
        }
        // Absolute metrics are emitted by the standalone audit in the phase evidence directory.
        Assert.True(worstDelta>0); // coverage quantization, not copied complete Python output
    }
    [Fact]
    public void HIconDrawPreservesPremultipliedTrackWithoutMultiplyingAlphaTwice()
    {
        var bytes=new byte[16*16*4];
        for(int i=0;i<bytes.Length;i+=4) { bytes[i]=bytes[i+1]=bytes[i+2]=bytes[i+3]=64; }
        using var icon=SafeHIcon.Create(new(16,bytes));
        nint dc=CreateCompatibleDC(0),bitmap=0,previous=0;
        try
        {
            var info=new BitmapInfo { HeaderSize=40,Width=16,Height=-16,Planes=1,Bits=32 };
            bitmap=CreateDIBSection(dc,in info,0,out var bits,0,0);
            Assert.NotEqual(0,bitmap); previous=SelectObject(dc,bitmap);
            System.Runtime.InteropServices.Marshal.Copy(new byte[bytes.Length],0,bits,bytes.Length);
            Assert.True(DrawIconEx(dc,0,0,icon.DangerousGetHandle(),16,16,0,0,3));
            var result=new byte[bytes.Length];System.Runtime.InteropServices.Marshal.Copy(bits,result,0,result.Length);
            // Correct64/255 coverage on black. Double premultiplication would produce16, not64.
            Assert.InRange(result[(8*16+8)*4],63,65);
        }
        finally { if(previous!=0) SelectObject(dc,previous); if(bitmap!=0) DeleteObject(bitmap); if(dc!=0) DeleteDC(dc); }
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct BitmapInfo { public uint HeaderSize; public int Width,Height; public ushort Planes,Bits; public uint Compression,ImageSize; public int X,Y; public uint Colors,Important,FirstColor; }
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc,in BitmapInfo info,uint usage,out nint bits,nint section,uint offset);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc,nint bitmap);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(nint bitmap);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DrawIconEx(nint dc,int x,int y,nint icon,int width,int height,uint frame,nint brush,uint flags);
    private static string Here([CallerFilePath]string source="")=>Path.GetDirectoryName(source)!;
    [Fact]
    public void EveryClockQuantizedAnimationPhaseSelectsItsOwnFrame()
    {
        using var renderer=new IconRenderer(); using var cache=new IconAnimationCache(renderer);
        var options=new IconRenderOptions(46,Charging:true,Size:16);
        var frames=new HashSet<RenderedIcon>(ReferenceEqualityComparer.Instance);
        for(int i=0;i<90;i++) frames.Add(cache.GetFrame(options with { AnimationPhase=i/90d }));
        Assert.Equal(90,frames.Count);
        Assert.Same(cache.GetFrame(options),cache.GetFrame(options with {AnimationPhase=1}));
    }
    [Fact]
    public void WarmedAnimationCyclesReuseBuffersAndNativeHandlesThenDestroyOnClear()
    {
        using var renderer=new IconRenderer(); using var cache=new IconAnimationCache(renderer);
        var options=new IconRenderOptions(46,Charging:true,Size:20);
        var first=cache.GetHIcon(options); var frame=cache.GetFrame(options);
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) Assert.Same(first,cache.GetHIcon(options));
        long allocation=GC.GetAllocatedBytesForCurrentThread()-start;
        Assert.InRange(allocation,0,1024); // no per-tick key, raster, buffer or GDI allocation after warmup
        Assert.Same(frame,cache.GetFrame(options));
        cache.Clear(); Assert.True(first.IsClosed); Assert.Equal(0,cache.CycleCount);
    }
    [Fact]
    public void FrameIndexHotPathAllocatesNoNewRasterKeysOrHIcons()
    {
        using var renderer=new IconRenderer(); using var cache=new IconAnimationCache(renderer);
        var state=new IconRenderOptions(46,Charging:true,Size:20);
        var expected=Enumerable.Range(0,90).Select(i=>cache.GetHIconAt(state,i)).ToArray();
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) Assert.Same(expected[i%90],cache.GetHIconAt(state,i%90));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread()-start,0,1024);
        cache.Clear(); Assert.All(expected,icon=>Assert.True(icon.IsClosed));
    }
    [Fact]
    public void InactiveAnimationStateReleasesItsOwnedNativeCycle()
    {
        using var renderer=new IconRenderer(); using var cache=new IconAnimationCache(renderer);
        var oldState=new IconRenderOptions(46,Charging:true,Size:20);
        var current=oldState with { Level=47 };
        var old=cache.GetHIcon(oldState); var keep=cache.GetHIcon(current);
        cache.RetainStates(new[] {current});
        Assert.True(old.IsClosed); Assert.False(keep.IsClosed); Assert.Equal(1,cache.CycleCount);
        cache.RetainStates(Array.Empty<IconRenderOptions>()); Assert.True(keep.IsClosed); Assert.Equal(0,cache.CycleCount);
    }
}
