using Windows.Graphics;
namespace HaloBattery.Settings;
internal sealed record StockMenuOwnerVisibilitySnapshot(RectInt32 Bounds,long ExtendedStyle,bool Visible,bool HasLayeredAlpha,byte Alpha,uint AlphaFlags)
{
 public bool CannotCoverScreen => !Visible || (Bounds.Width<=1&&Bounds.Height<=1) || ((ExtendedStyle&0x80000)!=0&&HasLayeredAlpha&&(AlphaFlags&2)!=0&&Alpha==0);
}
internal sealed record CustomMenuLevelDiagnostics(string Id,nint Hwnd,string Title,RectInt32 VisibleBounds,ShellSurfaceDiagnostics Surface,DayEntryDiagnostics Animation,int DividerCount,double DividerPhysicalThickness,bool DividerSharesContour,bool ContourBrushShared,bool NativeFrameDisabled,bool RenameHasFocus);
