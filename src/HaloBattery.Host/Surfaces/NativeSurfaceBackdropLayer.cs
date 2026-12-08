using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace HaloBattery.Host.Surfaces;

/// <summary>System-DWM backdrop on a constant-alpha HWND, never ULW/per-pixel.
/// CPU content is a separate transparent HWND. Actual blur/corner success must
/// be checked in composited captures; API HRESULTs alone do not prove it.</summary>
internal sealed class NativeSurfaceBackdropLayer : IDisposable
{
    private const string ClassName="HaloBattery.NativeBackdrop";
    private static readonly NativeSurfaceInterop.WndProc procedure=WindowProcedure;
    private static bool registered;
    private static readonly Dictionary<nint,NativeSurfaceBackdropLayer> windows=[];
    internal static int LiveWindowCount {get;private set;}
    private readonly nint contentOwner;
    private readonly Func<int,int,bool>? contains;
    private readonly Action<uint,nuint,nint>? onPointer;
    private long forwardedPointerMessages;
    private NativeBackdropBackend backend;
    private bool light,frameHint,createdFrameHint,configured,visible,disposed;
    private NativeSurfaceInterop.BackdropApiState api;
    private byte lastOpacity;
    internal nint Handle {get;private set;}
    internal NativeSurfaceBackdropLayer(nint contentOwner=0,Func<int,int,bool>? contains=null,Action<uint,nuint,nint>? onPointer=null)
    {this.contentOwner=contentOwner;this.contains=contains;this.onPointer=onPointer;}
    internal bool MaterialApiSucceeded=>configured&&api.MaterialSucceeded;
    internal void Prepare(bool light,NativeBackdropBackend backend,bool nativeFrameHint)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(Handle!=0&&(createdFrameHint!=nativeFrameHint||configured&&this.backend!=backend))
            throw new InvalidOperationException("Backdrop backend/frame changes require retiring the previous HWND before a new show.");
        EnsureWindow(nativeFrameHint);
        if(configured&&this.light==light&&this.backend==backend&&frameHint==nativeFrameHint)return;
        this.light=light;this.backend=backend;frameHint=nativeFrameHint;
        api=NativeSurfaceInterop.ConfigureBackdropWindow(Handle,light,backend,nativeFrameHint);
        configured=true;
        if(!NativeSurfaceInterop.SetWindowPos(Handle,0,0,0,0,0,0x37))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal void Present(int x,int y,int width,int height,byte opacity)
    {
        if(disposed||Handle==0)return;
        if(!NativeSurfaceInterop.SetLayeredWindowAttributes(Handle,0,opacity,2))throw new Win32Exception(Marshal.GetLastWin32Error());
        lastOpacity=opacity;
    }
    internal void MarkVisible()=>visible=true;
    private static JsonObject Rectangle(NativeSurfaceInterop.RECT rect)=>new(){["X"]=rect.Left,["Y"]=rect.Top,["Width"]=rect.Width,["Height"]=rect.Height};
    internal JsonObject Diagnostics()=>new()
    {
        ["Hwnd"]=Handle.ToInt64(),["Visible"]=visible,["Backend"]=backend.ToString(),["PerPixelLayering"]=false,["UsesUpdateLayeredWindow"]=false,
        ["PointerForwarding"]="Observed native pointer messages dispatched to aligned CPU content; keyboard/IME focus never moves to backdrop",["ForwardedPointerMessages"]=forwardedPointerMessages,
        ["WindowRect"]=Handle==0?null:Rectangle(NativeSurfaceInterop.Bounds(Handle)),["ClientRect"]=Handle!=0&&NativeSurfaceInterop.GetClientRect(Handle,out var client)?Rectangle(client):null,
        ["DwmExtendedFrameBounds"]=Handle!=0&&NativeSurfaceInterop.ReadDwmRect(Handle,9) is {} frame?Rectangle(frame):null,
        ["ConstantAlpha"]=lastOpacity,["ConstantAlphaLayering"]=true,["CpuBitmapBytes"]=0,["WindowRegionApplied"]=false,["StationaryWorkAreaClip"]=false,["GlassMargins"]=-1,["OpaqueClientPaint"]=false,
        ["SourceTintOpacity"]=NativeBackdropMaterial.TintOpacity(light),["SourceLuminosityOpacity"]=NativeBackdropMaterial.SourceLuminosityOpacity(light),
        ["SourceTintApplied"]=backend==NativeBackdropBackend.CanonicalTintSwca&&configured,
        ["LuminosityControlAvailable"]=false,["TintAbgr"]=backend==NativeBackdropBackend.CanonicalTintSwca?NativeBackdropMaterial.TintAbgr(light).ToString("X8"):null,
        ["NativeFrameHintRequested"]=frameHint,["NativeFrameEnabledObserved"]=Handle==0?null:NativeSurfaceInterop.ReadDwmInt(Handle,1),
        ["CornerPreferenceObserved"]=Handle==0?null:NativeSurfaceInterop.ReadDwmInt(Handle,33),["SystemBackdropObserved"]=Handle==0||backend!=NativeBackdropBackend.SystemTransient?null:NativeSurfaceInterop.ReadDwmInt(Handle,38),
        ["SystemBackdropAttribute38Touched"]=configured&&NativeBackdropMaterial.SystemBackdropType(backend).HasValue,["CreatedWithNativeFrameStyles"]=createdFrameHint,
        ["MaterialApiSucceeded"]=MaterialApiSucceeded,["CornerPreferenceHResult"]=configured?(int?)api.CornerResult:null,["FramePolicyHResult"]=configured?(int?)api.FrameResult:null,["NoBorderHResult"]=configured?(int?)api.BorderResult:null,["GlassMarginHResult"]=configured?(int?)api.MarginResult:null,["SystemBackdropHResult"]=configured?(int?)api.SystemResult:null,
        ["ClassDropShadow"]=false,["NativeShadowVisuallyVerifiedAbsent"]=false,["AcrylicVisuallyVerified"]=false,["RoundedSilhouetteVisuallyVerified"]=false,
        ["Limitation"]="DWM material/corner/frame behavior needs composited measurement; custom source luminosity and soft source radius are not proven by these API results."
    };
    internal static void PreRegisterWindowClass()
    {
        if(registered)return;
        var cls=NativeSurfaceCursor.WindowClass(ClassName,procedure,8);
        if(NativeSurfaceInterop.RegisterClassW(ref cls)==0)throw new Win32Exception(Marshal.GetLastWin32Error());registered=true;
    }
    private void EnsureWindow(bool nativeFrameHint)
    {
        if(Handle!=0)return;PreRegisterWindowClass();
        // The default is an unframed constant-alpha WS_POPUP, not per-pixel
        // ULW. Caption/thick-frame styles exist only for explicit diagnostics;
        // WM_NCCALCSIZE removes their visible client inset and caption.
        Handle=NativeSurfaceInterop.CreateWindowExW(0x80000|0x80|0x8|NativeSurfaceCursor.TransparentStyle|0x08000000,ClassName,"HaloBattery DWM backdrop",NativeBackdropMaterial.WindowStyle(nativeFrameHint),
            0,0,1,1,0,0,NativeSurfaceInterop.GetModuleHandleW(null),0);
        if(Handle==0)throw new Win32Exception(Marshal.GetLastWin32Error());createdFrameHint=nativeFrameHint;LiveWindowCount++;windows.Add(Handle,this);
        if(!NativeSurfaceInterop.SetLayeredWindowAttributes(Handle,0,0,2))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    private static nint WindowProcedure(nint hwnd,uint message,nuint wParam,nint lParam)
    {
        windows.TryGetValue(hwnd,out var owner);
        if(message==0x84)return NativeSurfaceCursor.Transparent;
        if(message==0x20&&NativeSurfaceCursor.IsClient(lParam))return NativeSurfaceCursor.HandleClient(NativeSurfaceCursor.Arrow);
        if(message==0x21)return 3;
        if(message==0x83&&wParam!=0)return 0;
        if(message==0x85)return 0;
        if(message==0x14)return 1; // No opaque GDI client fill over the DWM glass.
        if(message==0x0F){NativeSurfaceInterop.ValidateRect(hwnd,0);return 0;}
        if(owner is not null&&NativeBackdropInput.IsPointerMessage(message))
        {
            if(message==0x200)
            {
                var tracking=new NativeSurfaceInterop.TRACKMOUSEEVENT{Size=(uint)Marshal.SizeOf<NativeSurfaceInterop.TRACKMOUSEEVENT>(),Flags=2,Window=hwnd};
                NativeSurfaceInterop.TrackMouseEvent(ref tracking);
            }
            if(NativeBackdropInput.IsClientPointMessage(message)&&owner.contentOwner!=0)
            {
                var point=new NativeSurfaceInterop.POINT((short)(lParam.ToInt64()&0xffff),(short)((lParam.ToInt64()>>16)&0xffff));
                NativeSurfaceInterop.MapWindowPoints(hwnd,owner.contentOwner,ref point,1);lParam=NativeBackdropInput.PackClientPoint(point.X,point.Y);
            }
            owner.forwardedPointerMessages++;owner.onPointer?.Invoke(message,wParam,lParam);return 0;
        }
        return NativeSurfaceInterop.DefWindowProcW(hwnd,message,wParam,lParam);
    }
    internal JsonObject? ProbeCursor()
    {
        if(Handle==0)return null;var rect=NativeSurfaceInterop.Bounds(Handle);
        return NativeSurfaceCursor.Probe(Handle,rect.Left+rect.Width/2,rect.Top+rect.Height/2,NativeSurfaceCursor.Arrow);
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        if(Handle!=0){windows.Remove(Handle);NativeSurfaceInterop.DestroyWindow(Handle);Handle=0;LiveWindowCount--;}
        visible=false;
    }
}
