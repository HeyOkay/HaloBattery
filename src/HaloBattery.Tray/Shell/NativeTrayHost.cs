using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HaloBattery.Core.Rendering;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Tray.Notifications;
using Microsoft.Win32;
using Windows.Win32.Foundation;

namespace HaloBattery.Tray.Shell;

internal readonly record struct NativeTrayFrameStats(
    uint ThreadId, long TimerTicks, long FrameTicks, long SuccessfulFrames, long FailedFrames,
    long FrameAllocatedBytes, int LastFrameIndex, int AnimatedIcons, int RegisteredIcons,
    long RecoveryAttempts, int RetainedHIcons, bool TimerRunning, bool Suspended);

internal readonly record struct NativeTrayEnvironment(nint TaskbarWindow, nint Monitor,
    uint Dpi, int PhysicalPixels, bool LightSystemTheme, bool LightAppTheme);

/// <summary>Single native owner of the tray HWND, Shell registration and warmed
/// icon leases. Its ordinary WM_TIMER frame path never calls the XAML dispatcher.
/// Only configuration/state commands allocate or enter the command queue.</summary>
internal sealed unsafe class NativeTrayHost : IDisposable
{
    private const uint CommandMessage = 0x8002;
    private const uint TimerMessage = 0x0113;
    private const nuint TimerId = 0x484241;
    private readonly ConcurrentQueue<ICommand> commands = new();
    private readonly object commandGate = new();
    private readonly AutoResetEvent commandWake = new(false);
    private const int PumpBatch = 64;
    private const uint QuitMessage = 0x0012;
    private const uint QueueAllInput = 0x1CFF; // QS_ALLINPUT including touch/pointer, winuser.h
    private const uint InputAvailable = 0x0004; // MWMO_INPUTAVAILABLE
    private readonly ManualResetEventSlim ready = new();
    private static readonly Func<bool> DefaultFullscreenQuery = NativeNotificationState.QueryCurrentThread;
    private readonly Func<bool> fullscreenQueryOnOwner;
    private long fullscreenQueryCount, uiEnqueueOwnerCount;
    private uint uiEnqueueOwnerThreadId;
    private uint fullscreenQueryThreadId;
    private readonly Thread thread;
    private readonly bool verbose;
    private readonly Dictionary<string, Player> states = new(StringComparer.Ordinal);
    private Player[] players = [];
    private TrayWindow? window;
    private ITrayShellApi? shell;
    private readonly ITrayShellApi? testShell;
    private readonly Func<Action<uint, nuint, nint>, Action<Exception>, NativeTrayShell>? testNativeShellFactory;
    private readonly Func<NativeTrayEnvironment?> environmentProbe;
    private NativeTrayEnvironment? observedEnvironment;
    private TrayIconManager? icons;
    private Exception? startupError;
    private uint ownerThread;
    private int stopping;
    private bool suspended, nativeDisposed, recovering, maintenanceEnabled;
    private int broadcastsToAcknowledge;
    private uint timerInterval;
    private long epoch, recoveryDue, recoveryAttempts, recoveryBurstAttempts, maintenanceDue, proofDue, proofUntil;
    private long timerTicks, frameTicks, successfulFrames, failedFrames, frameAllocatedBytes, lifetimeSuccessfulFrames;
    private int lastFrameIndex = -1;
    private bool pendingImageError;
    private int imageError, imageErrorFrame;

