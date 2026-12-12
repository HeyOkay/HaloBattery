using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class TrayShellRecoveryTests
{
    private static TrayShellMetrics Metrics(uint dpi) => new(dpi, (int)(16*dpi/96), 10, 20, "fake");

    [Theory]
    [InlineData(0x001Au)] // WM_SETTINGCHANGE
    [InlineData(0x007Eu)] // WM_DISPLAYCHANGE
    [InlineData(0x02E0u)] // WM_DPICHANGED
    public void TaskbarMetricsInvalidateEvenIfHiddenOwnerDpiDidNotChange(uint message)
    {
        var lifecycle=new TrayLifecycle(0xC123);
        Assert.Equal(TrayLifecycleAction.Redraw,lifecycle.Message(message));
        Assert.Equal(TrayLifecycleAction.ExplorerRestarted,lifecycle.Message(0xC123));
        Assert.Equal(TrayLifecycleAction.None,lifecycle.Message(0));
    }

    [Fact]
    public void MissingExplorerNeverSuppliesInvented96DpiAndLateMetricsAreRestored()
    {
        int reads=0;var restored=new List<TrayShellMetrics>();
        using var recovery=new TrayShellRecovery(()=>++reads<=2?null:Metrics(120),m=>{restored.Add(m);return true;});
        recovery.Request(0);
        Assert.True(recovery.Tick(0));Assert.True(recovery.Tick(250));
        Assert.Empty(restored);
        recovery.Tick(500);recovery.Tick(750);recovery.Tick(1000);
        Assert.False(recovery.Pending);
        Assert.All(restored,m=>{Assert.Equal(120u,m.Dpi);Assert.Equal(20,m.Pixels);});
    }

    [Fact]
    public void SuccessfulEarlyAddDoesNotHideLateDpiChangeDuringShellBroadcast()
    {
        uint dpi=96;var actual=new List<uint>();
        using var recovery=new TrayShellRecovery(()=>Metrics(dpi),m=>{actual.Add(m.Dpi);return true;});
        recovery.Request(0);recovery.Tick(0);
        Assert.True(recovery.Pending); // Shell can still be resizing its taskbar.
        dpi=120;recovery.Tick(250);recovery.Tick(500);recovery.Tick(750);recovery.Tick(1000);
        Assert.False(recovery.Pending);Assert.Equal(new uint[]{96,120,120,120,120},actual);
        Assert.False(recovery.Tick(2000));
    }

    [Fact]
    public void ExplorerAppearingLateGetsItsOwnMetricSettlingWindow()
    {
        TrayShellMetrics? metrics=null;uint lastDpi=0;
        using var recovery=new TrayShellRecovery(()=>metrics,m=>{lastDpi=m.Dpi;return true;});
        recovery.Request(0);
        for(int time=0;time<1500;time+=250)recovery.Tick(time);
        metrics=Metrics(96);recovery.Tick(1500);recovery.Tick(1750);
        Assert.True(recovery.Pending);
        metrics=Metrics(120);recovery.Tick(2000);recovery.Tick(2250);Assert.True(recovery.Pending);
        recovery.Tick(2500);Assert.False(recovery.Pending);Assert.Equal(120u,lastDpi);
    }

    [Fact]
    public void MissingShellBacksOffWithoutGivingUpAndRecoversAfterOldFiveSecondLimit()
    {
        int reads=0,restores=0;
        using var recovery=new TrayShellRecovery(()=>{reads++;return null;},_=>{restores++;return false;});
        recovery.Request(100);
        Assert.False(recovery.Tick(99));Assert.True(recovery.Tick(100));Assert.False(recovery.Tick(101));
        for(int i=1;i<TrayShellRecovery.MaximumAttempts;i++)recovery.Tick(100+i*TrayShellRecovery.RetryMilliseconds);
        Assert.True(recovery.Pending);Assert.Equal(TrayShellRecovery.MaximumAttempts,reads);Assert.Equal(0,restores);
        Assert.False(recovery.Tick(5100)); // Fast attempts are followed by a1second backoff.
        Assert.True(recovery.Tick(5850));
        Assert.True(recovery.Pending);Assert.Equal(TrayShellRecovery.MaximumAttempts+1,reads);
        recovery.Dispose();Assert.False(recovery.Tick(long.MaxValue));
    }
    [Fact]
    public void ShellReturningAfterThirtySecondsIsStillRestoredAndRepeatedBroadcastRestartsAdmission()
    {
        TrayShellMetrics? metrics=null;int restores=0;
        using var recovery=new TrayShellRecovery(()=>metrics,_=>{restores++;return true;});
        recovery.Request(0);
        for(int now=0;now<30000;now+=250) recovery.Tick(now);
        Assert.True(recovery.Pending);Assert.Equal(0,restores);
        metrics=Metrics(120);
        recovery.Request(30000);recovery.Tick(30000);
        Assert.True(recovery.Pending);Assert.Equal(1,restores);
        recovery.Tick(30500);recovery.Tick(31000);
        Assert.False(recovery.Pending);Assert.True(restores>=2);
    }

    [Fact]
    public void RestoreExceptionRetriesAndDisposeCancelsEveryFutureCallback()
    {
        int restores=0,errors=0;
        var recovery=new TrayShellRecovery(()=>Metrics(144),_=>{if(++restores==1)throw new IOException("Explorer race");return true;},_=>errors++);
        recovery.Request(0);recovery.Tick(0);recovery.Tick(250);
        Assert.Equal(1,errors);Assert.Equal(2,restores);
        recovery.Dispose();recovery.Request(500);Assert.False(recovery.Tick(500));Assert.Equal(2,restores);
    }

    [Fact]
    public void FailedVersionRecoveryRetainsIdentityAndAnimationImageUpdatesResume()
    {
        var shell=new FakeShell();using var icons=new TrayIconManager(shell);
        Assert.True(icons.Update("charging","Keyboard46%",1));var identity=Assert.Single(icons.Entries);
        icons.ExplorerRestarted();shell.RejectVersions=1;
        using var recovery=new TrayShellRecovery(()=>Metrics(120),_=>icons.Update("charging","Keyboard46%",2));
        recovery.Request(0);recovery.Tick(0);Assert.Equal(0,icons.RegisteredCount);
        recovery.Tick(250);Assert.Equal(1,icons.RegisteredCount);
        recovery.Tick(500);recovery.Tick(750);recovery.Tick(1000);Assert.False(recovery.Pending);
        Assert.Equal(identity.Id,Assert.Single(icons.Entries).Id);Assert.Equal(identity.Guid,Assert.Single(icons.Entries).Guid);
        Assert.True(icons.UpdateImage("charging",3));Assert.True(icons.UpdateImage("charging",4));
        Assert.Equal(new nint[]{3,4},shell.Calls.TakeLast(2).Select(c=>c.Icon));
        Assert.All(shell.Calls.TakeLast(2),c=>Assert.Equal(TrayOperation.Image,c.Operation));
        Assert.Equal("Keyboard46%",Assert.Single(icons.Entries).Tooltip);
    }

    private sealed class FakeShell : ITrayShellApi
    {
        internal int RejectVersions;
        internal readonly List<(TrayOperation Operation,nint Icon)> Calls=[];
        public bool Notify(TrayOperation operation,TrayEntry entry,nint icon=0,string title="",string body="")
        {
            Calls.Add((operation,icon));
            if(operation==TrayOperation.SetVersion&&RejectVersions>0){RejectVersions--;return false;}
            return true;
        }
    }
}
