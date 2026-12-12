using HaloBattery.Host.Surfaces;

namespace HaloBattery.Tests;

public sealed class NativeSurfaceCursorTests
{
    [Theory]
    [InlineData("HaloBattery.SoftwareSkiaSurface")]
    [InlineData("HaloBattery.SoftwareSkiaSurface.NoShadow")]
    [InlineData("HaloBattery.NativeBackdrop")]
    [InlineData("HaloBattery.SoftwareSkiaShadow")]
    public void EverySurfaceClassHasAValidSharedArrow(string name)
    {
        NativeSurfaceInterop.WndProc proc=(h,m,w,l)=>0;
        var cls=NativeSurfaceCursor.WindowClass(name,proc,8);
        Assert.Equal(name,cls.ClassName);Assert.Equal(8u,cls.Style);
        Assert.Same(proc,cls.Procedure);Assert.NotEqual(0,cls.Instance);
        Assert.NotEqual(0,cls.Cursor);Assert.Equal(NativeSurfaceInterop.LoadCursorW(0,32512),cls.Cursor);
    }
    [Theory]
    [InlineData(1,true)]
    [InlineData(0x02000001,true)]
    [InlineData(-1,false)]
    [InlineData(2,false)]
    [InlineData(0,false)]
    public void OnlyClientSetCursorIsConsumed(long lp,bool client)=>Assert.Equal(client,NativeSurfaceCursor.IsClient((nint)lp));
    [Theory]
    [InlineData(false,false,32512)]
    [InlineData(false,true,32512)]
    [InlineData(true,false,32512)]
    [InlineData(true,true,32513)]
    public void IBeamIsLimitedToTheActiveInlineEditor(bool editing,bool inside,int expected)
        =>Assert.Equal(expected,NativeSurfaceCursor.Select(editing,inside));
    [Theory]
    [InlineData(32512)]
    [InlineData(32513)]
    public void ClientHandlerReplacesAnExistingWaitCursorAndReturnsHandled(int id)
    {
        nint before=NativeSurfaceInterop.GetCursor();
        try
        {
            NativeSurfaceInterop.SetCursor(NativeSurfaceCursor.Load(32514));
            Assert.Equal((nint)1,NativeSurfaceCursor.HandleClient(id));
            Assert.Equal(NativeSurfaceCursor.Load(id),NativeSurfaceInterop.GetCursor());
            Assert.NotEqual(NativeSurfaceCursor.Load(32514),NativeSurfaceInterop.GetCursor());
        }
        finally{NativeSurfaceInterop.SetCursor(before);}
    }
    [Fact]
    public void NativeCursorIdentifiersAreUserSdkValues()
    {
        Assert.Equal(32512,NativeSurfaceCursor.Arrow);Assert.Equal(32513,NativeSurfaceCursor.IBeam);
        Assert.Equal(32514,NativeSurfaceCursor.Wait);Assert.Equal(-1,NativeSurfaceCursor.Transparent);
        Assert.Equal(0x20u,NativeSurfaceCursor.TransparentStyle);
    }
    [Fact]
    public void RegistrationAndHitTestingUseTheSharedPolicyInEveryLayer()
    {
        // Guard production wiring, not just the selection helper. Live QA also
        // queries actual classes/styles and dispatches their real WndProcs.
        var root=FindRoot();
        foreach(string file in new[]{"NativeSkiaSurface.cs","NativeSurfaceBackdropLayer.cs","NativeSurfaceShadowLayer.cs"})
        {
            string source=File.ReadAllText(Path.Combine(root,"src","HaloBattery.Host","Surfaces",file));
            Assert.Contains("NativeSurfaceCursor.WindowClass(",source);
            Assert.Contains("NativeSurfaceCursor.IsClient(",source);
            Assert.Contains("NativeSurfaceCursor.HandleClient(",source);
            if(file!="NativeSkiaSurface.cs")
            {Assert.Contains("0x20",source);Assert.Contains("if(message==0x84)return",source);}
        }
        string hint=File.ReadAllText(Path.Combine(root,"src","HaloBattery.Host","Surfaces","NativeMenuHint.cs"));
        Assert.Contains("IsInputTransparent=>true",hint);
    }
    private static string FindRoot()
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
            if(File.Exists(Path.Combine(dir.FullName,"HaloBattery.sln")))return dir.FullName;
        // Outputs live on D:, sources are supplied by other source-contract tests.
        return ProviderContractTests.FindRepository();
    }
}
