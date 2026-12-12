using System.Collections.Concurrent;
using HaloBattery.Core.Providers.Vendors;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class DjiQueueFactory:IDjiUsbSessionFactory
{
    private readonly BlockingCollection<object> queue=new();
    public bool Available=>true;
    public Exception? OpenFailure {get;set;}
    public Action? AfterOpen {get;set;}
    public Action? AfterDataRead {get;set;}
    public Action? AfterClose {get;set;}
    public ManualResetEventSlim Idle {get;}=new();
    public ConcurrentBag<int> ReadThreads {get;}=[];
    public int OpenAttempts,Opens,Closes,Reads;
    public IDjiUsbSession Open(){Interlocked.Increment(ref OpenAttempts);if(OpenFailure is not null)throw OpenFailure;Interlocked.Increment(ref Opens);AfterOpen?.Invoke();return new Session(this);}
    public void Send(params byte[][] chunks){Idle.Reset();foreach(var c in chunks)queue.Add(c);}
    public void Fail(Exception error){Idle.Reset();queue.Add(error);}
    public async Task Settle()=>Assert.True(await Task.Run(()=>Idle.Wait(TimeSpan.FromSeconds(3))),"Fake DJI worker never drained its queue.");
    private sealed class Session(DjiQueueFactory owner):IDjiUsbSession
    {
        private bool disposed;
        public byte[] Read(byte endpoint,int length,int timeoutMilliseconds)
        {
            Assert.False(disposed);Assert.Equal(0x86,endpoint);Assert.Equal(4096,length);Assert.Equal(1000,timeoutMilliseconds);Interlocked.Increment(ref owner.Reads);owner.ReadThreads.Add(Environment.CurrentManagedThreadId);
            if(!owner.queue.TryTake(out var item)){owner.Idle.Set();if(!owner.queue.TryTake(out item,10))return [];}
            if(item is Exception error)throw error;
            owner.AfterDataRead?.Invoke();return ((byte[])item).ToArray();
        }
        public void Dispose(){Assert.False(disposed);disposed=true;Interlocked.Increment(ref owner.Closes);owner.AfterClose?.Invoke();}
    }
}
