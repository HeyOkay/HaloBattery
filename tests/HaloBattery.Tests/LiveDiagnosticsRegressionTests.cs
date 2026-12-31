using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tray.Diagnostics;

namespace HaloBattery.Tests;

public sealed class LiveDiagnosticsRegressionTests
{
    private sealed class Provider(string name = "fixture") : IDeviceProvider
    {
        public string Name => name;
        public List<string> Lines = ["[fixture] actual protocol reply"];
        public int Reads, Polls;
        public Func<CancellationToken, Task<IReadOnlyList<DeviceStatus>>> Body = _ =>
            Task.FromResult<IReadOnlyList<DeviceStatus>>([new("one", "Actual mouse", 65)]);
        public Func<IReadOnlyList<string>>? Read;
        public IReadOnlyList<string> Diagnostics { get { Interlocked.Increment(ref Reads); return Read?.Invoke() ?? Lines; } }
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        { Interlocked.Increment(ref Polls); return Body(cancellationToken); }
    }

    private sealed class Background : IBackgroundDeviceProvider
    {
        public string Name => "fixture-background";
        public List<string> Lines = ["first background reply"];
        public int Reads;
        public Action<BackgroundDeviceUpdate>? Emit;
        public IReadOnlyList<string> Diagnostics { get { Reads++; return Lines; } }
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Diagnostics must not repoll a background provider.");
        public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
        {
            Emit = publish;
            publish(new([new("background", "Background", 72)], new HashSet<string> { "background" }));
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    private sealed class Hid : IHidTransport
    {
        public int Enumerations, Opens;
        public Func<IReadOnlyList<HidDeviceInfo>> Inventory = () =>
            [new([1], 0x046d, 0xc539, null, 0, "Actual manufacturer", "Actual receiver", 1, 2, 0)];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        { Interlocked.Increment(ref Enumerations); return Inventory(); }
        public IHidDevice OpenPath(byte[] path) { Opens++; throw new InvalidOperationException("Diagnostic inventory must never open a device."); }
    }

    private sealed class Files : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "HaloBattery-Diagnostics-" + Guid.NewGuid().ToString("N"));
        public string Report => Path.Combine(Root, "diagnostics.txt");
        public string Log => Path.Combine(Root, "halo.log");
        public Files() => Directory.CreateDirectory(Root);
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); }
    }

    [Fact]
    public async Task CompletedProviderDiagnosticsAreFrozenAndReusedWithoutReadingLiveLists()
    {
        var provider = new Provider();
        using var polling = new PollingCoordinator([new(provider)]);
        var first = await polling.PollOnceAsync();
        Assert.Equal(1, provider.Reads);
        Assert.Contains("actual protocol reply", Assert.Single(Assert.Single(first.Diagnostics).Lines));
        provider.Lines[0] = "next mutable reply";
        for (int i = 0; i < 50; i++) Assert.Same(first.Diagnostics, polling.Snapshot.Diagnostics);
        Assert.Equal(1, provider.Reads);
        var second = await polling.PollOnceAsync(force: true);
        Assert.Equal("next mutable reply", Assert.Single(Assert.Single(second.Diagnostics).Lines));
        Assert.Contains("actual protocol reply", Assert.Single(Assert.Single(first.Diagnostics).Lines));
        Assert.Equal(2, provider.Polls);
    }

    [Fact]
    public async Task HungNativePollIsNeverAskedForItsMutableDiagnostics()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<DeviceStatus>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Body = _ => gate.Task, Read = () => throw new InvalidOperationException("still writing") };
        using var polling = new PollingCoordinator([new(provider, Timeout: TimeSpan.FromMilliseconds(30))]);
        try
        {
            var snapshot = await polling.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(0, provider.Reads);
            Assert.Single(snapshot.Errors);
            Assert.Contains("TimeoutException", Assert.Single(Assert.Single(snapshot.Diagnostics).Lines));
            _ = polling.Snapshot; Assert.Equal(0, provider.Reads);
        }
        finally { gate.TrySetResult([]); }
    }

    [Fact]
    public async Task FailingDiagnosticAccessorDoesNotChangeTheSuccessfulPollResult()
    {
        var provider = new Provider { Read = () => throw new IOException("diagnostic cache unavailable") };
        using var polling = new PollingCoordinator([new(provider)]);
        var snapshot = await polling.PollOnceAsync();
        Assert.Empty(snapshot.Errors); Assert.Equal(65, Assert.Single(snapshot.Statuses).Level);
        Assert.Contains("diagnostics unavailable: IOException", Assert.Single(Assert.Single(snapshot.Diagnostics).Lines));
    }

    [Fact]
    public async Task DuplicateProviderNamesKeepIndependentProtocolSnapshots()
    {
        var first = new Provider("jbl") { Lines = ["first receiver"] };
        var second = new Provider("jbl") { Lines = ["second receiver"] };
        using var polling = new PollingCoordinator([new(first), new(second)]);
        var snapshot = await polling.PollOnceAsync();
        Assert.Equal(new[] { "first receiver", "second receiver" }, snapshot.Diagnostics.SelectMany(provider => provider.Lines));
        Assert.Equal(1, first.Reads); Assert.Equal(1, second.Reads);
    }

    [Fact]
    public async Task BackgroundPublicationFreezesProtocolAndRejectsLateRetiredCallbacks()
    {
        var provider = new Background();
        using var polling = new PollingCoordinator([new(provider)]);
        var first = await polling.PollOnceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        provider.Lines[0] = "second background reply";
        Assert.Equal("first background reply", Assert.Single(Assert.Single(first.Diagnostics).Lines));
        provider.Emit!(new([new("background", "Background", 71)], new HashSet<string> { "background" }));
        Assert.Equal("second background reply", Assert.Single(Assert.Single(polling.Snapshot.Diagnostics).Lines));
        polling.Suspend();
        int reads = provider.Reads;
        provider.Lines[0] = "retired worker";
        provider.Emit(new([new("background", "Background", 1)], new HashSet<string> { "background" }));
        Assert.Equal(reads, provider.Reads);
        Assert.DoesNotContain("retired worker", polling.Snapshot.Diagnostics.SelectMany(item => item.Lines));
    }

    [Fact]
    public async Task WorkerWritesActualSectionsInventoryAndTailUsingAnImmutableUiSnapshot()
    {
        using var files = new Files();
        File.WriteAllLines(files.Log, Enumerable.Range(0, 125).Select(i => "line" + i), new UTF8Encoding(false));
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hid = new Hid(); var inventory = hid.Inventory;
        hid.Inventory = () => { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); return inventory(); };
        int opened = 0;
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, hid, _ => Interlocked.Increment(ref opened));
        var settings = new JsonObject { ["names"] = new JsonObject { ["one"] = "Before" }, ["icon_theme"] = "auto", ["status_file"] = true, ["ring_color"] = "accent" };
        var lines = new List<string> { "[fixture] real protocol bytes" };
        var history = new List<string> { "[one] 12 samples, actual time left" };
        var statuses = new List<DeviceStatus> { new("one", "Actual mouse", 65) };
        var context = new DiagnosticsContext
        {
            Version = ApplicationVersion.Current, Timestamp = "2026-12-05 12:00:00", Settings = settings,
            Results = statuses, HistoryLines = history, LightTaskbar = true, WindowEvents = new(true, 7), WindowsAccent = 0x0078D4,
            Providers = [new("fixture", lines)], ThemeReport = () => ["actual theme report"],
            DataFolder = files.Root, StatusPath = Path.Combine(files.Root, "status.json")
        };
        Task work = writer.RequestAsync(context, open: false);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(work.IsCompleted);
            Task coalesced = writer.RequestAsync(context, open: true);
            Assert.Same(work, coalesced);
            settings["names"]!["one"] = "After"; lines[0] = "mutated protocol";
            history[0] = "mutated history"; statuses.Clear();
        }
        finally { release.Set(); }
        await work.WaitAsync(TimeSpan.FromSeconds(3));
        string report = await File.ReadAllTextAsync(files.Report);
        Assert.StartsWith($"Halo Battery v{ApplicationVersion.Current}  2026-12-05 12:00:00", report);
        foreach (string section in new[] { "Poll result", "Battery history (time left)", "Icon colour", "Protocol details", "All HID devices", "Recent log entries" })
            Assert.Contains("=== " + section + " ===", report);
        Assert.Contains("Actual mouse: 65%", report); Assert.Contains("renamed by the user: Before", report);
        Assert.Contains("[fixture] real protocol bytes", report); Assert.Contains("[one] 12 samples", report);
        Assert.Contains("actual theme report", report); Assert.Contains("window events: on, 7 received", report);
        Assert.Contains("ring colour: accent #0078D4 (from Windows)", report); // the frozen copy keeps the accent (#590)
        Assert.Contains("VID=046d PID=c539 if=0 usage=0001:0002 'Actual manufacturer' 'Actual receiver'", report);
        Assert.Contains("=== Recent log entries ===\nline5\n", report); Assert.EndsWith("line124", report);
        Assert.DoesNotContain("mutated", report); Assert.DoesNotContain("Phase 2", report);
        Assert.DoesNotContain("hidapi is not installed", report); Assert.DoesNotContain("HidAvailable=false", report);
        Assert.Equal(1, hid.Enumerations); Assert.Equal(0, hid.Opens); Assert.Equal(1, opened);
        Assert.DoesNotContain(Directory.GetFiles(files.Root), path => path.EndsWith(".tmp", StringComparison.Ordinal));
    }

    // #962: the frozen copy keeps the taskbar widget's lines, as they were when the report was asked for.
    [Fact]
    public async Task FrozenCopyKeepsTheTaskbarWidgetLines()
    {
        using var files = new Files();
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, new Hid());
        var lines = new List<string> { "status: shown", "taskbar: classic taskbar" };
        Task work = writer.RequestAsync(new()
        {
            Version = ApplicationVersion.Current, Settings = new JsonObject { ["display_mode"] = "widget" }, WidgetLines = lines
        }, open: false);
        lines[0] = "mutated";
        await work.WaitAsync(TimeSpan.FromSeconds(3));
        string text = await File.ReadAllTextAsync(files.Report);
        Assert.Contains("\n=== Taskbar widget ===\nstatus: shown\ntaskbar: classic taskbar\n\n=== Protocol details ===", text);
        Assert.DoesNotContain("mutated", text);
    }

    // #962 review: the widget section's capture age is worked out once, when the report is asked for. A newer
    // section the widget publishes while the file is still being written changes neither the lines nor the age.
    [Fact]
    public async Task FrozenCopyKeepsTheTaskbarWidgetCaptureAge()
    {
        using var files = new Files();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hid = new Hid(); var inventory = hid.Inventory;
        hid.Inventory = () => { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); return inventory(); };
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, hid);
        var cache = new HaloBattery.Host.Surfaces.WidgetReportCache<int>();
        Assert.True(cache.Due(1, false, 10_000));
        cache.Publish(1, ["status: shown", "taskbar: classic taskbar"], false, 10_000);
        Task work = writer.RequestAsync(new()
        {
            Version = ApplicationVersion.Current, Settings = new JsonObject { ["display_mode"] = "widget" }, WidgetLines = cache.Lines(13_000)
        }, open: false);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(cache.Due(2, false, 20_000));
            cache.Publish(2, ["status: hidden: a full-screen app is in front"], false, 20_000);
            Assert.Equal("captured 5 s ago, widget thread last checked 5 s ago", cache.Lines(25_000)[1]);
        }
        finally { release.Set(); }
        await work.WaitAsync(TimeSpan.FromSeconds(3));
        string text = await File.ReadAllTextAsync(files.Report);
        Assert.Contains("\n=== Taskbar widget ===\nstatus: shown\ncaptured 3 s ago, widget thread last checked 3 s ago\ntaskbar: classic taskbar\n\n=== Protocol details ===", text);
        Assert.DoesNotContain("full-screen app is in front", text);
        Assert.DoesNotContain("5 s ago", text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BackendAndEnumerationFailuresAreReportedHonestly(bool backendMissing)
    {
        using var files = new Files();
        var hid = new Hid { Inventory = () => { if (backendMissing) throw new DllNotFoundException("missing pinned backend"); throw new IOException("enumeration failed"); } };
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, hid, _ => throw new InvalidOperationException("viewer should stay closed"));
        await writer.RequestAsync(new() { Version = ApplicationVersion.Current }, open: false);
        string text = await File.ReadAllTextAsync(files.Report);
        Assert.Contains("=== All HID devices ===", text);
        Assert.Contains(backendMissing ? "HID support unavailable: missing pinned backend" : "hid.enumerate: enumeration failed", text);
        Assert.Contains("=== Recent log entries ===\n(log is empty)", text);
        Assert.Equal(0, hid.Opens);
    }

    [Fact]
    public async Task DisposalWhileEnumerationIsRunningCancelsWriteAndViewerWithoutWaitingForNativeCode()
    {
        using var files = new Files();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hid = new Hid { Inventory = () => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(5)); return []; } };
        int opened = 0;
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, hid, _ => opened++);
        Task work = writer.RequestAsync(new() { Version = ApplicationVersion.Current });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            writer.Dispose();
            Assert.False(work.IsCompleted);
            Assert.Throws<ObjectDisposedException>(() => { _ = writer.RequestAsync(new()); });
        }
        finally { release.Set(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        Assert.False(File.Exists(files.Report)); Assert.Equal(0, opened);
    }

    [Fact]
    public void AlreadyCanceledRequestPerformsNoInventoryOrReportIo()
    {
        using var files = new Files(); var hid = new Hid();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, hid);
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = writer.RequestAsync(new(), cancellationToken: cancellation.Token); });
        Assert.Equal(0, hid.Enumerations); Assert.False(File.Exists(files.Report));
    }

    [Fact]
    public async Task LaterRequestUsesTheNewSnapshotAndCanOpenAfterAnEarlierClosedReport()
    {
        using var files = new Files(); var hid = new Hid(); int opened = 0;
        using var writer = new LiveDiagnosticsWriter(files.Report, files.Log, hid, _ => opened++);
        await writer.RequestAsync(new() { Version = ApplicationVersion.Current, Results = [new("first", "First", 10)] }, false);
        await writer.RequestAsync(new() { Version = ApplicationVersion.Current, Results = [new("second", "Second", 90)] }, true);
        string text = await File.ReadAllTextAsync(files.Report);
        Assert.Contains("Second: 90%", text); Assert.DoesNotContain("First: 10%", text);
        Assert.Equal(2, hid.Enumerations); Assert.Equal(1, opened);
    }

    [Fact]
    public async Task ReportWriteFailureIsObservableInsteadOfBeingSilentlyDiscarded()
    {
        using var files = new Files();
        string blocked = Path.Combine(files.Root, "blocked"); await File.WriteAllTextAsync(blocked, "file");
        using var writer = new LiveDiagnosticsWriter(Path.Combine(blocked, "diagnostics.txt"), files.Log, new Hid());
        await Assert.ThrowsAnyAsync<IOException>(() => writer.RequestAsync(new(), false));
    }
}