    internal NativeTrayHost(bool verbose = false, ITrayShellApi? testShell = null,
        Func<NativeTrayEnvironment?>? environmentProbe = null,
        Func<Action<uint, nuint, nint>, Action<Exception>, NativeTrayShell>? testNativeShellFactory = null)
    {
        this.verbose = verbose;
        fullscreenQueryOnOwner = RunDefaultFullscreenQuery;
        this.testShell = testShell;
        this.testNativeShellFactory = testNativeShellFactory;
        // Fake Shell tests must opt into an environment explicitly; do not read
        // the user's taskbar/registry as an accidental unit-test dependency.
        if (environmentProbe is not null) this.environmentProbe = environmentProbe;
        else if (testShell is null && testNativeShellFactory is null) this.environmentProbe = ProbeEnvironment;
        else this.environmentProbe = static () => null;
        thread = new(ThreadMain) { IsBackground = true, Name = "HaloBattery native tray" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (startupError is not null)
        {
            thread.Join(); ready.Dispose();
            throw new InvalidOperationException("Could not start the native tray owner.", startupError);
        }
    }

    internal HWND Handle { get; private set; }
    internal nint WindowHandle => (nint)Handle.Value;
    internal uint TaskbarCreated { get; private set; }
    // These callbacks execute on the native owner. Consumers may POST to their
    // UI thread, but must never synchronously wait for UI from these callbacks.
    internal event Action<uint, nuint, nint>? Message;
    internal event Action<Exception>? Error;
    internal event Action? Maintenance;
    internal IReadOnlyCollection<TrayEntry> Entries => Invoke(SnapshotEntries);
    internal int RegisteredCount => Invoke(CountRegistered);
    internal long SuccessfulUpdates => Invoke(() => icons!.SuccessfulUpdates + lifetimeSuccessfulFrames);
    internal TrayEntry? Find(uint id) => Invoke(() => icons!.Find(id));
    internal HWND GetIconOwner(uint logicalId) => Invoke(() => icons!.Find(logicalId) is null ? default :
        shell is NativeTrayShell native ? native.GetIconOwner(logicalId) : Handle);
    internal HWND GetIconOwner(string key) => Invoke(() => FindKey(key) is { } entry
        ? shell is NativeTrayShell native ? native.GetIconOwner(entry.Id) : Handle : default);
    /// <summary>The exact hWnd + uID pair the Shell knows this icon by. Shell_NotifyIconGetRect and
    /// any other lookup must use both: in separate mode the UID is the device's own.</summary>
    internal (HWND Window, uint Uid) GetIconIdentity(string key) => Invoke(() => FindKey(key) is not { } entry ? default :
        shell is NativeTrayShell native ? native.GetIconIdentity(entry.Id) : (Handle, TrayShellIdentity.SharedUid));
    internal nint GetIconOwnerHandle(uint logicalId) => (nint)GetIconOwner(logicalId).Value;
    internal nint GetIconOwnerHandle(string key) => (nint)GetIconOwner(key).Value;
    internal NativeTrayFrameStats FrameStats => Invoke(SnapshotStats);
    internal int PendingCommandCount => commands.Count; // deterministic ownership tests
    internal bool OwnerThreadAlive => thread.IsAlive;
    internal long FullscreenQueryCount => Interlocked.Read(ref fullscreenQueryCount);
    internal uint FullscreenQueryThreadId => Volatile.Read(ref fullscreenQueryThreadId);
    internal long UiEnqueueOwnerCount => Interlocked.Read(ref uiEnqueueOwnerCount);
    internal uint UiEnqueueOwnerThreadId => Volatile.Read(ref uiEnqueueOwnerThreadId);

    // Only UI-queue admission executes here. Never wait for or run UI callbacks.
    internal bool TryInvokeUiEnqueue(Func<bool> enqueue)
    {
        ArgumentNullException.ThrowIfNull(enqueue);
        try
        {
            return Invoke(() =>
            {
                if (Volatile.Read(ref stopping) != 0) return false;
                Volatile.Write(ref uiEnqueueOwnerThreadId, GetCurrentThreadId());
                Interlocked.Increment(ref uiEnqueueOwnerCount);
                return enqueue();
            }, QaTimingStage.UiAdmissionOwnerQueue);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref stopping) != 0) { return false; }
    }

