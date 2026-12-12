namespace HaloBattery.Host.Surfaces;

/// <summary>Caller owns HRGN until SetWindowRgn succeeds; USER owns it after.
/// The scoped failure path deletes exactly once, with no finalizer or pool.</summary>
internal sealed class NativeRegionOwnership : IDisposable
{
    private static readonly Action<nint> nativeDelete=handle=>{NativeSurfaceInterop.DeleteObject(handle);};
    private readonly Action<nint> delete;
    private nint handle;
    internal nint Handle=>handle;
    internal NativeRegionOwnership(nint handle,Action<nint>? delete=null){this.handle=handle;this.delete=delete??nativeDelete;}
    internal void TransferToWindow()=>Interlocked.Exchange(ref handle,0);
    public void Dispose(){nint value=Interlocked.Exchange(ref handle,0);if(value!=0)delete(value);}
}
