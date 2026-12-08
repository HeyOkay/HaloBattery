using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

public sealed class ProviderEnablementParityTests
{
    [Fact]
    public async Task DisabledFamilyDoesNoIoAndReenableUsesSameInstance()
    {
        var provider=new Immediate("family","one",71);
        using var c=new PollingCoordinator([new(provider)]);
        Assert.Equal(1,c.SetProviderEnabled("family",false));
        Assert.False(c.IsProviderEnabled("family"));
        Assert.Empty((await c.PollOnceAsync(force:true)).Statuses);Assert.Equal(0,provider.Calls);
        Assert.Equal(1,c.SetProviderEnabled("family",true));
        var result=await c.PollOnceAsync(force:true);
        Assert.Equal(71,Assert.Single(result.Statuses).Level);Assert.Equal(1,provider.Calls);
        Assert.Equal("family",result.ProviderNamesByDeviceKey["one"]);
    }
    [Fact]
    public async Task OneFamilySwitchControlsEveryInstanceWithThatName()
    {
        var values=Enumerable.Range(0,3).Select(i=>new Immediate("jbl","slot"+i,50)).ToArray();
        using var c=new PollingCoordinator(values.Select(p=>new PollRegistration(p)));
        Assert.Equal(3,c.SetProviderEnabled("jbl",false));
        Assert.Empty((await c.PollOnceAsync(true)).Statuses);Assert.All(values,p=>Assert.Equal(0,p.Calls));
        c.SetProviderEnabled("jbl",true);Assert.Equal(3,(await c.PollOnceAsync(true)).Statuses.Count);
        Assert.All(values,p=>Assert.Equal(1,p.Calls));
    }
    [Fact]
    public async Task DisableReenableRetainsBlockedNativeLeaseAndDiscardsOldResult()
    {
        var provider=new Blocked();using var c=new PollingCoordinator([new(provider)]);
        try
        {
            var pending=c.PollOnceAsync(true);await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            c.SetProviderEnabled("blocked",false);c.SetProviderEnabled("blocked",true);
            Assert.Empty((await c.PollOnceAsync(true)).Statuses);Assert.Equal(1,provider.Calls);
            await provider.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(c.Snapshot.Errors);Assert.Empty(c.Snapshot.Statuses);
            provider.Release.TrySetResult([new("old","Late",99,Source:"different_protocol")]);
            var next=await WaitForPoll(c,()=>provider.Calls>=2);
            Assert.Equal(50,Assert.Single(next.Statuses).Level);Assert.DoesNotContain(next.Statuses,p=>p.Key=="old");
        }
        finally {provider.Release.TrySetResult([]);}
    }
    [Fact]
    public async Task DisableReenableRejectsLateBackgroundPublicationUntilOldWatchReturns()
    {
        var provider=new Watched();using var c=new PollingCoordinator([new(provider)]);
        try
        {
            var pending=c.PollOnceAsync(true);await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            provider.PublishFirst!(new([new("old","Old",5)],new HashSet<string>{"old"}));await pending.WaitAsync(TimeSpan.FromSeconds(5));
            c.SetProviderEnabled("watched",false);c.SetProviderEnabled("watched",true);
            provider.PublishFirst(new([new("late","Late",99)],new HashSet<string>{"late"}));
            Assert.Empty(c.Snapshot.Statuses);Assert.Empty((await c.PollOnceAsync(true)).Statuses);Assert.Equal(1,provider.Calls);
            provider.Release.TrySetResult();
            var next=await WaitForPoll(c,()=>provider.Calls>=2);
            Assert.Equal("new",Assert.Single(next.Statuses).Key);Assert.Empty(next.Errors);
        }
        finally {provider.Release.TrySetResult();}
    }
    [Fact]
    public async Task DisablingBlockedProviderDoesNotPreventIndependentPeer()
    {
        var blocked=new Blocked();var peer=new Immediate("peer","peer-key",65);
        using var c=new PollingCoordinator([new(blocked),new(peer)]);
        try
        {
            var pending=c.PollOnceAsync(true);await blocked.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            c.SetProviderEnabled("blocked",false);await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("peer-key",Assert.Single(c.Snapshot.Statuses).Key);
            Assert.Equal(1,peer.Calls);Assert.Empty(c.Snapshot.Errors);
        }
        finally {blocked.Release.TrySetResult([]);}
    }
    [Fact]
    public async Task OwnerIsProviderIdentityAndPriorSnapshotMapRemainsImmutable()
    {
        var first=new Immediate("first-family","shared",10);var last=new Immediate("last-family","shared",70);
        using var c=new PollingCoordinator([new(first),new(last)]);
        var before=await c.PollOnceAsync(true);Assert.Equal("last-family",before.ProviderNamesByDeviceKey["shared"]);
        Assert.Throws<NotSupportedException>(()=>((IDictionary<string,string>)before.ProviderNamesByDeviceKey).Add("other","bad"));
        c.SetProviderEnabled("last-family",false);Assert.Equal("first-family",c.Snapshot.ProviderNamesByDeviceKey["shared"]);
        Assert.Equal("last-family",before.ProviderNamesByDeviceKey["shared"]);
        c.SetProviderEnabled("first-family",false);Assert.Empty(c.Snapshot.ProviderNamesByDeviceKey);
        Assert.Equal("different_protocol",Assert.Single(before.Statuses,p=>p.Level==10).Source);
    }
    [Fact]
    public void UnknownFamilyIsNotInventedByCoordinator()
    {using var c=new PollingCoordinator([]);Assert.Equal(0,c.SetProviderEnabled("not-registered",false));Assert.False(c.IsProviderEnabled("not-registered"));}
    private static async Task<PollSnapshot> WaitForPoll(PollingCoordinator c,Func<bool> ready)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while(true){var snapshot=await c.PollOnceAsync(true,deadline.Token);if(ready() && snapshot.Statuses.Count>0)return snapshot;await Task.Delay(10,deadline.Token);}
    }
    private sealed class Immediate(string name,string key,int level):IDeviceProvider
    {
        public string Name=>name;public int Calls;public IReadOnlyList<string> Diagnostics=>[];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken=default)
        {cancellationToken.ThrowIfCancellationRequested();Interlocked.Increment(ref Calls);return Task.FromResult<IReadOnlyList<DeviceStatus>>([new(key,key,level,Source:"different_protocol")]);}
    }
    private sealed class Blocked:IDeviceProvider
    {
        public string Name=>"blocked";public int Calls;public IReadOnlyList<string> Diagnostics=>[];
        public readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously),Cancelled=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<IReadOnlyList<DeviceStatus>> Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken=default)
        {
            if(Interlocked.Increment(ref Calls)>1)return [new("new","New",50)];
            using var registration=cancellationToken.Register(()=>Cancelled.TrySetResult());Started.TrySetResult();return await Release.Task;
        }
    }
    private sealed class Watched:IBackgroundDeviceProvider
    {
        public string Name=>"watched";public int Calls;public IReadOnlyList<string> Diagnostics=>[];
        public readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously),Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action<BackgroundDeviceUpdate>? PublishFirst;
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Must use watcher");
        public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish,CancellationToken cancellationToken)
        {
            if(Interlocked.Increment(ref Calls)==1){PublishFirst=publish;Started.TrySetResult();await Release.Task;return;}
            publish(new([new("new","New",50)],new HashSet<string>{"new"}));await Task.Delay(Timeout.Infinite,cancellationToken);
        }
    }
}
