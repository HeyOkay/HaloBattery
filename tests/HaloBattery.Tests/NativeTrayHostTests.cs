using System.Diagnostics;
using System.Runtime.InteropServices;
using HaloBattery.Core.Rendering;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class NativeTrayHostTests
{
    // Shell registration is fake: these tests never add icons to the real tray.
    // Real native HWND/message-pump/WM_TIMER and HICON lifetimes are exercised.
    private sealed class Shell : ITrayShellApi
    {
        private readonly HashSet<Guid> registered = [];
        internal int RejectVersions, Deletes, WrongThread;
        internal bool ThrowOnDelete;
        private uint thread;
        public bool Notify(TrayOperation operation, TrayEntry entry, nint icon=0, string title="", string body="")
        {
            uint current=GetCurrentThreadId();
            if(thread==0)thread=current;else if(thread!=current)Interlocked.Increment(ref WrongThread);
            if(operation==TrayOperation.Image)return icon!=0&&registered.Contains(entry.Guid);
            if(operation==TrayOperation.Add)return registered.Add(entry.Guid);
            if(operation==TrayOperation.Delete){Deletes++;if(ThrowOnDelete)throw new IOException("Delete failure");return registered.Remove(entry.Guid);}
            if(operation==TrayOperation.SetVersion&&RejectVersions>0){RejectVersions--;return false;}
            return registered.Contains(entry.Guid);
        }
    }
    private static NativeTrayFrameStats WaitFrames(NativeTrayHost host,long minimum)
    {
        var watch=Stopwatch.StartNew();NativeTrayFrameStats stats;
        do {Thread.Sleep(30);stats=host.FrameStats;if(stats.SuccessfulFrames>=minimum)return stats;}
        while(watch.Elapsed<TimeSpan.FromSeconds(4));
        throw new TimeoutException("Native WM_TIMER did not advance frames: "+stats);
    }
    private static SafeHIcon[] Warm(IconAnimationCache cache)
    {
        var frames=new SafeHIcon[IconRenderer.ChargingFrames];var options=new IconRenderOptions(46,Charging:true,Size:20,Kind:"keyboard");
        for(int i=0;i<frames.Length;i++)frames[i]=cache.GetHIconAt(options,i);
        return frames;
    }
    [Fact]
    public void WarmFrameLoopUsesAnotherNativeThreadWithZeroManagedAllocationAndNoTimerDispatch()
    {
        var shell=new Shell();using var renderer=new IconRenderer();using var cache=new IconAnimationCache(renderer);
        using var host=new NativeTrayHost(testShell:shell);int leakedTimers=0;
        host.Message+=(message,_,_)=>{if(message==0x0113)Interlocked.Increment(ref leakedTimers);};
        Assert.True(host.UpdateAnimated("keyboard","46%",Warm(cache)));
        WaitFrames(host,4);host.ResetFrameStatistics();
        var stats=WaitFrames(host,12);
        Assert.NotEqual(GetCurrentThreadId(),stats.ThreadId);
        Assert.Equal(0,stats.FrameAllocatedBytes);Assert.Equal(90,stats.RetainedHIcons);
        Assert.Equal(1,stats.RegisteredIcons);Assert.True(stats.TimerRunning);
        Assert.Equal(0,Volatile.Read(ref leakedTimers));Assert.Equal(0,shell.WrongThread);
        host.SetSuspended(true);long sent=host.FrameStats.SuccessfulFrames;
        Thread.Sleep(180);Assert.Equal(sent,host.FrameStats.SuccessfulFrames);
        host.SetSuspended(false);WaitFrames(host,sent+3);
    }
    [Fact]
    public void NativeLeaseKeepsOriginalIconAliveUntilItIsRemovedWithoutCopyingIt()
    {
        var shell=new Shell();using var renderer=new IconRenderer();using var host=new NativeTrayHost(testShell:shell);
        var icon=renderer.RenderHIcon(new(72,Size:20));
        Assert.True(host.UpdateStatic("mouse","72%",icon));icon.Dispose();
        Assert.Equal(20,icon.Inspect().Width); // Owner still retains this exact original HICON.
        Assert.Equal(1,host.FrameStats.RetainedHIcons);
        host.Remove("mouse");Assert.Equal(0,host.FrameStats.RetainedHIcons);
        Assert.Throws<System.ComponentModel.Win32Exception>(()=>icon.Inspect());
    }
    [Fact]
    public void FailedVersionRebindRetriesAndAnimationContinuesWithoutAnyUiTick()
    {
        var shell=new Shell{RejectVersions=1};using var renderer=new IconRenderer();using var cache=new IconAnimationCache(renderer);
        using var host=new NativeTrayHost(testShell:shell);
        Assert.False(host.UpdateAnimated("keyboard","46%",Warm(cache)));
        var stats=WaitFrames(host,6);
        Assert.Equal(1,stats.RegisteredIcons);Assert.True(stats.RecoveryAttempts>=1);
        Assert.Equal(1,shell.Deletes);
        host.ExplorerRestarted();var prior=host.FrameStats.SuccessfulFrames;
        stats=WaitFrames(host,prior+6);Assert.Equal(1,stats.RegisteredIcons);
        Assert.True(shell.Deletes>=2);Assert.Equal(0,shell.WrongThread);
    }
    [Fact]
    public async Task FullscreenQueriesFromWorkersUseOnlyTheExistingNativeOwner()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        uint owner = host.FrameStats.ThreadId;
        var callers = new System.Collections.Concurrent.ConcurrentBag<uint>();
        var readers = new System.Collections.Concurrent.ConcurrentBag<uint>();
        int uiMessages = 0;
        host.Message += (_, _, _) => Interlocked.Increment(ref uiMessages);
        var requests = Enumerable.Range(0, 12).Select(_ => Task.Run(() =>
        {
            callers.Add(GetCurrentThreadId());
            return host.QueryFullscreenState(() => { readers.Add(GetCurrentThreadId()); return true; });
        })).ToArray();
        var results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.All(results, result => Assert.True(result));
        Assert.Equal(12, readers.Count);
        Assert.All(readers, thread => Assert.Equal(owner, thread));
        Assert.DoesNotContain(owner, callers);
        Assert.Equal(12L, host.FullscreenQueryCount);
        Assert.Equal(owner, host.FullscreenQueryThreadId);
        Assert.Equal(0, uiMessages);
    }

    [Fact]
    public void FullscreenQueryOnOwnerRunsInlineWithoutPostingOrDeadlock()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        uint owner = host.FrameStats.ThreadId, reader = 0;
        bool result = false;
        void Callback(uint message, nuint point, nint packed)
        {
            if (message == TrayWindow.CallbackMessage)
                result = host.QueryFullscreenState(() => { reader = GetCurrentThreadId(); return true; });
        }
        host.Message += Callback;
        try { SendMessageW(host.WindowHandle, TrayWindow.CallbackMessage, 0, (nint)((1u << 16) | 0x0202u)); }
        finally { host.Message -= Callback; }
        Assert.True(result);
        Assert.Equal(owner, reader);
        Assert.Equal(1L, host.FullscreenQueryCount);
        Assert.Equal(owner, host.FullscreenQueryThreadId);
    }

    [Fact]
    public void FullscreenQueryAfterDisposeReturnsFalseWithoutCallingTheReader()
    {
        var host = new NativeTrayHost(testShell: new Shell());
        host.Dispose();
        int nativeCalls = 0;
        Assert.False(host.QueryFullscreenState(() => { nativeCalls++; return true; }));
        Assert.Equal(0, nativeCalls);
        Assert.Equal(0L, host.FullscreenQueryCount);
        Assert.Equal(0u, host.FullscreenQueryThreadId);
        host.Dispose();
    }

    [Fact]
    public void KernelCommandWakeDoesNotConvertFreshMtaCallerToGuiThread()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        uint owner = host.FrameStats.ThreadId;
        bool before = true, after = true; Exception? failure = null;
        var caller = new Thread(() =>
        {
            try
            {
                before = IsGUIThread(false);
                for (int count = 0; count < 128; count++)
                    Assert.True(host.QueryFullscreenState(static () => true));
                host.Dispose();
                after = IsGUIThread(false);
            }
            catch (Exception error) { failure = error; }
        });
        caller.IsBackground = true;
        caller.SetApartmentState(ApartmentState.MTA);
        caller.Start();
        Assert.True(caller.Join(TimeSpan.FromSeconds(5)), "Kernel-woken caller stalled.");
        Assert.Null(failure); Assert.False(before); Assert.False(after);
        Assert.Equal(128L, host.FullscreenQueryCount);
        Assert.Equal(owner, host.FullscreenQueryThreadId);
    }

    [Fact]
    public async Task CoalescedKernelWakeCompletesEveryAcceptedCommandExactlyOnce()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var blocked = StartBlockingCaller(() => host.QueryFullscreenState(() => { entered.Set(); release.Wait(); return true; }));
        var observed = new List<int>();
        Task<bool>[] pending = [];
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(4)));
            pending = Enumerable.Range(0, 8).Select(id => StartBlockingCaller(() => host.QueryFullscreenState(() => { observed.Add(id); return true; }))).ToArray();
            Assert.True(SpinWait.SpinUntil(() => host.PendingCommandCount == 8, TimeSpan.FromSeconds(5)));
        }
        finally { release.Set(); }
        Assert.True(await blocked.WaitAsync(TimeSpan.FromSeconds(4)));
        var result = await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.All(result, value => Assert.True(value));
        Assert.Equal(Enumerable.Range(0, 8), observed.Order());
        Assert.Equal(0, host.PendingCommandCount);
    }

    [Fact]
    public async Task KernelShutdownPreservesAcceptedFifoAndRejectsLateNativeReads()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var blocked = StartBlockingCaller(() => host.QueryFullscreenState(() => { entered.Set(); release.Wait(); return true; }));
        int accepted = 0, late = 0;
        Task<bool>[] pending = [];
        Task? shutdown = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(4)));
            pending = Enumerable.Range(0, 8).Select(_ => StartBlockingCaller(() => host.QueryFullscreenState(() => { accepted++; return true; }))).ToArray();
            Assert.True(SpinWait.SpinUntil(() => host.PendingCommandCount == 8, TimeSpan.FromSeconds(5)));
            shutdown = Task.Factory.StartNew(host.Dispose, CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.True(SpinWait.SpinUntil(() => host.PendingCommandCount == 9, TimeSpan.FromSeconds(5)));
            Assert.False(host.QueryFullscreenState(() => { late++; return true; }));
        }
        finally { release.Set(); }
        Assert.True(await blocked.WaitAsync(TimeSpan.FromSeconds(4)));
        var results = await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.All(results, value => Assert.True(value));
        Assert.NotNull(shutdown); await shutdown!.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(8, accepted); Assert.Equal(0, late); Assert.Equal(0, host.PendingCommandCount);
        host.Dispose();
    }

    // These callers intentionally block until the owner is released. Dedicated workers
    // keep the queue/admission barriers independent of ThreadPool worker injection.
    private static Task<T> StartBlockingCaller<T>(Func<T> operation) =>
        Task.Factory.StartNew(operation, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);

    [Fact]
    public void OwnerPostedQuitIsConsumedByPeekAndRetiresTheWindow()
    {
        var host = new NativeTrayHost(testShell: new Shell()); nint hwnd = host.WindowHandle;
        Assert.True(host.QueryFullscreenState(() => { PostQuitMessage(0); return true; }));
        Assert.True(SpinWait.SpinUntil(() => !host.OwnerThreadAlive, TimeSpan.FromSeconds(4)));
        Assert.False(IsWindowForKernelWake(hwnd));
        int calls = 0;
        Assert.False(host.QueryFullscreenState(() => { calls++; return true; })); Assert.Equal(0, calls);
        host.Dispose();
    }

    [Fact]
    public void UiAdmissionThroughKernelOwnerDoesNotConvertFreshMtaCaller()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        var pending = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        using var routed = new OwnerAffinityDispatcher(action => { pending.Enqueue(action); return true; }, new SynchronizationContext());
        routed.Bind(host.TryInvokeUiEnqueue);
        uint owner = host.FrameStats.ThreadId;
        bool before = true, after = true; int ran = 0; Exception? failure = null;
        var caller = new Thread(() =>
        {
            try
            {
                before = IsGUIThread(false);
                for (int i = 0; i < 128; i++) Assert.True(routed.TryEnqueue(() => ran++));
                after = IsGUIThread(false);
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        caller.SetApartmentState(ApartmentState.MTA); caller.Start();
        Assert.True(caller.Join(TimeSpan.FromSeconds(5))); Assert.Null(failure);
        Assert.False(before); Assert.False(after); Assert.Equal(0, ran);
        Assert.Equal(128L, host.UiEnqueueOwnerCount); Assert.Equal(owner, host.UiEnqueueOwnerThreadId);
        while (pending.TryDequeue(out var callback)) callback();
        Assert.Equal(128, ran);
    }

    [Fact]
    public async Task ReentrantNativePostWhileWorkerAwaitsOwnerCannotTakeRouterGateAcrossInvoke()
    {
        // Explicit cleanup only after success: a regression must fail on bounded waits,
        // not hang test teardown waiting on the very deadlock being detected.
        var host = new NativeTrayHost(testShell: new Shell());
        var pending = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var routed = new OwnerAffinityDispatcher(action => { pending.Enqueue(action); return true; }, new SynchronizationContext());
        routed.Bind(host.TryInvokeUiEnqueue);
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var observed = new List<string>(); Exception? failure = null; bool workerAccepted = false, nativeAccepted = false;
        var native = Task.Run(() => host.QueryFullscreenState(() =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("Test release failed.");
            nativeAccepted = routed.TryEnqueue(() => observed.Add("native"));
            return true;
        }));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(4)));
        var worker = new Thread(() =>
        {
            try { workerAccepted = routed.TryEnqueue(() => observed.Add("worker")); }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.MTA); worker.Start();
        try { Assert.True(SpinWait.SpinUntil(() => host.PendingCommandCount == 1, TimeSpan.FromSeconds(4))); }
        finally { release.Set(); }
        Assert.True(worker.Join(TimeSpan.FromSeconds(4)), "Router held its gate while waiting for native Invoke.");
        Assert.Null(failure); Assert.True(workerAccepted);
        Assert.True(await native.WaitAsync(TimeSpan.FromSeconds(4))); Assert.True(nativeAccepted);
        while (pending.TryDequeue(out var callback)) callback();
        Assert.Equal(new[] { "native", "worker" }, observed);
        routed.Stop(); host.Dispose();
    }

    [Fact]
    public void UiAdmissionPreservesQueueFailureAndRejectsAfterNativeShutdown()
    {
        var host = new NativeTrayHost(testShell: new Shell());
        var expected = new IOException("Fake UI queue failed");
        Assert.Same(expected, Assert.Throws<IOException>(() => host.TryInvokeUiEnqueue(() => throw expected)));
        host.Dispose(); int called = 0;
        Assert.False(host.TryInvokeUiEnqueue(() => { called++; return true; })); Assert.Equal(0, called);
    }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsGUIThread([MarshalAs(UnmanagedType.Bool)] bool convert);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll", EntryPoint = "IsWindow")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowForKernelWake(nint window);

    [DllImport("kernel32.dll")]private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]private static extern nint SendMessageW(nint window,uint message,nuint wparam,nint lparam);
    [Fact]
    public void HoverAndTooltipCallbacksNeverEscapeToUiButClickCallbackDoes()
    {
        using var host=new NativeTrayHost(testShell:new Shell());int callbacks=0;
        host.Message+=(message,_,_)=>{if(message==TrayWindow.CallbackMessage)callbacks++;};
        foreach(uint action in new[]{0x0200u,0x0406u,0x0407u})
            SendMessageW(host.WindowHandle,TrayWindow.CallbackMessage,0,(nint)((1u<<16)|action));
        Assert.Equal(0,callbacks);
        SendMessageW(host.WindowHandle,TrayWindow.CallbackMessage,0,(nint)((1u<<16)|0x0202));
        Assert.Equal(1,callbacks);
    }
    [Fact]
    public void RawPowerAndDeviceBroadcastsStayNativeButShellMetricChangesReachUi()
    {
        using var host=new NativeTrayHost(testShell:new Shell());
        var messages=new List<uint>();host.Message+=(message,_,_)=>messages.Add(message);
        foreach(uint message in new[]{0x0218u,0x0219u})
            SendMessageW(host.WindowHandle,message,0,0);
        Assert.Empty(messages);
        // halo/device_events.py (#569): device-tree and resume broadcasts reach the debounce; suspend
        // and DBT_CONFIGCHANGED stay native. (User32 does not deliver a hand-made DBT_DEVICEARRIVAL
        // without its DEV_BROADCAST_HDR; DeviceEventsTests covers that classification.)
        SendMessageW(host.WindowHandle,0x0219,7,0);SendMessageW(host.WindowHandle,0x0218,0x12,0);SendMessageW(host.WindowHandle,0x0218,7,0);
        SendMessageW(host.WindowHandle,0x0218,4,0);SendMessageW(host.WindowHandle,0x0219,1,0);
        Assert.Equal(new[]{0x0219u,0x0218u,0x0218u},messages);messages.Clear();
        foreach(uint message in new[]{0x001Au,0x007Eu})
            SendMessageW(host.WindowHandle,message,0,0);
        nint rectangle=Marshal.AllocHGlobal(16);
        try
        {
            Marshal.Copy(new[]{0,0,20,20},0,rectangle,4);
            SendMessageW(host.WindowHandle,0x02E0,(120u<<16)|120u,rectangle);
        }
        finally { Marshal.FreeHGlobal(rectangle); }
        Assert.Equal(new[]{0x001Au,0x007Eu,0x02E0u},messages);
    }
    [Fact]
    public async Task DeleteFailureStillQuitsNativePumpInsteadOfDeadlockingDispose()
    {
        var shell=new Shell();using var renderer=new IconRenderer();var host=new NativeTrayHost(testShell:shell);
        var icon=renderer.RenderHIcon(new(72,Size:20));
        Assert.True(host.UpdateStatic("mouse","72%",icon));icon.Dispose();shell.ThrowOnDelete=true;
        var shutdown=Task.Run(()=>Record.Exception(host.Dispose));
        var failure=await shutdown.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.IsType<IOException>(failure);
        Assert.Throws<System.ComponentModel.Win32Exception>(()=>icon.Inspect());
        host.Dispose(); // A second cleanup must not wait on a terminated pump.
    }

    private static NativeTrayEnvironment EnvironmentAt120Dpi => new((nint)0x10, (nint)0x20, 120, 20, false, false);

    [Fact]
    public void OneHundredUnchangedMetricsBroadcastsDoNotDispatchToUi()
    {
        var environment = EnvironmentAt120Dpi; uint probeThread = 0; int wrongThread = 0, probes = 0;
        NativeTrayEnvironment? Probe()
        {
            uint current = GetCurrentThreadId();
            if (probeThread == 0) probeThread = current; else if (probeThread != current) wrongThread++;
            probes++; return environment;
        }
        using var renderer = new IconRenderer();
        using var host = new NativeTrayHost(testShell: new Shell(), environmentProbe: Probe);
        using var icon = renderer.RenderHIcon(new(72, Size: 20));
        Assert.True(host.UpdateStatic("mouse", "72%", icon));
        var messages = new List<uint>(); host.Message += (message, _, _) => messages.Add(message);
        for (int i = 0; i < 100; i++) SendMessageW(host.WindowHandle, i % 2 == 0 ? 0x001Au : 0x007Eu, 0, 0);
        Assert.Empty(messages); Assert.Equal(101, probes);
        Assert.Equal(host.FrameStats.ThreadId, probeThread); Assert.Equal(0, wrongThread);
    }

    [Fact]
    public void EachMeaningfulEnvironmentChangeDispatchesButRepeatedValuesDoNot()
    {
        var environment = EnvironmentAt120Dpi;
        using var renderer = new IconRenderer();
        using var host = new NativeTrayHost(testShell: new Shell(), environmentProbe: () => environment);
        using var icon = renderer.RenderHIcon(new(72, Size: 20));
        Assert.True(host.UpdateStatic("mouse", "72%", icon));
        var messages = new List<uint>(); host.Message += (message, _, _) => messages.Add(message);
        Func<NativeTrayEnvironment, NativeTrayEnvironment>[] changes =
        {
            value => value with { Dpi = 144 }, value => value with { PhysicalPixels = 24 },
            value => value with { LightSystemTheme = true }, value => value with { LightAppTheme = true },
            value => value with { TaskbarWindow = (nint)0x30 }, value => value with { Monitor = (nint)0x40 },
        };
        for (int i = 0; i < changes.Length; i++)
        {
            environment = changes[i](environment);
            SendMessageW(host.WindowHandle, 0x001A, 0, 0);
            Assert.Equal(i + 1, messages.Count);
            SendMessageW(host.WindowHandle, 0x001A, 0, 0);
            SendMessageW(host.WindowHandle, 0x007E, 0, 0);
            Assert.Equal(i + 1, messages.Count);
        }
        Assert.All(messages, message => Assert.Equal(0x001Au, message));
    }

    [Fact]
    public void UnknownOrFailedProbeAndMissingRegistrationAlwaysDispatchMetrics()
    {
        NativeTrayEnvironment? environment = EnvironmentAt120Dpi; bool fail = false;
        var shell = new Shell();
        using var renderer = new IconRenderer();
        using var host = new NativeTrayHost(testShell: shell, environmentProbe: () => fail ? throw new IOException("Probe unavailable") : environment);
        var messages = new List<uint>(); host.Message += (message, _, _) => messages.Add(message);
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); // No desired registrations yet.
        Assert.Single(messages);
        using var icon = renderer.RenderHIcon(new(72, Size: 20));
        Assert.True(host.UpdateStatic("mouse", "72%", icon));
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Single(messages);
        environment = null;
        SendMessageW(host.WindowHandle, 0x001A, 0, 0);
        SendMessageW(host.WindowHandle, 0x007E, 0, 0);
        Assert.Equal(3, messages.Count);
        environment = EnvironmentAt120Dpi;
        SendMessageW(host.WindowHandle, 0x007E, 0, 0); Assert.Equal(4, messages.Count); // First valid after unknown.
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(4, messages.Count);
        fail = true;
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(5, messages.Count);
        fail = false;
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(6, messages.Count);
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(6, messages.Count);
        environment = EnvironmentAt120Dpi with { Dpi = 0 };
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(7, messages.Count);
        environment = EnvironmentAt120Dpi;
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(8, messages.Count);
        shell.RejectVersions = int.MaxValue;
        Assert.False(host.UpdateStatic("pending", "72%", icon));
        SendMessageW(host.WindowHandle, 0x001A, 0, 0);
        SendMessageW(host.WindowHandle, 0x007E, 0, 0);
        Assert.Equal(10, messages.Count);
    }

    [Fact]
    public void DpiAndTaskbarCreatedAlwaysDispatchAndInvalidateObservedMetrics()
    {
        var environment = EnvironmentAt120Dpi;
        using var renderer = new IconRenderer();
        using var host = new NativeTrayHost(testShell: new Shell(), environmentProbe: () => environment);
        using var icon = renderer.RenderHIcon(new(72, Size: 20));
        Assert.True(host.UpdateStatic("mouse", "72%", icon));
        var messages = new List<uint>(); host.Message += (message, _, _) => messages.Add(message);
        nint rectangle = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.Copy(new[] { 0, 0, 20, 20 }, 0, rectangle, 4);
            SendMessageW(host.WindowHandle, 0x02E0, (120u << 16) | 120u, rectangle);
            SendMessageW(host.WindowHandle, 0x02E0, (120u << 16) | 120u, rectangle);
        }
        finally { Marshal.FreeHGlobal(rectangle); }
        SendMessageW(host.WindowHandle, host.TaskbarCreated, 0, 0);
        SendMessageW(host.WindowHandle, host.TaskbarCreated, 0, 0);
        Assert.Equal(new[] { 0x02E0u, 0x02E0u, host.TaskbarCreated, host.TaskbarCreated }, messages);
        var deadline = Stopwatch.StartNew();
        while (host.RegisteredCount != 1 && deadline.Elapsed < TimeSpan.FromSeconds(3)) Thread.Sleep(10);
        Assert.Equal(1, host.RegisteredCount);
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(5, messages.Count);
        SendMessageW(host.WindowHandle, 0x001A, 0, 0); Assert.Equal(5, messages.Count);
    }
}
