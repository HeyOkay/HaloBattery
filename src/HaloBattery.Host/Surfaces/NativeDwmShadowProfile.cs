using System.Text.Json.Nodes;

namespace HaloBattery.Host.Surfaces;

/// <summary>The shared main-panel visual shadow is owned by the existing DWM
/// backdrop. The third HWND is a transparent lifetime/geometry coordinator,
/// not another source of pixels. Native visual parameters are not authored.</summary>
internal static class NativeDwmShadowProfile
{
    internal const string Backend="DwmBackdrop",CoordinatorRole="TransparentCoordinator";
    internal const byte CoordinatorAlpha=0;
    internal const int CapturePaddingDip=80;
    internal const long CpuBitmapBytes=0;
    internal static NativeSurfaceShadowLayout Footprint(int width,int height,float scale)=>NativeSurfaceShadowLayout.Create(width,height,scale);
    internal static JsonObject Diagnostics(bool enabled,nint visualOwner,nint coordinator)=>new()
    {
        ["Backend"]=enabled?Backend:"None",["Role"]=enabled?CoordinatorRole:"None",
        ["VisualOwnerHwnd"]=enabled?visualOwner.ToInt64():0,["CoordinatorHwnd"]=enabled?coordinator.ToInt64():0,
        ["CpuBitmapBytes"]=CpuBitmapBytes,["CoordinatorAlphaRequested"]=CoordinatorAlpha,
        ["CapturePaddingDip"]=enabled?CapturePaddingDip:0,["FootprintIsVisualRadius"]=false,
        ["SigmaPhysical"]=null,["ColorAlpha"]=null,["OffsetDip"]=null,
        ["Reference"]="1.18.0 native context-menu DWM shadow; shared by Day and all main menu levels",
        ["FadeVerifiedByThisDiagnostic"]=false,["Limitation"]="System-owned visual profile and SLWA shadow fading require composited capture; HWND/API state is not presentation proof."
    };
}
