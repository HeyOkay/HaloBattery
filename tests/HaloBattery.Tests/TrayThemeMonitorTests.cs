using System.Collections.Concurrent;
using HaloBattery.Tray.Shell;
namespace HaloBattery.Tests;

public sealed class TrayThemeMonitorTests
{
    [Fact]
    public void UnchangedSamplesNeverDispatchAndRapidChangesCoalesceToLatest()
    {
        bool current=false, detected=false;
        var queue=new Queue<Action>();var applied=new List<bool>();
        using var monitor=new TrayThemeMonitor(_=>detected,_=>false,()=>current,queue.Enqueue,value=>{current=value;applied.Add(value);});
        monitor.ReadNow("auto");
        for(int i=0;i<20;i++)monitor.Sample();
        Assert.Empty(queue);
        detected=true;monitor.Sample();monitor.Sample();Assert.Single(queue);
        detected=false;monitor.Sample();queue.Dequeue()();Assert.Empty(applied);
        detected=true;monitor.Sample();monitor.Sample();Assert.Single(queue);
        queue.Dequeue()();Assert.True(current);Assert.Equal(new[]{true},applied);
        monitor.Sample();Assert.Empty(queue);
    }

    [Fact]
    public void OldAutomaticResultCannotOverrideNewFixedColor()
    {
        bool current=false, detected=false;
        var queue=new Queue<Action>();var applied=new List<bool>();
        bool Detect(string? mode)=>mode=="white"?false:mode=="black"?true:detected;
        using var monitor=new TrayThemeMonitor(Detect,_=>true,()=>current,queue.Enqueue,value=>{current=value;applied.Add(value);});
        current=monitor.ReadNow("auto");detected=true;monitor.Sample();Assert.Single(queue);
        current=monitor.ReadNow("white");queue.Dequeue()();Assert.False(current);Assert.Empty(applied);
        monitor.Sample();Assert.Empty(queue);
        current=monitor.ReadNow("black");monitor.Sample();Assert.True(current);Assert.Empty(queue);
    }

    [Fact]
    public void QueuedColorIsRejectedAfterDisposal()
    {
        bool current=false;var queue=new Queue<Action>();
        var monitor=new TrayThemeMonitor(_=>true,_=>true,()=>current,queue.Enqueue,value=>current=value);
        monitor.Sample();Assert.Single(queue);monitor.Dispose();queue.Dequeue()();
        Assert.False(current);monitor.Sample();Assert.Empty(queue);
        Assert.Throws<ObjectDisposedException>(()=>monitor.ReadNow("auto"));
    }

    [Fact]
    public async Task DisposalDoesNotBlockOrPublishWhileNativeSampleIsStillInFlight()
    {
        using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
        var queue=new ConcurrentQueue<Action>();
        var monitor=new TrayThemeMonitor(_=>{entered.Set();release.Wait();return true;},_=>true,()=>false,queue.Enqueue,_=>throw new InvalidOperationException("Disposed monitor applied color."));
        try
        {
            monitor.Start();Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            var disposing=Task.Run(monitor.Dispose);
            await disposing.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Empty(queue);
        }
        finally { release.Set();monitor.Dispose();await monitor.Completion.WaitAsync(TimeSpan.FromSeconds(5)); }
        Assert.Empty(queue);
    }
}
