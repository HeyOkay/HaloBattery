using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

public sealed class OsWaveOneTests
{
    private sealed class Clock : IClock { public double UnixSeconds { get; set; } = 1000; }
    private sealed class Presence : IHidPresenceSource
    {
        public IReadOnlySet<string>? Paths = new HashSet<string>();
        public IReadOnlySet<string>? InterfacePaths() => Paths;
    }
    private static HidDeviceInfo Device(string path, ushort product = 1) => new(Encoding.UTF8.GetBytes(path), 0x1532, product, null, 0, null, null, 0, 0, 0);
    [Fact]
    public void PresenceCacheSkipsAbsentVendorsAndInvalidatesOnTopologyChange()
    {
        string one = @"\\?\hid#vid_1532&pid_0001&col1", two = @"\\?\hid#vid_1532&pid_0002&col2";
        var presence = new Presence();
        var transport = new MockHidTransport([
            new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = [Device(one)] },
            new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = [Device(one), Device(two, 2)] }]);
        var cache = new HidEnumerationCache(transport, presence, new Clock());
        Assert.Empty(cache.Enumerate(0x1532));
        presence.Paths = new HashSet<string> { one };
        var first = Assert.Single(cache.Enumerate(0x1532)); first.Path[0] = 0;
        Assert.Equal(one, Encoding.UTF8.GetString(Assert.Single(cache.Enumerate(0x1532)).Path));
        presence.Paths = new HashSet<string> { one, two };
        Assert.Equal(2, cache.Enumerate(0x1532).Count);
        Assert.Single(cache.Enumerate(0x1532, 2));
        Assert.Equal(2, cache.NativeEnumerations); transport.AssertComplete();
    }
    [Fact]
    public void IncompleteEnumerationRetriesImmediatelyThenEveryThirtySeconds()
    {
        string one = @"\\?\hid#vid_1532&col1", two = @"\\?\hid#vid_1532&col2";
        var presence = new Presence { Paths = new HashSet<string> { one, two } };
        var transport = new MockHidTransport(Enumerable.Range(0, 3).Select(_ => new HidReplayStep(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = [Device(one)] }));
        var clock = new Clock(); var cache = new HidEnumerationCache(transport, presence, clock);
        Assert.Single(cache.Enumerate(0x1532)); Assert.Single(cache.Enumerate(0x1532));
        clock.UnixSeconds += 29; Assert.Single(cache.Enumerate(0x1532)); Assert.Equal(2, cache.NativeEnumerations);
        clock.UnixSeconds++; Assert.Single(cache.Enumerate(0x1532)); Assert.Equal(3, cache.NativeEnumerations); transport.AssertComplete();
    }
    [Fact]
    public void UnavailablePresenceFallsBackAndReturnedListsCannotPoisonCache()
    {
        var transport = new MockHidTransport([
            new(HidReplayOperation.Enumerate) { VendorId = 0x1532, ProductId = 4 },
            new(HidReplayOperation.Enumerate) { VendorId = 0x1532, ProductId = 4 }]);
        var cache = new HidEnumerationCache(transport, new Presence { Paths = null });
        Assert.Empty(cache.Enumerate(0x1532, 4)); Assert.Empty(cache.Enumerate(0x1532, 4)); transport.AssertComplete();
    }
    [Theory]
    [InlineData("hid#vid_054c&pid_0001", 0x054c)]
    [InlineData("hid#vid&0002054c&pid_0001", 0x054c)]
    [InlineData("HID#VID_1532&pid_0001", 0x1532)]
    public void UsbAndBluetoothPathsIdentifyVendorsWithoutDeviceOpen(string path, int expected) => Assert.Contains((ushort)expected, HidEnumerationCache.PathVendors(path));

    [Fact]
    public async Task GraceExpiryPreservesUnrelatedPublishedFailureAndCannotRepeat()
    {
        var clock = new Clock(); var provider = new BluetoothPnpProvider(clock: clock);
        var phone = new DeviceStatus("phone", "Phone", 75, Kind: "phone");
        var headset = new DeviceStatus("headset", "Headset", 60);
        provider.Merge([phone, headset]); clock.UnixSeconds += 2; provider.Merge([headset]);
        clock.UnixSeconds += 18; var failed = provider.Merge(null);
        clock.UnixSeconds = 1032; var expired = provider.ExpirePhoneGraces(); Assert.NotNull(expired);
        Assert.Same(failed.Single(status => status.Key == "headset"), expired.Single(status => status.Key == "headset"));
        Assert.All(expired, status => Assert.True(status.PollingStale));
        Assert.Null(provider.NextPhoneGraceDeadline()); Assert.Null(provider.ExpirePhoneGraces());
        Assert.Single(provider.Merge([])); Assert.Empty(provider.Merge([]));
        await Task.CompletedTask;
    }
    [Fact]
    public void RetiredOwnerCannotOverwriteSuccessorOrExpireItsPhoneGrace()
    {
        var clock = new Clock(); var provider = new BluetoothPnpProvider(clock: clock); object old = new(), current = new();
        provider.Claim(old); provider.Merge([new("phone", "Phone", 75, Kind: "phone")]); clock.UnixSeconds += 2; provider.Merge([]);
        provider.Release(old); provider.Claim(current); clock.UnixSeconds += 30;
        Assert.Null(provider.Handle("{\"devs\":[]}", old)); Assert.Null(provider.ExpirePhoneGraces(old));
        Assert.Equal(1032, provider.NextPhoneGraceDeadline()); Assert.Single(provider.ExpirePhoneGraces(current)!);
    }
    [Fact]
    public void MalformedParseIsTransactionalAndNonfiniteLevelCannotBecomeReading()
    {
        var provider = new BluetoothPnpProvider();
        Assert.Null(provider.Parse("{\"devs\":[],\"aep\":[{\"addr\":17}]}"));
        Assert.Empty(provider.Parse("{\"devs\":[],\"props\":[{\"id\":\"BTHENUM\\\\DEV_AABBCCDDEEFF\",\"key\":\"{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2\",\"data\":NaN}]}" )!);
    }
    private sealed class Connections : IBluetoothConnectionSource
    {
        public int Reads;
        public Task<BluetoothConnection> ReadAsync(string address, bool le, CancellationToken token) { Reads++; return Task.FromResult(new BluetoothConnection(address, true, LowEnergy: le)); }
    }
    [Fact]
    public async Task NativeSourceHasNoConstructorPollAndDeduplicatesRoots()
    {
        int reads = 0; var connections = new Connections();
        var source = new BluetoothNativeSource(_ => { reads++; return [new("BTHENUM\\DEV_AABBCCDDEEFF\\1", "Phone", "OK", 75, true), new("BTHENUM\\DEV_AABBCCDDEEFF\\2", "Phone", "OK", null, true)]; }, connections);
        Assert.Equal(0, reads); Assert.Equal(0, connections.Reads);
        var snapshot = await source.ReadAsync(default); Assert.Equal(2, snapshot.Nodes.Count); Assert.Single(snapshot.Connections); Assert.Equal(1, connections.Reads);
    }
    [Fact]
    public async Task TimedOutNativeReadRefusesParallelSuccessorUntilOriginalCompletes()
    {
        using var release = new ManualResetEventSlim(); using var entered = new ManualResetEventSlim();
        var source = new BluetoothNativeSource(_ => { entered.Set(); release.Wait(); return []; }, new Connections(), TimeSpan.FromMilliseconds(50));
        var pending = source.ReadAsync(default);
        try { Assert.True(entered.Wait(TimeSpan.FromSeconds(5))); await Assert.ThrowsAsync<TimeoutException>(() => pending); await Assert.ThrowsAsync<IOException>(() => source.ReadAsync(default)); }
        finally { release.Set(); }
    }
    private sealed class PendingSnapshot : IBluetoothSnapshotSource
    {
        public readonly TaskCompletionSource<BluetoothSnapshot> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token) => Completion.Task;
    }
    [Fact]
    public async Task LateOneShotCannotOverwriteAWatcherEvenAfterThatWatcherRetires()
    {
        var source = new PendingSnapshot(); var provider = new BluetoothPnpProvider(source);
        var oldRead = provider.PollAsync(); object watcher = new(); provider.Claim(watcher);
        var fresh = new DeviceStatus("new", "Fresh", 100); provider.Merge([fresh]); provider.Release(watcher);
        source.Completion.SetResult(new([new("BTHENUM\\DEV_AABBCCDDEEFF", "Old", "OK", 10, true)], [new("AABBCCDDEEFF", true)]));
        Assert.Same(fresh, Assert.Single(await oldRead));
    }
    private sealed class FailingWatchSource : IBluetoothWatchSource
    {
        public bool WinRtAvailable => true;
        public int Reads, Closed;
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token) { Reads++; return Task.FromException<BluetoothSnapshot>(new IOException("fixture")); }
        public Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken token) => throw new InvalidOperationException("No roots after failed acquisition.");
        public ValueTask DisposeAsync() { Closed++; return ValueTask.CompletedTask; }
    }
    private sealed class AdvancingClock : IClock
    {
        public double UnixSeconds { get; set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); UnixSeconds += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    [Fact]
    public async Task WatcherStopsAfterThreeFailedRoundsAndClosesItsSource()
    {
        var clock = new AdvancingClock(); var source = new FailingWatchSource(); int updates = 0;
        var watcher = new NativeBluetoothWatcher(new BluetoothPnpProvider(clock: clock), _ => updates++, source, clock);
        Assert.Equal(0, source.Reads); Assert.False(watcher.Failed);
        await watcher.RunAsync();
        Assert.True(watcher.Failed); Assert.False(watcher.IsRunning); Assert.Equal(3, source.Reads); Assert.Equal(1, source.Closed); Assert.Equal(0, updates);
    }
    [Fact]
    public void TypedPnPPropertiesRejectTruncationAndKeepUnknownTypesUnknown()
    {
        Assert.Null(PnpCfgMgr32.DecodeProperty(7, [1, 2, 3])); Assert.Null(PnpCfgMgr32.DecodeProperty(0x12, [1]));
        Assert.Null(PnpCfgMgr32.DecodeProperty(0x999, [1, 2])); Assert.Equal(0u, PnpCfgMgr32.DecodeProperty(7, [0, 0, 0, 0]));
        Assert.Equal(false, PnpCfgMgr32.DecodeProperty(0x11, [0]));
    }
    [Fact]
    public async Task PhoneLinkConstructionDoesNoIoAndUnrelatedErrorsAreNotSwallowed()
    {
        int reads = 0; var provider = new PhoneLinkProvider(() => { reads++; throw new NotSupportedException("test guard"); });
        Assert.Equal(0, reads); Assert.Empty(provider.Diagnostics);
        await Assert.ThrowsAsync<NotSupportedException>(() => provider.PollAsync());
    }
    [Theory]
    [InlineData(0, true, 46)]
    [InlineData(300, true, 46)]
    [InlineData(301, false, 46)]
    [InlineData(10800, false, 46)]
    [InlineData(10801, false, null)]
    [InlineData(-6, false, null)]
    public async Task PhoneLinkCacheAgeAdmissionIsExplicit(int age, bool online, int? level)
    {
        var provider = new PhoneLinkProvider(() => PhoneLinkWaveOneFixtures.Snapshot(modified: PhoneLinkWaveOneFixtures.Now - age), new OsWaveOneAdapters.Clock());
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(online, status.Online); Assert.Equal(level, status.Level); Assert.False(status.ChargingKnown);
    }
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"type\":1,\"type\":2}")]
    [InlineData("{\"x\":NaN}")]
    [InlineData("[]")]
    public void PhoneLinkStrictJsonRejectsAmbiguousAndMalformedDocuments(string raw) => Assert.ThrowsAny<Exception>(() => PhoneLinkProvider.ParseDocument(Encoding.UTF8.GetBytes(raw)));
    [Fact]
    public void PhoneLinkLocalJsonBoundsBytesDepthAndNodeCount()
    {
        Assert.Throws<InvalidDataException>(() => PhoneLinkProvider.ParseDocument(new byte[PhoneLinkProvider.MaximumBytes + 1]));
        string deep = "{}"; for (int level = 0; level < 26; level++) deep = "{\"x\":" + deep + "}";
        Assert.ThrowsAny<Exception>(() => PhoneLinkProvider.ParseDocument(Encoding.UTF8.GetBytes(deep)));
        Assert.Throws<InvalidDataException>(() => PhoneLinkProvider.ValidateShape(OsWaveOneAdapters.Json("[" + string.Join(",", Enumerable.Repeat("0", 12_001)) + "]")));
    }
    [Fact]
    public async Task PhoneLinkLocalReaderUsesOnlyExplicitSyntheticPackageAndAcceptsBom()
    {
        string root = Path.Combine(Path.GetTempPath(), "halo-phone-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            string card = Path.Combine(root, PhoneLinkProvider.CardRelativePath), metadata = Path.Combine(root, PhoneLinkProvider.IdentityRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(card)!); Directory.CreateDirectory(Path.GetDirectoryName(metadata)!);
            File.WriteAllText(card, PhoneLinkWaveOneFixtures.Card().ToJsonString(), new UTF8Encoding(true));
            File.WriteAllText(metadata, PhoneLinkWaveOneFixtures.Metadata(PhoneLinkWaveOneFixtures.Identity()).ToJsonString(), new UTF8Encoding(true));
            var snapshot = PhoneLinkProvider.ReadSnapshot(root); Assert.NotNull(snapshot);
            var clock = new Clock { UnixSeconds = snapshot.CardModifiedSeconds };
            var provider = new PhoneLinkProvider(() => PhoneLinkProvider.ReadSnapshot(root), clock);
            Assert.Equal(46, Assert.Single(await provider.PollAsync()).Level);
            File.WriteAllText(card, "{\"x\":0,\"x\":1}"); Assert.Throws<InvalidDataException>(() => PhoneLinkProvider.ReadSnapshot(root));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, "..", ".."));
    [Fact]
    public async Task OsGoldenInputsAndIndependentlyReconstructedStateGroupsReplay()
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), Root());
        var observations = corpus.Observations.Where(observation => observation.Provider is "bluetooth" or "bluetooth_native" or "hidlist" or "phone_link").ToArray();
        var groups = await OsWaveOneAdapters.ReplayGroupsAsync(observations);
        var pending = observations.Except(groups).ToArray();
        var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry(OsWaveOneAdapters.Create())).ReplayAsync(pending);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(observations.Length, groups.Count + coverage.Replayed + coverage.Listed);
    }
}
