using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>
/// Edge cases for the pre-release reader changes (Python test_asus.py PeltaParseTest/PeltaPollTest,
/// test_device_asus_strix_scope_rx_tkl.py, test_rapoo_vt9pro.py, test_device_pr181_inphic.py):
/// truncated and garbage replies, level 0/100/out of range, unknown charging and a device that
/// vanishes mid-poll. The golden replay covers the recorded Python scenarios.
/// </summary>
public sealed class Wave2PreReleaseReaderTests
{
    private sealed class FakeClock : IClock
    {
        public double UnixSeconds { get; set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
    /// <summary>One device per path. Read replies come from Replies (empty = timeout); a write moves
    /// the next Answers frame into Replies. ReadFails throws on every read, GoneAfterWrite once written.</summary>
    private sealed class FakeHid(params HidDeviceInfo[] infos) : IHidTransport
    {
        public HidDeviceInfo[] Infos = infos;
        public readonly Dictionary<string, Queue<byte[]>> Replies = new(StringComparer.Ordinal), Answers = new(StringComparer.Ordinal);
        public readonly List<byte[]> Writes = [];
        public readonly HashSet<string> GoneAfterWrite = new(StringComparer.Ordinal), ReadFails = new(StringComparer.Ordinal), Unopenable = new(StringComparer.Ordinal);
        public readonly List<string> Opened = [];
        public int Closes;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos.Where(i => i.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.UTF8.GetString(path);
            if (Unopenable.Contains(key)) throw new IOException("open failed");
            Opened.Add(key); return new Device(this, key);
        }
        private sealed class Device(FakeHid owner, string path) : IHidDevice
        {
            private bool written;
            public int Write(ReadOnlySpan<byte> report)
            {
                owner.Writes.Add(report.ToArray()); written = true;
                if (owner.Answers.TryGetValue(path, out var answers) && answers.TryDequeue(out var answer))
                { if (!owner.Replies.TryGetValue(path, out var queue)) owner.Replies[path] = queue = new(); queue.Enqueue(answer); }
                return report.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                if (owner.ReadFails.Contains(path) || owner.GoneAfterWrite.Contains(path) && written) throw new IOException("device disconnected");
                return owner.Replies.TryGetValue(path, out var queue) && queue.TryDequeue(out var reply) ? reply : [];
            }
            public void SetNonBlocking(bool nonBlocking) { }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
            public void Dispose() => owner.Closes++;
        }
    }
    private static HidDeviceInfo Info(ushort vid, int pid, int iface, int page, int usage, string path, string product = "fixture") =>
        new(Encoding.UTF8.GetBytes(path), vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    private static byte[] Pad(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }

    // ---- ASUS ROG Pelta (#199) ----
    private static byte[] PeltaReply(int command, int level = 0, int charging = 0) =>
        command == 7 ? Pad(65, 0xcc, 0x12, 7, 0, 0, 5, (byte)level, 0x14, 1) : Pad(65, 0xcc, 0x12, 8, 0, 0, (byte)charging);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(53, 53)]
    [InlineData(100, 100)]
    [InlineData(101, null)]
    [InlineData(255, null)]
    public void PeltaLevelIsRefusedOutOfRange(int raw, int? expected) =>
        Assert.Equal(expected, AsusProvider.ParsePeltaReply(PeltaReply(7, raw), 7));

    [Fact]
    public void PeltaTruncatedGarbageAndNakRepliesGiveNoReading()
    {
        Assert.Null(AsusProvider.ParsePeltaReply([], 7));
        Assert.Null(AsusProvider.ParsePeltaReply([0xcc, 0x12], 7));
        Assert.Null(AsusProvider.ParsePeltaReply([0xcc, 0x12, 7, 0], 7));             // echo, no level byte
        Assert.Null(AsusProvider.ParsePeltaReply([0xcc, 0x12, 1, 0, 0x55], 7));       // a key update
        Assert.Null(AsusProvider.ParsePeltaReply(Pad(65, 0xcc, 0xff, 0xaa), 7));      // NAK in bytes 1-2
        Assert.Null(AsusProvider.ParsePeltaReply(Pad(64, 0xcc, 0x12, 8, 0, 0, 0xff, 0xaa), 8)); // NAK in bytes 5-6
        Assert.Null(AsusProvider.ParsePeltaReply([0xcc, 0x12, 8, 0], 8));             // charging echo, no state: unknown
        Assert.Equal(0, AsusProvider.ParsePeltaReply(PeltaReply(8, charging: 0), 8));
        Assert.Equal(1, AsusProvider.ParsePeltaReply(PeltaReply(8, charging: 1), 8));
        Assert.Equal(0, AsusProvider.ParsePeltaReply(PeltaReply(8, charging: 2), 8)); // only 1 is charging
        Assert.Equal(64, AsusProvider.ParsePeltaReply(PeltaReply(7, 64)[1..], 7));    // no report id
    }

    [Fact]
    public async Task PeltaThatVanishesMidPollKeepsItsIconWithoutALevelOrChargingState()
    {
        var hid = new FakeHid(Info(0x0b05, 0x1b84, 3, 0xff00, 1, "pelta"));
        hid.GoneAfterWrite.Add("pelta");
        var status = Assert.Single(await new AsusProvider(hid).PollAsync());
        Assert.Equal(("asus:rog-pelta", (int?)null, false, false), (status.Key, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(1, hid.Closes);
        Assert.Equal(Pad(64, 0xcc, 0x12, 7), Assert.Single(hid.Writes));
    }

    [Fact]
    public async Task PeltaThatCannotBeOpenedTriesTheNextCollection()
    {
        var hid = new FakeHid(Info(0x0b05, 0x1b84, 3, 0xff00, 1, "pelta-a"), Info(0x0b05, 0x1b84, 3, 0xff00, 1, "pelta-b"));
        hid.Unopenable.Add("pelta-a");
        hid.Answers["pelta-b"] = new([PeltaReply(7, 77), PeltaReply(8, charging: 1)]);
        var status = Assert.Single(await new AsusProvider(hid).PollAsync());
        Assert.Equal((77, true, true), (status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["pelta-b"], hid.Opened);
    }

    // ---- ASUS ROG Strix Scope RX TKL Wireless (#693) ----
    private static byte[] Keyboard(int level, int charging = 0) => Pad(64, 0x12, 1, 0, 0, 0, (byte)level, 5, 0, (byte)charging);

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(0, 1, 0, true)]
    [InlineData(100, 0, 100, false)]
    [InlineData(77, 2, 77, false)]
    [InlineData(101, 0, null, false)]
    [InlineData(255, 1, null, false)]
    public void DirectKeyboardKeepsZeroRefusesOutOfRangeAndChargesOnlyOnOne(int raw, int state, int? level, bool charging)
    {
        var result = AsusProvider.ParseDirectKeyboard(Keyboard(raw, state));
        Assert.Equal(level, result?.Level);
        if (result is { } got) Assert.Equal(charging, got.Charging);
    }

    [Fact]
    public void DirectKeyboardTruncatedAndGarbageRepliesAreNotReadings()
    {
        Assert.Null(AsusProvider.ParseDirectKeyboard([]));
        Assert.Null(AsusProvider.ParseDirectKeyboard([0x12]));
        Assert.Null(AsusProvider.ParseDirectKeyboard([0x12, 1, 0, 0, 0, 50]));          // no charging byte
        Assert.False(AsusProvider.IsDirectKeyboardReply([0x12, 1, 0, 0, 0, 50, 0, 0])); // one byte short
        Assert.Null(AsusProvider.ParseDirectKeyboard(Pad(22, 0x12, 7, 50, 50, 50, 50, 50)));
        Assert.Null(AsusProvider.ParseDirectKeyboard(Pad(22, 0xff, 0xaa)));
        Assert.Null(AsusProvider.ParseDirectKeyboard(new byte[64]));
        Assert.Equal(71, AsusProvider.ParseDirectKeyboard([0, .. Keyboard(71)])?.Level); // report id 0 in front
    }

    [Fact]
    public async Task DirectKeyboardThatVanishesMidPollGivesNoIcon()
    {
        var hid = new FakeHid(Info(0x0b05, 0x1a07, 1, 0xff00, 1, "if1-ff00"), Info(0x0b05, 0x1a07, 0, 1, 6, "if0-kbd"));
        hid.GoneAfterWrite.Add("if1-ff00");
        Assert.Empty(await new AsusProvider(hid).PollAsync());
        Assert.Equal(["if1-ff00"], hid.Opened);
        Assert.Equal(Pad(65, 0, 0x12, 1), Assert.Single(hid.Writes));
    }

    // ---- Rapoo VT9 Pro (#109) ----
    private static HidDeviceInfo Rapoo(int pid, int iface, int page, int usage, string path) => Info(0x24ae, pid, iface, page, usage, path, "Rapoo Gaming Device");

    [Fact]
    public void Vt9ProCandidatesKeepDuplicateUsagesByPathInSourceOrder()
    {
        var infos = new[]
        {
            Rapoo(0x185a, 1, 0xff00, 14, "e"), Rapoo(0x185a, 1, 0xff00, 2, "two-a"), Rapoo(0x185a, 1, 0xff00, 2, "two-b"),
            Rapoo(0x185a, 1, 0xff00, 2, "two-a"), Rapoo(0x185a, 2, 0xff00, 2, "other-iface"), Rapoo(0x185a, 1, 0xff00, 3, "other-usage"),
            Rapoo(0x185a, 1, 1, 2, "pointer"), Rapoo(0x418a, 1, 0xff00, 2, "cable"), Info(0x1234, 0x185a, 1, 0xff00, 2, "foreign")
        };
        Assert.Equal(["two-a", "two-b", "e"], RapooProvider.Vt9ProCandidates(infos, 0x185a).Select(i => Encoding.UTF8.GetString(i.Path)));
        Assert.Equal(["cable"], RapooProvider.Vt9ProCandidates(infos, 0x418a).Select(i => Encoding.UTF8.GetString(i.Path)));
        Assert.Empty(RapooProvider.Vt9ProCandidates([], 0x185a));
    }

    [Fact]
    public async Task Vt9ProCableAloneShowsChargingWithoutInventingALevel()
    {
        var hid = new FakeHid(Rapoo(0x418a, 1, 0xff00, 2, "cable"));
        var status = Assert.Single(await new RapooProvider(hid, new FakeClock()).PollAsync());
        Assert.Equal(("rapoo:185a", "Rapoo VT9 Pro", (int?)null, true, true), (status.Key, status.Name, status.Level, status.Charging, status.Online));
    }

    [Fact]
    public async Task Vt9ProRespondingCableWinsOverTheReceiver()
    {
        var hid = new FakeHid(Rapoo(0x185a, 1, 0xff00, 2, "receiver"), Rapoo(0x418a, 1, 0xff00, 2, "cable"));
        hid.Replies["receiver"] = new([Convert.FromHexString("BBB04220030132")]);   // 50 %, not charging
        hid.Replies["cable"] = new([Convert.FromHexString("BBB0422003013C")]);      // 60 %, not charging
        var status = Assert.Single(await new RapooProvider(hid, new FakeClock()).PollAsync());
        Assert.Equal((60, false), (status.Level, status.Charging));
    }

    [Fact]
    public async Task Vt9ProSilentCableMarksTheReceiversLevelCharging()
    {
        var hid = new FakeHid(Rapoo(0x185a, 1, 0xff00, 2, "receiver"), Rapoo(0x418a, 1, 0xff00, 2, "cable"));
        hid.Replies["receiver"] = new([Convert.FromHexString("BBB04220030132")]);
        var status = Assert.Single(await new RapooProvider(hid, new FakeClock()).PollAsync());
        Assert.Equal((50, true), (status.Level, status.Charging));
    }

    [Fact]
    public async Task Vt9ProKeepsItsLastLevelGreyedWhileTheReceiverIsPluggedIn()
    {
        var clock = new FakeClock(); var hid = new FakeHid(Rapoo(0x185a, 1, 0xff00, 2, "receiver"));
        hid.Replies["receiver"] = new([Convert.FromHexString("BBB04220030232")]);   // 50 %, charging
        var provider = new RapooProvider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        clock.UnixSeconds += 3600;                                                     // far past ASLEEP_KEEP
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((50, false, false, true), (kept.Level, kept.Charging, kept.Online, kept.Asleep));
    }

    [Fact]
    public async Task Vt9ProThatVanishesMidReadKeepsItsGreyedLevel()
    {
        var hid = new FakeHid(Rapoo(0x185a, 1, 0xff00, 2, "receiver"));
        hid.Replies["receiver"] = new([Convert.FromHexString("BBB04220030164")]);
        var provider = new RapooProvider(hid, new FakeClock());
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level);
        hid.ReadFails.Add("receiver");                                                // reads now throw
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((100, false), (kept.Level, kept.Online));
    }

    [Fact]
    public async Task Vt9ProReceiverAndCableShareOneListeningBudgetPerPoll()
    {
        // Each path listens ~4 s; a budget per id let one silent poll block ~24 s (PR #1 review).
        HidDeviceInfo[] receiver = [Rapoo(0x185a, 1, 0xff00, 2, "r-two-a"), Rapoo(0x185a, 1, 0xff00, 2, "r-two-b"), Rapoo(0x185a, 1, 0xff00, 14, "r-e")];
        HidDeviceInfo[] cable = [Rapoo(0x418a, 1, 0xff00, 2, "c-two-a"), Rapoo(0x418a, 1, 0xff00, 2, "c-two-b"), Rapoo(0x418a, 1, 0xff00, 14, "c-e")];
        var both = new FakeHid([.. receiver, .. cable]);
        var status = Assert.Single(await new RapooProvider(both, new FakeClock()).PollAsync());
        Assert.Equal((null, true), (status.Level, status.Charging));                  // the cable alone still says charging
        Assert.Equal(["r-two-a", "r-two-b", "c-two-a"], both.Opened);                // three paths in all, one left for the cable

        var receiverOnly = new FakeHid(receiver);                                    // the full deep scan without a cable
        Assert.Empty(await new RapooProvider(receiverOnly, new FakeClock()).PollAsync());
        Assert.Equal(["r-two-a", "r-two-b", "r-e"], receiverOnly.Opened);
    }

    // ---- Inphic IN6 (#691) ----
    private static HidDeviceInfo[] InphicStatus(int pid, string prefix) => [Info(0x1d57, pid, 2, 0x000a, 0, prefix + "-status"), Info(0x1d57, pid, 1, 1, 2, prefix + "-mouse")];

    [Fact]
    public async Task In6OnItsCableJoinsTheReceiversIconWithoutABorrowedLevel()
    {
        var hid = new FakeHid(InphicStatus(0xfa41, "wd"));
        hid.Replies["wd-status"] = new([[3, 0x41, 0x40, 3, 0x3b]]);
        var status = Assert.Single(await new InphicProvider(hid, new FakeClock()).PollAsync());
        Assert.Equal(("inphic:fa60", "Inphic IN6", (int?)null, true), (status.Key, status.Name, status.Level, status.Charging));
    }

    [Fact]
    public async Task In6CableRefusesAnotherModelsFrameAndGarbage()
    {
        var hid = new FakeHid(InphicStatus(0xfa41, "wd"));
        hid.Replies["wd-status"] = new([[3, 0x55, 0x40, 1, 0x1f], [3, 0x41], [0xff, 0xff, 0xff, 0xff, 0xff], [3, 0x41, 0x40, 1, 101]]);
        Assert.Empty(await new InphicProvider(hid, new FakeClock()).PollAsync());
    }

    [Fact]
    public async Task In6CablePulledOutReturnsTheKeptLevelOnBattery()
    {
        var clock = new FakeClock(); var receiver = InphicStatus(0xfa60, "as"); var cable = InphicStatus(0xfa41, "wd");
        var both = new FakeHid([.. receiver, .. cable]);
        both.Replies["as-status"] = new([[3, 0x41, 0x40, 1, 0x43]]);
        both.Replies["wd-status"] = new([[3, 0x41, 0x40, 3, 0x3b]]);
        var provider = new InphicProvider(both, clock);
        var joined = Assert.Single(await provider.PollAsync());
        Assert.Equal(("inphic:fa60", 67, true), (joined.Key, joined.Level, joined.Charging));
        // the cable comes out: the next poll sees only the (silent) receiver
        both.Infos = receiver;
        clock.UnixSeconds += 30;
        var back = Assert.Single(await provider.PollAsync());
        Assert.Equal((67, false), (back.Level, back.Charging));
    }
}
