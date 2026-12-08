using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace HaloBattery.Host.Surfaces;

/// <summary>Transparent third HWND for the live main-panel group. The actual
/// shared shadow belongs to its DWM backdrop. This coordinator owns no DIB,
/// memory DC, Skia raster, visual pixels, timer or independent animation clock.</summary>
internal sealed class NativeSurfaceShadowLayer : IDisposable
{
    private const string ClassName="HaloBattery.SoftwareSkiaShadow";
    private static readonly NativeSurfaceInterop.WndProc procedure=WindowProcedure;
    private static bool registered;
    internal static int LiveWindowCount {get;private set;}
    internal interface IApi
    {
        nint Create();
        void SetOpacity(nint hwnd,byte alpha);
        void SetViewport(nint hwnd,NativeSurfaceInterop.RECT clip);
        void Destroy(nint hwnd);
    }
    private sealed class UserApi:IApi
    {
        public nint Create()
        {
            PreRegisterWindowClass();
            nint hwnd=NativeSurfaceInterop.CreateWindowExW(0x80000|0x80|0x8|0x20|0x08000000,ClassName,"HaloBattery surface shadow",0x80000000,
                0,0,1,1,0,0,NativeSurfaceInterop.GetModuleHandleW(null),0);
            if(hwnd==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            NativeSurfaceInterop.ConfigureChrome(hwnd,false,false);return hwnd;
        }
        public void SetOpacity(nint hwnd,byte alpha)
        {if(!NativeSurfaceInterop.SetLayeredWindowAttributes(hwnd,0,alpha,2))throw new Win32Exception(Marshal.GetLastWin32Error());}
        public void SetViewport(nint hwnd,NativeSurfaceInterop.RECT clip)
        {
            using var region=new NativeRegionOwnership(NativeSurfaceInterop.CreateRectRgn(clip.Left,clip.Top,clip.Right,clip.Bottom));
            if(region.Handle==0||NativeSurfaceInterop.SetWindowRgn(hwnd,region.Handle,false)==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            region.TransferToWindow();
        }
        public void Destroy(nint hwnd)
        {if(!NativeSurfaceInterop.DestroyWindow(hwnd))throw new Win32Exception(Marshal.GetLastWin32Error());}
    }
    private readonly IApi api;
    private NativeSurfaceShadowLayout layout;
    private NativeSurfaceInterop.RECT? lastViewport;
    private byte lastPanelOpacity;
    private bool disposed;
    internal NativeSurfaceShadowLayer(IApi? api=null)=>this.api=api??new UserApi();
    internal nint Handle {get;private set;}
    internal NativeSurfaceShadowLayout Layout=>layout;
    internal long BufferBytes=>NativeDwmShadowProfile.CpuBitmapBytes;
    internal NativeSurfaceInterop.RECT BoundsAt(NativeSurfaceInterop.RECT content)=>new(content.Left-layout.Padding,content.Top-layout.Padding,content.Left-layout.Padding+layout.Width,content.Top-layout.Padding+layout.Height);
    internal JsonObject Diagnostics()=>new(){["Role"]=NativeDwmShadowProfile.CoordinatorRole,["Hwnd"]=Handle.ToInt64(),["CpuBitmapBytes"]=BufferBytes,["DrawsPixels"]=false,["CoordinatorAlphaRequested"]=NativeDwmShadowProfile.CoordinatorAlpha,["PanelAlphaRequested"]=lastPanelOpacity,["UsesUpdateLayeredWindow"]=false};
    internal void Prepare(int width,int height,float scale,bool light)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var next=NativeDwmShadowProfile.Footprint(width,height,scale);
        if(next!=layout){layout=next;lastViewport=null;}
        if(Handle!=0)return;
        nint created=api.Create();if(created==0)throw new InvalidOperationException("Cannot create the transparent shadow coordinator.");
        try{api.SetOpacity(created,NativeDwmShadowProfile.CoordinatorAlpha);}
        catch{api.Destroy(created);throw;}
        Handle=created;LiveWindowCount++;
    }
    internal void Present(int contentX,int contentY,byte opacity,NativeSurfaceInterop.RECT? workArea)
    {
        if(disposed||Handle==0)return;lastPanelOpacity=opacity;
        // This HWND must never add a second visual shadow. Backdrop SLWA owns
        // the intended native shadow fade; its actual presentation is measured.
        api.SetOpacity(Handle,NativeDwmShadowProfile.CoordinatorAlpha);
        if(workArea is not {} work)return;
        var bounds=BoundsAt(new(contentX,contentY,contentX+layout.ContentWidth,contentY+layout.ContentHeight));
        var clip=NativeSurfaceViewport.Clip(bounds,work);
        if(lastViewport is {} prior&&prior.Equals(clip))return;
        api.SetViewport(Handle,clip);lastViewport=clip;
    }
    internal static void PreRegisterWindowClass()
    {
        if(registered)return;
        var cls=NativeSurfaceCursor.WindowClass(ClassName,procedure);
        if(NativeSurfaceInterop.RegisterClassW(ref cls)==0)throw new Win32Exception(Marshal.GetLastWin32Error());registered=true;
    }
    private static nint WindowProcedure(nint hwnd,uint message,nuint wParam,nint lParam)
    {
        if(message==0x84)return -1;
        if(message==0x20&&NativeSurfaceCursor.IsClient(lParam))return NativeSurfaceCursor.HandleClient(NativeSurfaceCursor.Arrow);
        if(message==0x21)return 3;
        if(message==0x14)return 1;
        if(message==0x0F){NativeSurfaceInterop.ValidateRect(hwnd,0);return 0;}
        return NativeSurfaceInterop.DefWindowProcW(hwnd,message,wParam,lParam);
    }
    internal JsonObject? ProbeCursor()
    {
        if(Handle==0)return null;var rect=NativeSurfaceInterop.Bounds(Handle);
        return NativeSurfaceCursor.Probe(Handle,rect.Left+rect.Width/2,rect.Top+rect.Height/2,NativeSurfaceCursor.Arrow);
    }
    public void Dispose()
    {
        if(disposed)return;
        if(Handle!=0){api.Destroy(Handle);Handle=0;LiveWindowCount--;}
        disposed=true;
    }
}
