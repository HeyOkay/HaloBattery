using Microsoft.UI.Xaml;
using Windows.Graphics;
namespace HaloBattery.Settings;

// Read-only evidence of the preserved reference animation and shared shell.
internal static class ReferenceCardAnimation
{
    internal const int OpenDurationMs = 250, CloseDurationMs = 167;
    internal const double OffsetDip = 36, ShadowElevationDip = 0;
    internal const string OpenCubicBezier = "0,0,0,1", CloseCubicBezier = "1,0,1,1";
}
internal sealed record DayEntryDiagnostics(bool UnifiedRoot, bool NativeFrameDisabled, bool Playing, bool Completed,
    int DurationMs, double OffsetDip, double StartOpacity, int GrainTilePixels, int GrainTileCount, double GrainOpacity,
    double ShadowElevationDip, int MaterialConnections, int ThemeUpdates, bool CloseCompleted, int CloseDurationMs,
    double CurrentOpacity, double MotionOffsetX, double MotionOffsetY, bool Showing);
internal sealed record DayReferencePresentation(double Width, double Height, double ContourThicknessDip,
    double CornerRadiusDip, Thickness LayoutMargin, Thickness SummaryMargin, Thickness LegendMargin,
    string RegularFont, string MediumFont, double NameSize, double RemainingSize, double StatusSize,
    double NumberSize, double PercentSize, double TodaySize, double InfoTitleSize, double InfoBodySize,
    string Foreground, string Secondary, string Grid, string Battery, string Charging, double GapDip,
    string Contour, bool HasDivider, bool HasGrain);
internal sealed record DayPresentationSmoke(DayEntryDiagnostics Entry, bool SharedDividerBorderBrush,
    double DividerY, double TodayY, double DividerPhysicalThickness, bool NativeAcrylicActive,
    RectInt32 VisibleBounds, DayReferencePresentation Reference)
{
    public ShellSurfaceDiagnostics? Surface { get; init; }
}
internal sealed record ShellMaterialDiagnostics(bool AcrylicActive, string Kind, string TintColor, double TintOpacity,
    double LuminosityOpacity, string FallbackColor, int Connections, int ThemeUpdates);
internal sealed record ShellDropShadowDiagnostics(bool Active, double BlurRadiusDip, double OffsetX,
    double OffsetY, double OffsetZ, string Color, double Opacity, double MaskCornerRadiusDip, double Width, double Height);
internal sealed record ShellSurfaceDiagnostics(double CornerRadiusDip, string ContourColor,
    double BorderThicknessDip, double BorderPhysicalThickness, Thickness Padding, bool FadeOnly,
    ShellMaterialDiagnostics Material, ShellDropShadowDiagnostics Shadow)
{
 public ShellGrainDiagnostics? Grain {get;init;}
 public bool NativeViewportApplied {get;init;}
 public Windows.Foundation.Rect? WorkAreaClip {get;init;}
}
