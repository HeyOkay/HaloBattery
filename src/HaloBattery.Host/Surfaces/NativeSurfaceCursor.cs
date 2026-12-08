using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace HaloBattery.Host.Surfaces;

/// <summary>Shared USER cursors, never owned/destroyed by a surface. No busy state.</summary>
internal static class NativeSurfaceCursor
{
    internal const int Arrow=32512,IBeam=32513,Wait=32514,Client=1,Transparent=-1;
    internal const uint SetCursorMessage=0x20,HitTestMessage=0x84,TransparentStyle=0x20;
    internal static int Select(bool editing,bool insideEditor)=>editing&&insideEditor?IBeam:Arrow;
    internal static bool IsClient(nint lp)=>(short)(lp.ToInt64()&0xffff)==Client;
    internal static nint Load(int id)
    {
        nint cursor=NativeSurfaceInterop.LoadCursorW(0,id);
        return cursor!=0?cursor:throw new Win32Exception(Marshal.GetLastWin32Error(),"Cannot load the shared system cursor.");
    }
    internal static NativeSurfaceInterop.WNDCLASS WindowClass(string name,NativeSurfaceInterop.WndProc procedure,uint style=0)
        =>new(){Style=style,Procedure=procedure,Instance=NativeSurfaceInterop.GetModuleHandleW(null),Cursor=Load(Arrow),ClassName=name};
    internal static nint HandleClient(int id)
    {NativeSurfaceInterop.SetCursor(Load(id));return 1;}
    internal static nint PackPoint(int x,int y)=>(nint)((uint)(ushort)x|((uint)(ushort)y<<16));
    internal static JsonObject Probe(nint hwnd,int x,int y,int expected)
    {
        nint prior=NativeSurfaceInterop.GetCursor();
        try
        {
            // Owner-thread QA only: deliberately seed WAIT, dispatch the real
            // WndProc and read its resulting cursor. Never move/capture input.
            NativeSurfaceInterop.SetCursor(Load(Wait));
            nint handled=NativeSurfaceInterop.SendMessageW(hwnd,SetCursorMessage,(nuint)hwnd,(nint)(Client|(0x200<<16)));
            nint observed=NativeSurfaceInterop.GetCursor(),arrow=Load(Arrow);
            long hit=NativeSurfaceInterop.SendMessageW(hwnd,HitTestMessage,0,PackPoint(x,y)).ToInt64();
            return new(){["ExStyle"]=NativeSurfaceInterop.GetWindowLongPtrW(hwnd,-20).ToInt64(),["Hwnd"]=hwnd.ToInt64(),["ClassCursor"]=NativeSurfaceInterop.GetClassLongPtrW(hwnd,-12).ToInt64(),["Arrow"]=arrow.ToInt64(),["ExpectedId"]=expected,["ObservedCursor"]=observed.ToInt64(),["Wait"]=Load(Wait).ToInt64(),["Handled"]=handled.ToInt64(),["HitTest"]=hit,["Passed"]=handled==1&&observed==Load(expected)&&NativeSurfaceInterop.GetClassLongPtrW(hwnd,-12)==arrow};
        }
        finally{NativeSurfaceInterop.SetCursor(prior);}
    }
}
