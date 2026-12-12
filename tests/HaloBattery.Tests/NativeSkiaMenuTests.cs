using HaloBattery.Core.Presentation;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class NativeSkiaMenuTests
{
    [Theory]
    [InlineData(960,1080,860,769)]
    [InlineData(0,540,15,392)]
    [InlineData(1920,540,1705,392)]
    [InlineData(960,0,860,15)]
    public void RootUsesAuthoritativeWorkEdgeAndFifteenPixelGapAt125Percent(int x,int y,int expectedX,int expectedY)
    {
        var rect=NativeMenuGeometry.Root(new TrayAnchor(x,y,x,y),new(0,0,1920,1080),200,296,1.25f);
        Assert.Equal(expectedX,rect.Left);Assert.Equal(expectedY,rect.Top);
    }
    [Fact]
    public void ChildFlipsLeftAndStaysInsideNegativeCoordinateWorkArea()
    {
        var rect=NativeMenuGeometry.Child(new(-400,20,-200,300),new(-1920,0,0,1080),80,300,400,1.25f);
        Assert.Equal(-698,rect.Left);Assert.Equal(115,rect.Top);Assert.Equal(300,rect.Width);Assert.Equal(400,rect.Height);
    }
    [Fact]
    public void TaskbarEdgeWinsOverCloserSideAtMonitorCorner()
    {
        var rect=NativeMenuGeometry.Root(new(5,1080,25,1100),new(0,0,1920,1080),200,296,1.25f,TrayTaskbarEdge.Bottom);
        Assert.Equal(15,rect.Left);Assert.Equal(769,rect.Top);
    }
    [Fact]
    public void TinyWorkAreaStillProducesRepresentableChildGeometry()
    {
        var rect=NativeMenuGeometry.Child(new(0,0,1,1),new(0,0,10,10),0,300,400,1.25f);
        Assert.InRange(rect.Width,1,10);Assert.InRange(rect.Height,1,10);
        Assert.InRange(rect.Left,0,9);Assert.InRange(rect.Top,0,9);
    }
    [Fact]
    public void UnicodeEditDeletesWholeEmojiAndCombiningCluster()
    {
        var edit=new NativeInlineEdit("A\U0001f600e\u0301");edit.MoveTo(edit.Text.Length,false);edit.Delete(true);
        Assert.Equal("A\U0001f600",edit.Text);edit.Delete(true);Assert.Equal("A",edit.Text);
        edit.MoveTo(0,false);edit.Delete(false);Assert.Equal("",edit.Text);
    }
    [Fact]
    public void UnicodeSelectionReplacementAndReverseSelectionPreserveBoundaries()
    {
        var edit=new NativeInlineEdit("device");edit.Insert("мышь");Assert.Equal("мышь",edit.Text);
        edit.Move(-1,true);edit.Move(-1,true);Assert.Equal("шь",edit.Selection);
        edit.Insert("\U0001f3ae");Assert.Equal("мы\U0001f3ae",edit.Text);Assert.Equal(edit.Text.Length,edit.Caret);
    }
    [Fact]
    public void CollapsingSelectionDoesNotDeleteOrSkipGrapheme()
    {
        var edit=new NativeInlineEdit("a\U0001f600z");edit.Move(1,false);Assert.Equal(edit.Text.Length,edit.Caret);
        edit.SelectAll();edit.Move(-1,false);Assert.Equal(0,edit.Caret);Assert.Equal(0,edit.SelectionLength);
    }
    [Fact]
    public void StaleHoverTimerCannotOpenReplacementBeforeItsOwnDeadline()
    {
        long clock=0;var state=new NativeMenuHoverState(()=>clock);var owner=new object();int invoked=0;
        state.Schedule(owner,1,()=>invoked=1);clock=150;state.Schedule(owner,2,()=>invoked=2);
        clock=200;Assert.Null(state.Take(owner));Assert.Equal(150,state.RemainingMs);
        clock=350;state.Take(owner)?.Invoke();Assert.Equal(2,invoked);Assert.Null(state.Take(owner));
    }
    [Fact]
    public void CancelAndForeignLevelRejectQueuedHoverTimer()
    {
        long clock=0;var state=new NativeMenuHoverState(()=>clock);var first=new object();var child=new object();
        state.Schedule(first,null,()=>throw new Exception("retired callback"));state.Cancel();clock=300;Assert.Null(state.Take(first));
        state.Schedule(child,0,()=>{});clock=500;Assert.Null(state.Take(first));Assert.NotNull(state.Take(child));
    }
    [Theory]
    [InlineData(false,36)]
    [InlineData(true,0)]
    public void EntryAndExitUseAcceptedMotionAndInterruptedEntryDoesNotJump(bool fadeOnly,double translation)
    {
        Assert.Equal(250,NativeSurfaceMotion.EntryMs);Assert.Equal(167,NativeSurfaceMotion.ExitMs);
        var start=NativeSurfaceMotion.Evaluate(true,fadeOnly,0);Assert.Equal(0,start.Opacity);Assert.Equal(translation,start.TranslationDip);
        var entered=NativeSurfaceMotion.Evaluate(true,fadeOnly,1);Assert.Equal(1,entered.Opacity);Assert.Equal(0,entered.TranslationDip);
        var partial=NativeSurfaceMotion.Evaluate(true,fadeOnly,.23);var interrupted=NativeSurfaceMotion.Evaluate(false,fadeOnly,0,partial.Opacity,partial.TranslationDip);
        Assert.Equal(partial,interrupted);var hidden=NativeSurfaceMotion.Evaluate(false,fadeOnly,1,partial.Opacity,partial.TranslationDip);Assert.Equal(0,hidden.Opacity);Assert.Equal(translation,hidden.TranslationDip);
    }
    [Fact]
    public void OverflowKeyboardSelectionRevealsBottomAndReturnsToHeader()
    {
        float bottom=NativeMenuScroll.EnsureVisible(0,400,3200,3100,3130);Assert.Equal(2734,bottom);
        float header=NativeMenuScroll.EnsureVisible(bottom,400,3200,8,30);Assert.Equal(4,header);
        Assert.Equal(0,NativeMenuScroll.EnsureVisible(0,400,200,170,200));
        Assert.Equal(2800,NativeMenuScroll.EnsureVisible(0,400,3200,3190,3250));
    }
}
