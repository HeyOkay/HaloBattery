using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// Ports of the Python pre-release tests added by 69a4376f (#571/#574): the ATK F1 V3
// Ultimate+ tests of tests/test_pulsar.py PulsarTest, its SET_REPORT_PIDS branch of
// test_every_claimed_id_answers_the_same_request, and SetOutputQueryCancelTests, plus the
// AGENTS.md edge cases for the SET_REPORT path (refused, truncated and garbage replies,
// levels 0/100/out of range, a dongle that vanishes mid-poll, cancellation).
public sealed class PulsarSetReportTests
{
    private static readonly HidDeviceInfo Receiver = Info(0x373b, 0x1278, "f1v3-8k");
    private static readonly HidDeviceInfo Cable = Info(0x373b, 0x12a7, "f1v3-cable");

    private static List<HidReplayStep> OnePoll(HidDeviceInfo info, Action<List<HidReplayStep>> queries)
    {
        var steps = new List<HidReplayStep>();
        Poll(steps, [info], (vid, sonix) => { if (vid == 0x373b && !sonix) queries(steps); });
        return steps;
    }

    [Theory]
    [InlineData(0x12cc, "ATK 8K Receiver (dongle-H)", false)]
    [InlineData(0x129d, "ATK F1 V3 LEVIATAN+ (wired)", true)]
    public async Task AtkNormalWriteAndFallbackKeepDistinctIdentities(int pid, string name, bool charging)
    {
        var info = Info(0x373b, (ushort)pid, "atk-compx");
        foreach (bool fallback in new[] { false, true })
        {
            var reply = Power(81, (byte)(charging ? 1 : 0), 4200);
            var steps = OnePoll(info, s =>
            {
                Query(s, info, fallback ? null : reply);
                if (fallback) SetReportQuery(s, info, reply);
                if (pid != 0x12cc) return;
                if (!fallback) Query(s, info, null, model: true);
                else
                {
                    s.Add(OpenChannel(info));
                    s.Add(SetReport() with { Request = ModelRequest() });
                    s.Add(Read(timeout: 700, reply: Power(81), id: "s"));
                    s.Add(Read(timeout: 60, reply: Model(2, 60), id: "s"));
                    s.Add(Close("s"));
                }
            });
            var transport = new PulsarTestTransport(steps);
            var provider = transport.Provider();
            var d = Assert.Single(await provider.PollAsync());
            if (pid == 0x12cc && fallback)
                Assert.Contains(provider.Diagnostics, line => line.Contains("model: (2, 60)"));
            Assert.Equal(($"pulsar:373b{pid:x4}", name, 81, charging), (d.Key, d.Name, d.Level, d.Charging));
            transport.Complete();
        }
    }

