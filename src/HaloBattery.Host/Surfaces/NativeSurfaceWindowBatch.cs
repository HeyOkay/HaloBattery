using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HaloBattery.Host.Surfaces;

internal readonly record struct NativeSurfaceLayerPosition(nint Window,NativeSurfaceInterop.RECT Bounds);
internal readonly record struct NativeSurfaceWindowPlacement(nint Window,nint InsertAfter,NativeSurfaceInterop.RECT Bounds,uint Flags);

/// <summary>One USER transaction for same-parent top-level geometry and Z order.
/// This does not make independent ULW/SLWA alpha or DWM composition atomic.</summary>
internal static class NativeSurfaceWindowBatch
{
    internal const uint NoActivate=0x10,NoOwnerZOrder=0x200,Show=0x40,Hide=0x80,NoMoveOrSize=3;
    internal interface IApi
    {
        nint Begin(int count);
        nint Defer(nint batch,NativeSurfaceWindowPlacement placement);
        bool End(nint batch);
    }
    private sealed class UserApi:IApi
    {
        public nint Begin(int count)=>NativeSurfaceInterop.BeginDeferWindowPos(count);
        public nint Defer(nint batch,NativeSurfaceWindowPlacement p)=>NativeSurfaceInterop.DeferWindowPos(batch,p.Window,p.InsertAfter,p.Bounds.Left,p.Bounds.Top,p.Bounds.Width,p.Bounds.Height,p.Flags);
        public bool End(nint batch)=>NativeSurfaceInterop.EndDeferWindowPos(batch);
    }
    private static readonly IApi user=new UserApi();
    internal static NativeSurfaceWindowPlacement[] Plan(IReadOnlyList<NativeSurfaceLayerPosition> bottomToTop,nint above,uint additionalFlags=0)
    {
        var plan=new NativeSurfaceWindowPlacement[bottomToTop.Count];
        for(int i=bottomToTop.Count-1,j=0;i>=0;i--,j++)
        {
            var layer=bottomToTop[i];if(layer.Window==0)throw new ArgumentException("A live batch cannot contain a null HWND.",nameof(bottomToTop));
            plan[j]=new(layer.Window,above,layer.Bounds,NoActivate|NoOwnerZOrder|additionalFlags);above=layer.Window;
        }
        return plan;
    }
    internal static void Commit(IReadOnlyList<NativeSurfaceWindowPlacement> placements,IApi? api=null)
    {
        if(placements.Count==0)return;api??=user;
        nint batch=api.Begin(placements.Count);if(batch==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        foreach(var placement in placements)
        {
            batch=api.Defer(batch,placement);
            // USER frees/invalidates the HDWP on failure. Never End a failed
            // transaction or fall back to individual visible window updates.
            if(batch==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        if(!api.End(batch))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}
