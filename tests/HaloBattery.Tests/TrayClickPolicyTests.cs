using HaloBattery.Tray.Shell;
namespace HaloBattery.Tests;
public sealed class TrayClickPolicyTests
{
 [Fact]public void ClicksAfterIdleStartANewSequenceAndRespectSystemInterval()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,100,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,101,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,5100,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,5120,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,5621,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x202,6121,500));
 }
 [Fact]public void CancelledGestureBreaksDoubleClickOnTheSameDevice()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,100,500));
  p.Reset();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,200,500));
 }
 [Theory]
 [InlineData("a",5100)]
 [InlineData("b",200)]
 public void StaleOrUnrelatedDoubleClickMessageCannotOpenSettings(string key,long time)
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,100,500));
  Assert.Equal(TrayClickAction.None,p.Handle(key,0x203,time,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle(key,0x202,time+10,500));
 }
 [Fact]public void NextPhysicalPressSurvivesMissingDoubleClickRelease()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x203,100,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,5200,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,5250,500));
 }
 [Fact]public void ExactDoubleClickSequenceOpensSettingsAndSuppressesTrailingRelease()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,0,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,20,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,20,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x203,130,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x202,150,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,150,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,800,500));
 }
 [Fact]public void BackendsWithTwoReleasesStillMatchPython()
 {
  var p=new TrayClickPolicy();Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,0,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x202,300,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,300,500));
 }
 [Fact]public void DifferentDevicesAndExpiredWindowDoNotDoubleClick()
 {
  var p=new TrayClickPolicy();Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,0,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("b",0x202,100,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("b",0x202,700,500));
 }
 [Fact]public void SelectOnlyAndKeyboardActivationAreHandled()
 {
  var p=new TrayClickPolicy();Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x400,0,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x400,250,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("b",0x401,400,500));
 }
 [Fact]public void DelayedPairedSelectCannotToggleTheNewFlyoutClosed()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,0,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,20,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,2500,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,3000,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,3020,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,6000,500));
 }
 [Fact]public void PairedSelectIsConsumedOnlyOnceAndSelectOnlyFallbackRemains()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,0,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,2500,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x400,2600,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x400,2800,500));
 }
 [Theory][InlineData(0x201u)][InlineData(0x204u)][InlineData(0x205u)]
 [InlineData(0x206u)][InlineData(0x7bu)][InlineData(0x401u)]
 public void NewPhysicalOrContextOrKeyboardInputClearsPendingPair(uint message)
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,0,500));
  p.Handle("a",message,2000,500);
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x400,2500,500));
 }
 [Fact]public void ExplicitDoubleClickStillSuppressesDelayedTrailingReleaseAndSelect()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,20,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,2500,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x203,130,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x202,150,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,5000,500));
 }
 [Theory]
 [InlineData(0xfffffff0u,0x100000020L,0xfffffff0L)]
 [InlineData(0xfffffff0u,0x200000020L,0x1fffffff0L)]
 [InlineData(0x80000010u,0x80000020L,0x80000010L)]
 [InlineData(0x10u,0x100000020L,0x100000010L)]
 public void QueuedMessageTimeUnwrapsSignedValuesAndFortyNineDayBoundary(uint message,long current,long expected) =>
  Assert.Equal(expected,TrayClickPolicy.UnwrapMessageTime(unchecked((int)message),current));
 [Fact]public void QueuedDoubleReleaseRemainsDoubleClickAfterSlowUiConstruction()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,TrayClickPolicy.UnwrapMessageTime(100,100),500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x202,TrayClickPolicy.UnwrapMessageTime(300,3000),500));
 }
 [Fact]public void DoubleClickTrailingReleaseSuppressionDoesNotConsumeAnotherIconsClick()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x203,100,500));
  Assert.Equal(TrayClickAction.None,p.Handle("b",0x201,200,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("b",0x202,220,500));
  Assert.Equal(TrayClickAction.None,p.Handle("b",0x400,220,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x202,240,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,240,500));
 }
 [Theory]
 [InlineData(0x204u)][InlineData(0x205u)][InlineData(0x206u)]
 [InlineData(0x7bu)][InlineData(0x401u)]
 public void ContextRightOrKeyboardInputBreaksOldDoubleReleaseSequence(uint message)
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,0,500));
  p.Handle("a",message,100,500);
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,150,500));
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,200,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,200,500));
 }
 [Theory]
 [InlineData(0x204u)][InlineData(0x205u)][InlineData(0x206u)]
 [InlineData(0x7bu)][InlineData(0x401u)]
 public void ContextRightOrKeyboardInputClearsAbandonedDoubleClickReleaseSuppression(uint message)
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x203,0,500));
  p.Handle("a",message,100,500);
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,200,500));
 }
 [Fact]
 public void LeftDownStillPreservesDoubleReleaseFallback()
 {
  var p=new TrayClickPolicy();
  Assert.Equal(TrayClickAction.Flyout,p.Handle("a",0x202,0,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x400,0,500));
  Assert.Equal(TrayClickAction.None,p.Handle("a",0x201,100,500));
  Assert.Equal(TrayClickAction.Settings,p.Handle("a",0x202,200,500));
 }
}