    // The production path uses cached delegates. Override exists only for tests;
    // even overrides run on this existing owner and never on the calling worker.
    internal bool QueryFullscreenState(Func<bool>? testOverride = null)
    {
        try
        {
            return testOverride is null ? Invoke(fullscreenQueryOnOwner, QaTimingStage.FullscreenOwnerQueue)
                : Invoke(() => RunFullscreenQuery(testOverride), QaTimingStage.FullscreenOwnerQueue);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref stopping) != 0) { return false; }
    }
    private bool RunDefaultFullscreenQuery() => RunFullscreenQuery(DefaultFullscreenQuery);
    private bool RunFullscreenQuery(Func<bool> read)
    {
        Volatile.Write(ref fullscreenQueryThreadId, GetCurrentThreadId());
        Interlocked.Increment(ref fullscreenQueryCount);
        long started = QaTimingProbe.Begin(QaTimingStage.FullscreenNativeRead);
        try { return read(); }
        finally { QaTimingProbe.End(QaTimingStage.FullscreenNativeRead, started); }
    }


    internal bool UpdateApplicationIcon(string key) => Invoke(() =>
    {
        nint logo = shell is NativeTrayShell native ? native.GetBrandIcon() : 0;
        if (logo == 0) throw new IOException("Unable to load Assets/AppIcon.ico.");
        return Install(key, TrayShellIdentity.ApplicationTooltip, IconLease.Copy(logo), animated: false);
    });

    internal bool UpdateStatic(string key, string tooltip, SafeHIcon icon, string label = "") =>
        Invoke(() => Install(key, tooltip, IconLease.Acquire([icon]), animated: false, label));

    internal bool UpdateAnimated(string key, string tooltip, SafeHIcon[] warmedFrames, string label = "")
    {
        ArgumentNullException.ThrowIfNull(warmedFrames);
        if (warmedFrames.Length != IconRenderer.ChargingFrames)
            throw new ArgumentException("A complete warmed charging cycle is required.", nameof(warmedFrames));
        return Invoke(() => Install(key, tooltip, IconLease.Acquire(warmedFrames), animated: true, label));
    }

    // Compatibility for callers which have only a borrowed raw handle. Prefer
    // UpdateStatic(SafeHIcon): it retains the existing handle without duplication.
    internal bool Update(string key, string tooltip, nint borrowedIcon) =>
        Invoke(() => Install(key, tooltip, IconLease.Copy(borrowedIcon), animated: false));

    internal void Remove(string key) => Invoke(() =>
    {
        var entry = FindKey(key);
        try { icons!.Remove(key); }
        finally
        {
            try { if (entry is not null && shell is NativeTrayShell native) native.ReleaseOwner(entry.Id); }
            finally
            {
                if (states.Remove(key, out var old)) old.Lease.Dispose();
                RebuildPlayers(); Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.Registered, CountRegistered()); EnsureTimer();
            }
        }
    });

    internal void SetSuspended(bool value) => Invoke(() =>
    {
        suspended = value;
        for (int i = 0; i < players.Length; i++) players[i].LastFrame = -1;
        EnsureTimer();
    });

    // #447: every registered icon is deleted under its current wire UID and re-added under the
    // other one, on the same owner windows, through the Explorer-restart recovery path.
    internal void SetSeparateIdentities(bool value) => Invoke(() =>
    {
        if (shell is not NativeTrayShell native || native.SeparateIdentities == value) return;
        native.SeparateIdentities = value;
        RestartShell();
    });

    internal void SetMaintenanceEnabled(bool value) => Invoke(() =>
    { maintenanceEnabled = value; maintenanceDue = ElapsedMilliseconds() + 1000; EnsureTimer(); });
    internal void SetMaintenanceNeeded(bool value) => SetMaintenanceEnabled(value);

    internal void ExplorerRestarted() => Invoke(() =>
    {
        // The native HWND handles the real broadcast before forwarding it.
        // A later UI acknowledgement must not delete an already restored GUID.
        if (broadcastsToAcknowledge > 0) { broadcastsToAcknowledge--; return; }
        RestartShell();
    });

    internal void ResetFrameStatistics() => Invoke(() =>
    {
        timerTicks = frameTicks = successfulFrames = failedFrames = frameAllocatedBytes = 0;
        lastFrameIndex = -1;
        Interlocked.Exchange(ref Diagnostics.TrayRuntimeMetrics.NativeFrames, 0);
        Interlocked.Exchange(ref Diagnostics.TrayRuntimeMetrics.NativeUpdates, 0);
        Interlocked.Exchange(ref Diagnostics.TrayRuntimeMetrics.FrameAllocatedBytes, 0);
        Interlocked.Exchange(ref Diagnostics.TrayRuntimeMetrics.MaxFrameAllocatedBytes, 0);
        Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.LastFrameIndex, -1);
    });

    private void ThreadMain()
    {
        bool signalled = false;
        try
        {
            ownerThread = GetCurrentThreadId(); epoch = Stopwatch.GetTimestamp();
            Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.NativeThreadId, ownerThread);
            window = new(); Handle = window.Handle; TaskbarCreated = window.TaskbarCreated;
            shell = testShell ?? testNativeShellFactory?.Invoke(OnMessage, ReportError)
                ?? new NativeTrayShell(TrayWindow.CallbackMessage, OnMessage, ReportError);
            icons = new(shell);
            observedEnvironment = ReadEnvironment();
            window.Message += OnMessage; window.Error += ReportError;
            ready.Set(); signalled = true;
            RunMessageLoop();
        }
        catch (Exception error)
        {
            if (!signalled) startupError = error;
            else ReportError(error);
        }
        finally
        {
            // Admission and stop publication use the same gate. A caller that
            // passed admission must enqueue/signal before this final failure drain.
            lock (commandGate) Interlocked.Exchange(ref stopping, 1);
            try { DisposeNative(); } catch (Exception error) { ReportError(error); }
            while (commands.TryDequeue(out var pending)) pending.Fail(new ObjectDisposedException(nameof(NativeTrayHost)));
            // RunMessageLoop has already released its native-wait SafeHandle pin;
            // stopping prevents every later producer from touching the event.
            commandWake.Dispose();
            if (!signalled) ready.Set();
        }
    }

    private void RunMessageLoop()
    {
        var safeWake = commandWake.SafeWaitHandle;
        bool held = false;
        try
        {
            // Closing a handle during MsgWait is undefined. Retain the exact
            // handle throughout the owner wait loop, including every return path.
            safeWake.DangerousAddRef(ref held);
            nint wake = safeWake.DangerousGetHandle();
            while (!nativeDisposed)
            {
                DrainCommands();
                if (nativeDisposed) return;
                for (int count = 0; count < PumpBatch && PeekMessageW(out var message, 0, 0, 0, 1); count++)
                {
                    if (message.Message == QuitMessage) return;
                    if (message.Message == CommandMessage && message.Window == 0) DrainCommands();
                    else { TranslateMessage(in message); DispatchMessageW(in message); }
                    if (nativeDisposed) return;
                }
                // AutoResetEvent.Set may coalesce. Never wait while FIFO work is
                // still present; bounded alternating batches preserve timer/input
                // processing even under a burst of synchronous producers.
                if (!commands.IsEmpty) continue;
                uint result = MsgWaitForMultipleObjectsEx(1, &wake, uint.MaxValue, QueueAllInput, InputAvailable);
                if (result == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (result is not (0 or 1)) throw new IOException("Unexpected native tray wait result: " + result);
                // Both kernel wake and queued/sent/system input go through Peek.
                // MWMO_INPUTAVAILABLE also covers already-observed queued input.
            }
        }
        finally { if (held) safeWake.DangerousRelease(); }
    }

    private void OnMessage(uint message, nuint wParam, nint lParam)
    {
        if (message == CommandMessage) { DrainCommands(); return; }
        if (message == TimerMessage && wParam == TimerId)
        {
            if (Volatile.Read(ref stopping) == 0) OnTimer();
            return;
        }
        if (Volatile.Read(ref stopping) != 0) return;
        if (message == TaskbarCreated)
        {
            observedEnvironment = null;
            RestartShell(); broadcastsToAcknowledge++;
        }
        else if (message == TrayWindow.CallbackMessage)
        {
            uint action = (uint)lParam & 0xFFFF;
            // Mouse movement and native tooltip open/close notifications have
            // no presentation action. Animated icons can emit these while the
            // pointer is stationary; they must never wake the XAML dispatcher.
            if (action is not (0x0201 or 0x0202 or 0x0203 or 0x0204 or 0x0205 or 0x0206 or 0x007B or 0x0400 or 0x0401))
            {
                Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.IgnoredCallbacks);
                return;
            }
        }
        else if (Lifecycle.DeviceEvents.Classify(message, wParam) is not null)
        {
            // Device arrival/removal/DBT_DEVNODES_CHANGED and resume broadcasts supplement
            // cfgmgr32 interface membership (halo/device_events.py, #569). Forward only
            // these, to the existing debounce.
        }
        else if (message is 0x0218 or 0x0219)
        {
            // Power and device transitions are delivered by SystemEvents and
            // DeviceWatcher. TrayLifecycle.Message deliberately has no action
            // for these raw broadcasts; forwarding them only pages XAML in.
            Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.IgnoredLifecycleMessages);
            Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.LastIgnoredLifecycleMessage, (int)message);
            return;
        }
        else if (message is 0x001A or 0x007E)
        {
            if (IgnoreUnchangedEnvironment())
            {
                Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.IgnoredMetricsMessages);
                return;
            }
        }
        else if (message == 0x02E0)
        {
            // The Shell HWND may not have adopted the broadcast's new DPI yet.
            // Always forward DPI itself and re-observe on the next metrics event.
            observedEnvironment = null;
        }
        else if (message != TrayWindow.CallbackMessage && message is not (0x001A or 0x007E or 0x02E0 or 0x0016))
            return; // Hidden-window bookkeeping must not wake XAML.
        // No timer/control messages escape to the WinUI dispatcher.
        try { Message?.Invoke(message, wParam, lParam); }
        catch (Exception error) { ReportError(error); }
    }

    private bool IgnoreUnchangedEnvironment()
    {
        var current = ReadEnvironment();
        var previous = observedEnvironment;
        observedEnvironment = current;
        // An unknown environment or incomplete registration must reach the UI's
        // existing recovery path. Merely having no desired icons is not success.
        return current is { } known && previous is { } old && known == old &&
            players.Length > 0 && CountRegistered() == players.Length;
    }

    private NativeTrayEnvironment? ReadEnvironment()
    {
        try
        {
            return environmentProbe() is { TaskbarWindow: not 0, Monitor: not 0, Dpi: > 0, PhysicalPixels: > 0 } known
                ? known : null;
        }
        catch (Exception)
        {
            // Probing is an optimization, never a reason to drop a change or
            // unwind through WndProc. Forward the original event conservatively.
            return null;
        }
    }

    private static NativeTrayEnvironment? ProbeEnvironment()
    {
        if (!NativeTrayShell.TryTaskbarMetrics(out var metrics)) return null;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        if (key is null) return null;
        if (key.GetValue("SystemUsesLightTheme") is not int system || system is not (0 or 1) ||
            key.GetValue("AppsUseLightTheme") is not int app || app is not (0 or 1)) return null;
        return new(metrics.Window, metrics.Monitor, metrics.Dpi, metrics.Pixels, system != 0, app != 0);
    }

    private bool Install(string key, string tooltip, IconLease lease, bool animated, string label = "")
    {
        bool installed = false;
        try
        {
            int first = animated ? CurrentFrame() : 0;
            bool registered = icons!.Update(key, tooltip, lease.Handles[first], label);
            TrayEntry entry = FindKey(key) ?? throw new InvalidOperationException("Shell desired entry was not retained.");
            var next = new Player(key, entry, lease, animated, registered, registered ? first : -1);
            states.TryGetValue(key, out var previous);
            states[key] = next; RebuildPlayers(); installed = true;
            previous?.Lease.Dispose();
            Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.Registered, CountRegistered());
            if (!registered) RequestRecovery();
            proofUntil = ElapsedMilliseconds() + 2000;
            EnsureTimer();
            return registered;
        }
        catch { if (!installed) lease.Dispose(); throw; }
    }

    private TrayEntry? FindKey(string key)
    { foreach (var entry in icons!.Entries) if (entry.Key == key) return entry; return null; }

    private void RebuildPlayers()
    { players = new Player[states.Count]; states.Values.CopyTo(players, 0); }

    private void OnTimer()
    {
        timerTicks++;
        FrameTick();
        if (pendingImageError)
        {
            pendingImageError = false;
            Diagnostics.TrayTrace.Log($"Native tray NIM_MODIFY=False thread={ownerThread} frame={imageErrorFrame} lastError={imageError}");
        }
        long now = ElapsedMilliseconds();
        if (recovering && now >= recoveryDue) Recover(now);
        if (maintenanceEnabled && now >= maintenanceDue)
        {
            maintenanceDue = now + 1000;
            try { Maintenance?.Invoke(); } catch (Exception error) { ReportError(error); }
        }
        // Bounded verbose proof after startup/state change/restart only. Never
        // allocate a log message in FrameTick, nor log every successful frame.
        if (verbose && now <= proofUntil && now >= proofDue)
        {
            proofDue = now + 1000;
            Diagnostics.TrayTrace.Log($"Native tray frames NIM_MODIFY={successfulFrames>0} thread={ownerThread} index={lastFrameIndex} successful={successfulFrames} failed={failedFrames} allocated={frameAllocatedBytes} registered={CountRegistered()}/{players.Length}");
        }
    }

    private void FrameTick()
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        frameTicks++;
        if (!suspended)
        {
            int index = CurrentFrame();
            for (int i = 0; i < players.Length; i++)
            {
                var player = players[i];
                if (!player.Animated || !player.Registered || player.LastFrame == index) continue;
                // Raw handles were acquired once on the serialized state command.
                // No renderer/cache lookup, SafeHandle transition, LINQ or queue.
                Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.NativeFrames);
                if (shell!.Notify(TrayOperation.Image, player.Entry, player.Lease.Handles[index]))
                {
                    player.LastFrame = index; lastFrameIndex = index;
                    successfulFrames++; lifetimeSuccessfulFrames++;
                    Interlocked.Increment(ref Diagnostics.TrayRuntimeMetrics.NativeUpdates);
                    Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.LastFrameIndex, index);
                }
                else
                {
                    failedFrames++; player.Registered = false; player.LastFrame = -1;
                    pendingImageError = true; imageErrorFrame = index;
                    imageError = shell is NativeTrayShell nativeShell ? nativeShell.LastError : 0;
                    Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.Registered, CountRegistered());
                    RequestRecovery();
                }
            }
        }
        long difference = GC.GetAllocatedBytesForCurrentThread() - allocated;
        frameAllocatedBytes += difference;
        if (difference != 0)
        {
            Interlocked.Add(ref Diagnostics.TrayRuntimeMetrics.FrameAllocatedBytes, difference);
            long maximum = Volatile.Read(ref Diagnostics.TrayRuntimeMetrics.MaxFrameAllocatedBytes);
            while (difference > maximum)
            {
                long previous = Interlocked.CompareExchange(ref Diagnostics.TrayRuntimeMetrics.MaxFrameAllocatedBytes, difference, maximum);
                if (previous == maximum) break;
                maximum = previous;
            }
        }
    }

    private int CurrentFrame()
    {
        double elapsed = (Stopwatch.GetTimestamp() - epoch) / (double)Stopwatch.Frequency;
        return (int)(Math.Floor(elapsed * 30) % IconRenderer.ChargingFrames);
    }

    private long ElapsedMilliseconds() => (long)((Stopwatch.GetTimestamp() - epoch) * 1000d / Stopwatch.Frequency);

    private void RestartShell()
    {
        // Manager must DELETE all desired GUIDs before forgetting registration:
        // an animation fallback can ADD before the delayed TaskbarCreated arrives.
        icons!.ExplorerRestarted();
        for (int i = 0; i < players.Length; i++) { players[i].Registered = false; players[i].LastFrame = -1; }
        Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.Registered, 0);
        recovering = players.Length != 0; recoveryBurstAttempts = 0; recoveryDue = ElapsedMilliseconds();
        proofUntil = ElapsedMilliseconds() + 10000; proofDue = 0; lastFrameIndex = -1;
        // Recreate this owner's timer even if its requested interval is the
        // same. A repeated broadcast still leaves exactly one timer/ID.
        if (timerInterval != 0) { KillTimer((nint)Handle.Value, TimerId); timerInterval = 0; }
        EnsureTimer();
    }

    private void RequestRecovery()
    {
        if (recovering) return;
        recovering = true; recoveryBurstAttempts = 0; recoveryDue = ElapsedMilliseconds();
    }

    private void Recover(long now)
    {
        recoveryAttempts++; recoveryBurstAttempts++;
        bool complete = true;
        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            if (player.Registered) continue;
            int frame = player.Animated ? CurrentFrame() : 0;
            player.Registered = icons!.Update(player.Key, player.Entry.Tooltip, player.Lease.Handles[frame]);
            player.Entry = FindKey(player.Key) ?? player.Entry;
            player.LastFrame = player.Registered ? frame : -1;
            if (!player.Registered) complete = false;
        }
        recovering = !complete;
        Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.Registered, CountRegistered());
        // Slow down, but never abandon a missing/restarting Explorer forever.
        recoveryDue = now + (recoveryBurstAttempts < 20 ? 250 : 1000);
        EnsureTimer();
    }

    private int CountRegistered()
    { int count = 0; for (int i = 0; i < players.Length; i++) if (players[i].Registered) count++; return count; }

    private void EnsureTimer()
    {
        bool animate = false;
        for (int i = 0; i < players.Length; i++) if (players[i].Animated) { animate = true; break; }
        uint wanted = !suspended && animate ? 16u : recovering || maintenanceEnabled ? 250u : 0;
        if (timerInterval == wanted) return;
        if (timerInterval != 0) KillTimer((nint)Handle.Value, TimerId);
        timerInterval = 0;
        if (wanted != 0)
        {
            if (SetTimer((nint)Handle.Value, TimerId, wanted, 0) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            timerInterval = wanted;
        }
    }

    private TrayEntry[] SnapshotEntries()
    {
        var result = new TrayEntry[icons!.Entries.Count]; int index = 0;
        foreach (var entry in icons.Entries) result[index++] = entry;
        return result;
    }

    private NativeTrayFrameStats SnapshotStats()
    {
        int animated = 0, handles = 0;
        for (int i = 0; i < players.Length; i++) { if (players[i].Animated) animated++; handles += players[i].Lease.Handles.Length; }
        return new(ownerThread, timerTicks, frameTicks, successfulFrames, failedFrames, frameAllocatedBytes,
            lastFrameIndex, animated, CountRegistered(), recoveryAttempts, handles, timerInterval != 0, suspended);
    }

    private T Invoke<T>(Func<T> action, QaTimingStage timingStage = QaTimingStage.None)
    {
        if (GetCurrentThreadId() == ownerThread)
        { ObjectDisposedException.ThrowIf(Volatile.Read(ref stopping) != 0, this); return action(); }
        using var command = new Command<T>(action, timingStage);
        lock (commandGate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref stopping) != 0, this);
            command.MarkQueued();
            commands.Enqueue(command);
            SignalCommand(command);
        }
        return command.Wait();
    }

    private void Invoke(Action action) => Invoke(() => { action(); return true; });
    private void SignalCommand(ICommand command)
    {
        // Called only under commandGate, before stop/event disposal can proceed.
        // No USER32 fallback on the producer: that would recreate GUI thread state.
        try
        {
            if (!commandWake.Set()) command.Fail(new IOException("Could not signal the native tray command event."));
        }
        catch (Exception error) { command.Fail(error); }
    }
    private void DrainCommands()
    {
        for (int count = 0; count < PumpBatch && !nativeDisposed && commands.TryDequeue(out var command); count++)
            command.Execute();
    }
    private void ReportError(Exception error)
    { try { Error?.Invoke(error); } catch (Exception) { /* Do not unwind a native callback. */ } }

    public void Dispose()
    {
        if (GetCurrentThreadId() == ownerThread)
        {
            lock (commandGate)
            {
                if (Interlocked.Exchange(ref stopping, 1) != 0) return;
            }
            try { DisposeNative(); } finally { PostQuitMessage(0); }
            return;
        }
        using var command = new Command<bool>(() => { try { DisposeNative(); } finally { PostQuitMessage(0); } return true; });
        lock (commandGate)
        {
            if (Interlocked.Exchange(ref stopping, 1) != 0) return;
            commands.Enqueue(command);
            SignalCommand(command);
        }
        try { command.Wait(); }
        finally { thread.Join(); ready.Dispose(); }
    }

    private void DisposeNative()
    {
        if (nativeDisposed) return;
        nativeDisposed = true;
        if (timerInterval != 0) KillTimer((nint)Handle.Value, TimerId);
        timerInterval = 0;
        try { icons?.Dispose(); }
        finally
        {
            try { if (shell is NativeTrayShell native) native.Dispose(); }
            finally
            {
                for (int i = 0; i < players.Length; i++) players[i].Lease.Dispose();
                players = []; states.Clear();
                Volatile.Write(ref Diagnostics.TrayRuntimeMetrics.Registered, 0);
                if (window is not null) { window.Message -= OnMessage; window.Error -= ReportError; window.Dispose(); window = null; }
                Handle = default;
            }
        }
    }

    private sealed class Player(string key, TrayEntry entry, IconLease lease, bool animated, bool registered, int lastFrame)
    {
        internal string Key { get; } = key;
        internal TrayEntry Entry = entry;
        internal IconLease Lease { get; } = lease;
        internal bool Animated { get; } = animated;
        internal bool Registered = registered;
        internal int LastFrame = lastFrame;
    }

    private sealed class IconLease : IDisposable
    {
        private readonly SafeHIcon[]? references;
        internal nint[] Handles { get; }
        private bool disposed;
        private IconLease(SafeHIcon[]? references, nint[] handles) { this.references = references; Handles = handles; }
        internal static IconLease Acquire(SafeHIcon[] originals)
        {
            var references = new SafeHIcon[originals.Length]; var raw = new nint[originals.Length]; int acquired = 0;
            try
            {
                for (int i = 0; i < originals.Length; i++)
                {
                    var icon = originals[i] ?? throw new ArgumentException("Missing warmed HICON.", nameof(originals));
                    bool held = false;
                    icon.DangerousAddRef(ref held);
                    if (!held) throw new InvalidOperationException("Could not retain HICON.");
                    references[i] = icon; acquired++;
                    raw[i] = icon.DangerousGetHandle();
                    if (raw[i] == 0 || raw[i] == -1) throw new ArgumentException("Invalid warmed HICON.", nameof(originals));
                }
                return new(references, raw);
            }
            catch { for (int i = 0; i < acquired; i++) references[i].DangerousRelease(); throw; }
        }
        internal static IconLease Copy(nint original)
        {
            if (original == 0) throw new ArgumentException("A live HICON is required.", nameof(original));
            nint copied = CopyIcon(original);
            if (copied == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            return new(null, [copied]);
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            for (int i = 0; i < Handles.Length; i++)
            {
                if (references is not null) references[i].DangerousRelease();
                else DestroyIcon(Handles[i]);
            }
        }
    }

    private interface ICommand { void Execute(); void Fail(Exception error); }
    private sealed class Command<T>(Func<T> action, QaTimingStage timingStage = QaTimingStage.None) : ICommand, IDisposable
    {
        private readonly ManualResetEventSlim done = new();
        private T? result;
        private Exception? error;
        private int state; // queued=0, running=1, complete=2, cancelled=3
        private long queuedAt;
        internal void MarkQueued() => queuedAt = QaTimingProbe.Begin(timingStage);
        public void Execute()
        {
            if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
            QaTimingProbe.End(timingStage, queuedAt);
            try { result = action(); } catch (Exception failure) { error = failure; }
            finally { Volatile.Write(ref state, 2); done.Set(); }
        }
        public void Fail(Exception failure)
        {
            if (Interlocked.CompareExchange(ref state, 3, 0) != 0) return;
            // Rejected queued work is also terminal; never leave an artificial in-flight sample.
            QaTimingProbe.End(timingStage, queuedAt);
            error = failure; done.Set();
        }
        internal T Wait()
        {
            done.Wait();
            if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            return result!;
        }
        public void Dispose() => done.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeMessage
    { internal nint Window; internal uint Message; internal nuint WParam; internal nint LParam; internal uint Time; internal NativePoint Point; internal uint Private; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wakeMask, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PeekMessageW(out NativeMessage message, nint window, uint first, uint last, uint remove);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TranslateMessage(in NativeMessage message);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(in NativeMessage message);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll", SetLastError = true)] private static extern nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool KillTimer(nint window, nuint id);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CopyIcon(nint icon);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(nint icon);
}