    [Fact]
    public async Task DongleHAndLeviatanCableCanRepresentDifferentMice()
    {
        var receiver = Info(0x373b, 0x12cc, "dongle-h");
        var cable = Info(0x373b, 0x129d, "leviatan");
        var steps = new List<HidReplayStep>();
        Poll(steps, [receiver, cable], (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, cable, Power(81, 1));
            Query(steps, receiver, Power(53));
            Query(steps, receiver, Model(1, 61), model: true);
        });
        Poll(steps, [receiver], (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, receiver, Power(52));
            Query(steps, receiver, Model(2, 60), model: true);
        });
        var transport = new PulsarTestTransport(steps);
        var provider = transport.Provider();
        var both = await provider.PollAsync();
        Assert.Equal(2, both.Count);
        Assert.Contains(both, d => d.Key == "pulsar:373b129d" && d.Level == 81 && d.Charging);
        Assert.Contains(both, d => d.Key == "pulsar:373b12cc" && d.Level == 53 && !d.Charging);
        var remaining = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b12cc", 52), (remaining.Key, remaining.Level));
        transport.Complete();
    }

    [Fact]
    public async Task ConfirmedLeviatanPrefersCableThenReportsWirelessChargingAndRechecksModel()
    {
        var receiver = Info(0x373b, 0x12cc, "dongle-h");
        var cable = Info(0x373b, 0x129d, "leviatan");
        var steps = new List<HidReplayStep>();
        void Sample(bool wired, byte level, byte[]? model)
        {
            Poll(steps, wired ? [receiver, cable] : [receiver], (vid, sonix) =>
            {
                if (vid != 0x373b || sonix) return;
                if (wired) Query(steps, cable, Power(81, 1));
                Query(steps, receiver, Power(level, 1));
                Query(steps, receiver, model, model: true);
                // A nonzero status is ignored; the next read times out.
                if (model is not null && model[2] != 0) steps.Insert(steps.Count - 1, Read());
            });
        }
        Sample(true, 79, Model(1, 60));
        Sample(false, 82, null);
        Sample(false, 83, Model(1, 61, status: 1));
        Sample(false, 55, Model(1, 61));
        Sample(false, 54, null);
        var transport = new PulsarTestTransport(steps);
        var provider = transport.Provider();
        var wired = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b129d", "ATK F1 V3 LEVIATAN+ (wired)", 81), (wired.Key, wired.Name, wired.Level));
        var wireless = Assert.Single(await provider.PollAsync());
        Assert.Equal((wired.Key, "ATK F1 V3 LEVIATAN+ (2.4 GHz)", 82, true),
            (wireless.Key, wireless.Name, wireless.Level, wireless.Charging));
        var invalid = Assert.Single(await provider.PollAsync());
        Assert.Equal((wired.Key, 83), (invalid.Key, invalid.Level));
        foreach (int level in new[] { 55, 54 })
        {
            var unknown = Assert.Single(await provider.PollAsync());
            if (level == 55) Assert.Contains(provider.Diagnostics, line => line.Contains("model: (1, 61)"));
            Assert.Equal(("pulsar:373b12cc", "ATK 8K Receiver (dongle-H)", level),
                (unknown.Key, unknown.Name, unknown.Level));
        }
        transport.Complete();
    }

    [Fact]
    public async Task DongleHRetainsIdentityAcrossSilentCableHandoffUntilReceiverRemoval()
    {
        var receiver = Info(0x373b, 0x12cc, "dongle-h");
        var cable = Info(0x373b, 0x129d, "leviatan");
        var steps = new List<HidReplayStep>();
        Poll(steps, [receiver, cable], (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, cable, Power(81, 1));
            Query(steps, receiver, Power(79));
            Query(steps, receiver, Model(1, 60), model: true);
        });
        steps.AddRange(OnePoll(receiver, s =>
        {
            Query(s, receiver, null);
            s.Add(OpenChannel(receiver));
            s.Add(SetReport(accepted: false));
            s.Add(Close("s"));
        }));
        void UnidentifiedSample() => steps.AddRange(OnePoll(receiver, s =>
        {
            Query(s, receiver, Power(80));
            Query(s, receiver, null, model: true);
        }));
        UnidentifiedSample();
        Poll(steps, [], null);
        UnidentifiedSample();

        var transport = new PulsarTestTransport(steps);
        var provider = transport.Provider();
        var wired = Assert.Single(await provider.PollAsync());
        Assert.True(wired.Charging);
        var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal((wired.Key, 81, true, false, false), (asleep.Key, asleep.Level, asleep.Asleep, asleep.Online, asleep.Charging));
        Assert.Equal("ATK F1 V3 LEVIATAN+ (2.4 GHz)", asleep.Name);
        var awake = Assert.Single(await provider.PollAsync());
        Assert.Equal((wired.Key, 80, true, false), (awake.Key, awake.Level, awake.Online, awake.Charging));
        Assert.Empty(await provider.PollAsync());
        Assert.Equal("pulsar:373b12cc", Assert.Single(await provider.PollAsync()).Key);
        transport.Complete();
    }

    [Fact]
    public async Task TheAtkF1V3EightKReceiverIsReadWithSetReport()
    {
        // test_the_atk_f1_v3_8k_receiver_is_read_with_set_report: 373b:1278 refuses WriteFile
        // on the vendor collection, so the query goes out with HID SET_REPORT.
        var steps = OnePoll(Receiver, s => SetReportQuery(s, Receiver, Power(73, 1, 4120)));
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        var d = Assert.Single(await p.PollAsync());
        Assert.Equal(("pulsar:373b1278", "ATK F1 V3 Ultimate+ (2.4 GHz)", 73, true, "mouse"), (d.Key, d.Name, d.Level, d.Charging, d.Kind));
        Assert.DoesNotContain(steps, s => s.Operation == HidReplayOperation.Write);   // no interrupt-OUT write
        Assert.Single(steps, s => s.Operation == HidReplayOperation.SetOutputReport);
        Assert.Contains("HID SET_REPORT", string.Join("\n", p.Diagnostics), StringComparison.Ordinal);
        t.Complete();
    }

    [Fact]
    public async Task TheAtkF1V3OnItsCableFallsBackToSetReport()
    {
        // test_the_atk_f1_v3_on_its_cable_falls_back_to_set_report: nothing answers the
        // interrupt-OUT write on 373b:12a7, so SET_REPORT is tried.
        var steps = OnePoll(Cable, s => { Query(s, Cable, null); SetReportQuery(s, Cable, Power(77, 1, 4050)); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        var d = Assert.Single(await p.PollAsync());
        Assert.Equal(("pulsar:373b12a7", "ATK F1 V3 Ultimate+ (wired)", 77, true), (d.Key, d.Name, d.Level, d.Charging));
        Assert.Contains("trying HID SET_REPORT", string.Join("\n", p.Diagnostics), StringComparison.Ordinal);
        t.Complete();
    }

    [Fact]
    public async Task TheCableIdThatAnswersTheWriteNeverUsesSetReport()
    {
        var steps = OnePoll(Cable, s => Query(s, Cable, Power(33)));
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Equal(33, Assert.Single(await p.PollAsync()).Level);
        Assert.DoesNotContain(steps, s => s.Operation is HidReplayOperation.OpenOutputReportChannel or HidReplayOperation.SetOutputReport);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("SET_REPORT", StringComparison.Ordinal));
        t.Complete();
    }

    [Fact]
    public void BothIdsAreClaimedWithTheirSourceNamesAndOnlyTheReceiverSkipsTheWrite()
    {
        // providers/pulsar.py PIDS, SET_REPORT_PIDS and SET_REPORT_FALLBACK_PIDS (69a4376f).
        Assert.Equal("ATK F1 V3 Ultimate+ (2.4 GHz)", PulsarProvider.Pids[0x373b][0x1278]);
        Assert.Equal("ATK F1 V3 Ultimate+ (wired)", PulsarProvider.Pids[0x373b][0x12a7]);
        Assert.Equal(new[] { ((ushort)0x373b, (ushort)0x1278) }, PulsarProvider.SetReportPids.ToArray());
        // 373B:1303 (dongle-M): vigil-watt @ c97adc38 writes normally, then HidD_SetOutputReport (DeviceAtkF1V3DongleMTests).
        Assert.Equal(new[] { ((ushort)0x373b, (ushort)0x12a7), ((ushort)0x373b, (ushort)0x129d), ((ushort)0x373b, (ushort)0x12cc), ((ushort)0x373b, (ushort)0x1303) }, PulsarProvider.SetReportFallbackPids.ToArray());
        Assert.DoesNotContain("pulsar:373b12a7", PulsarProvider.ReceiverOf.Keys);
    }

    [Theory]
    [InlineData(0, true)] [InlineData(100, true)] [InlineData(101, false)] [InlineData(255, false)]
    public async Task TheSetReportLevelIsShownOnlyInRange(int level, bool shown)
    {
        var reply = Power((byte)level); var steps = OnePoll(Receiver, s => SetReportQuery(s, Receiver, reply));
        var t = new PulsarTestTransport(steps); var found = await t.Provider().PollAsync();
        if (shown) Assert.Equal(level, Assert.Single(found).Level); else Assert.Empty(found);
        t.Complete();
    }

    [Fact]
    public async Task ARefusedSetReportReadsNothingAndClosesTheChannel()
    {
        var steps = OnePoll(Receiver, s => { s.Add(OpenChannel(Receiver)); s.Add(SetReport(accepted: false)); s.Add(Close("s")); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Empty(await p.PollAsync());
        Assert.Contains("    SET_REPORT was refused or the dongle did not answer", p.Diagnostics);
        Assert.Contains("    no reply (asleep, or the mouse is idle)", p.Diagnostics);
        t.Complete();
    }

    [Fact]
    public async Task ATransportWithoutTheSetReportPathGivesNoReading()
    {
        var steps = OnePoll(Receiver, s => s.Add(OpenChannel(Receiver, result: 0)));
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Empty(await p.PollAsync());
        Assert.Contains("    SET_REPORT was refused or the dongle did not answer", p.Diagnostics);
        t.Complete();
    }

    [Fact]
    public async Task ADongleThatVanishesMidPollGivesNoReadingAndNoError()
    {
        var steps = OnePoll(Receiver, s => s.Add(OpenChannel(Receiver) with { Failure = new IOException("device gone") }));
        var t = new PulsarTestTransport(steps);
        Assert.Empty(await t.Provider().PollAsync());
        t.Complete();
    }

    [Fact]
    public async Task AReadErrorMidQueryClosesTheChannelAndGivesNoReading()
    {
        var steps = OnePoll(Receiver, s =>
        {
            s.Add(OpenChannel(Receiver)); s.Add(SetReport());
            s.Add(Read(timeout: 700, id: "s") with { Failure = new IOException("device gone") }); s.Add(Close("s"));
        });
        var t = new PulsarTestTransport(steps);
        Assert.Empty(await t.Provider().PollAsync());
        t.Complete();
    }

    [Fact]
    public async Task MouseReportsShortAndOtherFramesAreSkippedUntilThePowerReply()
    {
        // The interrupt-IN side also carries mouse movement: read until a frame starts 08 04.
        byte[] mouse = [0x01, 0x00, 0x05, 0x00, .. new byte[13]];
        var steps = OnePoll(Receiver, s => SetReportQuery(s, Receiver, [mouse, [], [0x08], Model(), Power(55)]));
        var t = new PulsarTestTransport(steps);
        Assert.Equal(55, Assert.Single(await t.Provider().PollAsync()).Level);
        t.Complete();
    }

    [Fact]
    public async Task TwelveSilentReadsEndTheQuery()
    {
        var steps = OnePoll(Receiver, s => SetReportQuery(s, Receiver, Enumerable.Repeat(Array.Empty<byte>(), 12).ToArray()));
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Empty(await p.PollAsync());
        Assert.Contains("    SET_REPORT was refused or the dongle did not answer", p.Diagnostics);
        t.Complete();
    }

    [Fact]
    public async Task AGarbagePowerFrameIsReturnedButNotShown()
    {
        // 08 04 with a wrong checksum ends the reads (set_output_query only checks the
        // header) and parse_power refuses it.
        var bad = Power(60); bad[16] ^= 0xff;
        var steps = OnePoll(Receiver, s => SetReportQuery(s, Receiver, bad));
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Empty(await p.PollAsync());
        Assert.DoesNotContain("    SET_REPORT was refused or the dongle did not answer", p.Diagnostics);
        t.Complete();
    }

    [Fact]
    public async Task CancellationDuringTheSetReportReadsClosesTheChannel()
    {
        var steps = OnePoll(Receiver, s => { s.Add(OpenChannel(Receiver)); s.Add(SetReport()); s.Add(Read(timeout: 700, id: "s")); s.Add(Close("s")); });
        // the poll stops at the cancellation: drop the vendor ids it never reaches
        steps.RemoveRange(steps.FindIndex(s => s.Operation == HidReplayOperation.Close && s.DeviceId == "s") + 1, steps.Count - 1 - steps.FindIndex(s => s.Operation == HidReplayOperation.Close && s.DeviceId == "s"));
        var t = new PulsarTestTransport(steps);
        using var cancel = new CancellationTokenSource();
        var p = new PulsarProvider(new CancelAfterFirstChannelRead(t, cancel), t.Clock, t.Caps, monotonic: () => t.Clock.MonotonicSeconds);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token));
        Assert.Empty(p.SnapshotState().Last);
        t.Complete();   // the channel was closed
    }

    private sealed class CancelAfterFirstChannelRead(IHidTransport inner, CancellationTokenSource cancel) : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => inner.OpenPath(path);
        public IHidOutputReportChannel? OpenOutputReportChannel(byte[] path) => inner.OpenOutputReportChannel(path) is { } channel ? new Channel(channel, cancel) : null;
        private sealed class Channel(IHidOutputReportChannel inner, CancellationTokenSource cancel) : IHidOutputReportChannel
        {
            public bool SetOutputReport(ReadOnlySpan<byte> report) => inner.SetOutputReport(report);
            public byte[] Read(int length, int timeoutMilliseconds) { var r = inner.Read(length, timeoutMilliseconds); cancel.Cancel(); return r; }
            public void Dispose() => inner.Dispose();
        }
    }

    [Fact]
    public void TheEnumerationCacheForwardsTheSetReportPath()
    {
        var steps = new List<HidReplayStep> { OpenChannel(Receiver), SetReport(), Read(timeout: 700, reply: Power(42), id: "s"), Close("s") };
        var mock = new MockHidTransport(steps);
        Assert.Equal(Power(42), CompXProtocol.SetOutputQuery(new HidEnumerationCache(mock), Receiver.Path));
        mock.AssertComplete();
    }

    [Fact]
    public void ATransportThatDoesNotScriptSetReportHasNoSuchPath()
    {
        IHidTransport plain = new PlainTransport();
        Assert.Null(plain.OpenOutputReportChannel(Receiver.Path));
        Assert.Null(CompXProtocol.SetOutputQuery(plain, Receiver.Path));
    }
    private sealed class PlainTransport : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => [];
        public IHidDevice OpenPath(byte[] path) => throw new IOException("no device");
    }

    // ------------------------------------------------ SetOutputQueryCancelTests (#574)

    private static (byte[]? Got, FakeHidSetReportApi Api) RunQuery(FakeHidSetReportApi api)
    {
        byte[]? got = CompXProtocol.SetOutputQuery(new HidApiNative(null, api), @"\\?\hid#fake"u8.ToArray(), 1);
        return (got, api);
    }

    [Fact]
    public void ATimedOutReadIsWaitedForBeforeItsBuffersAreReleased()
    {
        var (got, api) = RunQuery(new FakeHidSetReportApi());
        Assert.Null(got);
        var calls = api.Calls; Assert.Equal(12, calls.Count(c => c.Name == "CancelIoEx"));
        for (int i = 0; i < calls.Count; i++)
        {
            if (calls[i].Name != "CancelIoEx") continue;
            // the cancelled read must be completed before CloseHandle(event), and waited for
            Assert.Equal("GetOverlappedResult", calls[i + 1].Name);
            Assert.True(calls[i + 1].Args[1] is true);
            Assert.Equal(("CloseHandle", (object?)(nint)0x200), (calls[i + 2].Name, calls[i + 2].Args[0]));
        }
        // the first read waits timeout_ms, the other eleven 60 ms; the file handle closes last
        Assert.Equal(new uint[] { 1 }.Concat(Enumerable.Repeat(60u, 11)), calls.Where(c => c.Name == "WaitForSingleObject").Select(c => (uint)c.Args[1]!));
        Assert.Equal(("CloseHandle", (object?)(nint)0x100), (calls[^1].Name, calls[^1].Args[0]));
    }

    [Fact]
    public void ThePowerReplyIsReturnedAfterOtherReports()
    {
        var power = PulsarAdapters.SetReportPowerReply();
        var (got, api) = RunQuery(new FakeHidSetReportApi([PulsarAdapters.SetReportMouseReport(), power]));
        Assert.Equal(power, got);
        Assert.Equal<(int, bool)?>((64, true), CompXProtocol.ParsePower(got));
        Assert.Single(api.Names, n => n == "HidD_SetOutputReport");
        Assert.Equal(CompXProtocol.MakeRequest(), Assert.Single(api.Reports));
        // CreateFileW as compx.py: GENERIC_READ|GENERIC_WRITE, share 3, OPEN_EXISTING, overlapped
        Assert.Equal(new object?[] { @"\\?\hid#fake", 0xC0000000u, 3u, 3u, 0x40000000u }, api.Calls[0].Args);
        // each read has its own manual-reset event, closed after it
        Assert.Equal(2, api.Names.Count(n => n == "CreateEventW"));
        Assert.Equal(3, api.Names.Count(n => n == "CloseHandle"));
    }

    [Fact]
    public void ARefusedSetReportIsNotFollowedByReads()
    {
        var (got, api) = RunQuery(new FakeHidSetReportApi([PulsarAdapters.SetReportPowerReply()]) { Accept = false });
        Assert.Null(got);
        Assert.Equal(new[] { "CreateFileW", "HidD_SetOutputReport", "CloseHandle" }, api.Names);
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)]
    public void AFailedOpenMakesNoOtherCall(long handle)
    {
        var (got, api) = RunQuery(new FakeHidSetReportApi() { File = (nint)handle });
        Assert.Null(got);
        Assert.Equal(new[] { "CreateFileW" }, api.Names);
    }

    [Fact]
    public void AReadFileErrorOtherThanPendingEndsTheQueryAndStillClosesEverything()
    {
        var (got, api) = RunQuery(new FakeHidSetReportApi() { PendingError = 31 });   // ERROR_GEN_FAILURE
        Assert.Null(got);
        Assert.Equal(new[] { "CreateFileW", "HidD_SetOutputReport", "CreateEventW", "ReadFile", "CloseHandle", "CloseHandle" }, api.Names);
    }

    [Fact]
    public void AFailedEventEndsTheQuery()
    {
        var (got, api) = RunQuery(new FakeHidSetReportApi() { Event = 0 });
        Assert.Null(got);
        Assert.Equal(new[] { "CreateFileW", "HidD_SetOutputReport", "CreateEventW", "CloseHandle" }, api.Names);
    }

    [Fact]
    public void AKernelCompletedCancellationReleasesTheReadAndItsEvent()
    {
        var api = new FakeHidSetReportApi() { KernelLike = true };
        var channel = HidOutputReportNative.Open(api, "x"u8.ToArray());
        Assert.Empty(channel.Read(17, 5)); Assert.Equal(0, channel.Abandoned);
        Assert.Equal(new[] { "CreateFileW", "CreateEventW", "ReadFile", "WaitForSingleObject", "CancelIoEx", "GetOverlappedResult", "CloseHandle" }, api.Names);
        channel.Dispose(); channel.Dispose();
        Assert.Equal(2, api.Names.Count(n => n == "CloseHandle"));
    }

    [Fact]
    public void AReadTheKernelStillOwnsIsNeverFreedNorItsEventClosed()
    {
        // Defensive: if the bWait=TRUE drain ever returns with the request still pending,
        // its OVERLAPPED, buffer and event stay allocated rather than being reused.
        var api = new FakeHidSetReportApi() { KernelLike = true, DrainNeverCompletes = true };
        using var channel = HidOutputReportNative.Open(api, "x"u8.ToArray());
        Assert.Empty(channel.Read(17, 5));
        Assert.Equal(1, channel.Abandoned);
        Assert.DoesNotContain("CloseHandle", api.Names);
    }

    [Fact]
    public void AnInvalidPathOrDisposedChannelIsRefused()
    {
        var api = new FakeHidSetReportApi();
        Assert.Throws<ArgumentException>(() => HidOutputReportNative.Open(api, []));
        Assert.Throws<ArgumentException>(() => HidOutputReportNative.Open(api, [0x61, 0x00]));
        Assert.Empty(api.Calls);
        var channel = HidOutputReportNative.Open(api, "x"u8.ToArray()); channel.Dispose();
        Assert.Throws<ObjectDisposedException>(() => channel.Read(17, 1));
        Assert.Throws<ObjectDisposedException>(() => channel.SetOutputReport(CompXProtocol.MakeRequest()));
        Assert.Throws<ArgumentOutOfRangeException>(() => HidOutputReportNative.Open(api, "y"u8.ToArray()).Read(17, -1));
    }
}
