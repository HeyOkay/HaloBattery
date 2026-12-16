using System.Runtime.InteropServices;

namespace HaloBattery.Host.Surfaces;

/// <summary>Event-driven outside-click/foreground observation. Never captures,
/// injects or suppresses input; every mouse callback continues the hook chain.</summary>
internal sealed class NativeSurfaceDismiss : IDisposable
{
    private readonly Action<Action> post;private readonly Func<nint,bool> ownWindow;private readonly Func<int,int,bool> contains;private readonly Action dismiss;
    private readonly NativeSurfaceInterop.MouseProc mouse;private readonly NativeSurfaceInterop.EventProc foreground;
    private nint mouseHook,eventHook;private readonly nint initialForeground;private bool hadFocus,disposed;
    private readonly Func<int,int,bool>? contextAnchor;
    internal NativeSurfaceDismiss(Action<Action> post,Func<nint,bool> ownWindow,Func<int,int,bool> contains,Action dismiss,
        Func<int,int,bool>? contextAnchor = null)
    {
        this.contextAnchor=contextAnchor;
        this.post=post;this.ownWindow=ownWindow;this.contains=contains;this.dismiss=dismiss;initialForeground=NativeSurfaceInterop.GetForegroundWindow();
        mouse=OnMouse;foreground=OnForeground;
        mouseHook=NativeSurfaceInterop.SetWindowsHookExW(14,mouse,NativeSurfaceInterop.GetModuleHandleW(null),0);
        eventHook=NativeSurfaceInterop.SetWinEventHook(3,3,0,foreground,0,0,0);
        if(mouseHook==0||eventHook==0){Dispose();throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}
    }
    internal static bool ShouldDismiss(nint message, int x, int y, Func<int,int,bool> contains,
        Func<int,int,bool>? contextAnchor) =>
        !contains(x, y) && !(message == 0x204 && contextAnchor?.Invoke(x, y) == true);

    private nint OnMouse(int code,nint message,nint data)
    {
        if(code>=0&&!disposed&&(uint)message is 0x201 or 0x204 or 0x207 or 0x20b)
        {
            var point=Marshal.PtrToStructure<NativeSurfaceInterop.POINT>(data);
            // Right-clicking another glyph replaces the live menu on release.
            // Retiring it on down would activate an unrelated window in between.
            post(() =>
            {
                if (!disposed && ShouldDismiss(message, point.X, point.Y, contains, contextAnchor)) dismiss();
            });
        }
        return NativeSurfaceInterop.CallNextHookEx(mouseHook,code,message,data);
    }
    private void OnForeground(nint hook,uint evt,nint hwnd,int obj,int child,uint thread,uint time)
    {
        if(disposed||hwnd==0)return;
        post(() =>
        {
            if (disposed) return;
            if (ownWindow(hwnd)) { hadFocus = true; return; }
            // A departing shell panel can deliver an old foreground event
            // after the card took focus. Recheck on the owner queue.
            if (ShouldDismissForeground(hwnd, NativeSurfaceInterop.GetForegroundWindow(), initialForeground, hadFocus))
                dismiss();
        });
    }

    internal static bool ShouldDismissForeground(nint reported, nint current, nint initial, bool hadFocus) =>
        reported != 0 && reported == current && (hadFocus || reported != initial);
    public void Dispose(){if(disposed)return;disposed=true;if(mouseHook!=0)NativeSurfaceInterop.UnhookWindowsHookEx(mouseHook);if(eventHook!=0)NativeSurfaceInterop.UnhookWinEvent(eventHook);mouseHook=eventHook=0;GC.KeepAlive(mouse);GC.KeepAlive(foreground);}
}
