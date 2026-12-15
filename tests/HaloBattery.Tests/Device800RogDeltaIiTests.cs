using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.AsusTestWire;

namespace HaloBattery.Tests;

/// <summary>
/// #800: the ASUS ROG Delta II headset on its 2.4 GHz receiver (0B05:1AFA, Phantom Blade Zero
/// edition 0B05:1E6B) is read with the ROG Pelta exchange: CC 12 07 (level in byte 6) first and,
/// only when that gives no level, field CC 12 09 (level in byte 5), then CC 12 08 charging.
/// Strict replays: every write and read is pinned, so an extra request fails the test.
/// </summary>
public sealed class Device800RogDeltaIiTests
{
    private const string Id = "delta";

    // The reporter's Diagnostics: VID=0b05 PID=1afa if=3 with 000c:0001, ff13:0001, 000b:0005, ff00:0001.
    private static HidDeviceInfo Col(int page, int usage, int col, int pid = 0x1afa, string instance = "delta") =>
        Info(pid, 3, page, usage, $@"\\?\hid#vid_0b05&pid_{pid:x4}&mi_03&col{col:00}#8&{instance}&0&000{col}#{{guid}}",
            pid == 0x1e6b ? "ROG DELTA II-PBZ (2.4GHz)" : "ROG DELTA II (2.4GHz)");
    private static HidDeviceInfo[] Reporter(int pid = 0x1afa, string instance = "delta") =>
        [Col(0x000c, 1, 1, pid, instance), Col(0xff13, 1, 2, pid, instance), Col(0x000b, 5, 3, pid, instance), Col(0xff00, 1, 4, pid, instance)];
    private static HidDeviceInfo Ff00(HidDeviceInfo[] layout) => layout[3];

    private static byte[] Request(int field) => Packet(64, 0xcc, 0x12, (byte)field);
    /// <summary>A 64-byte CC 12 &lt;field&gt; frame with one value byte set; without the leading CC when reportId is false.</summary>
    private static byte[] Frame(int field, int at, int value, bool reportId = true)
    { var frame = Packet(64, 0xcc, 0x12, (byte)field); frame[at] = (byte)value; return reportId ? frame : frame[1..]; }
    private static byte[] Level07(int level, bool reportId = true) => Frame(7, 6, level, reportId);
    private static byte[] Level09(int level, bool reportId = true) => Frame(9, 5, level, reportId);
    private static byte[] Charging08(int state, bool reportId = true) => Frame(8, 5, state, reportId);
    private static readonly byte[]?[] Silent = [null, null, null, null];

    private static void Begin(List<HidReplayStep> steps, HidDeviceInfo info, string id = Id)
    { steps.Add(Open(info, id)); steps.Add(Read(64, 1, id: id)); }
    private static void Exchange(List<HidReplayStep> steps, int field, byte[]?[] reads, string id = Id)
    { steps.Add(Write(Request(field), id)); foreach (var r in reads) steps.Add(Read(64, 300, r, id)); }
    private static byte[]?[] Reply(byte[] frame) => [frame];

    private static async Task<(DeviceStatus Status, string Diagnostics)> PollOne(List<HidReplayStep> steps)
    {
        var test = new AsusTestTransport(steps); var provider = test.Provider();
        var status = Assert.Single(await provider.PollAsync());
        test.Complete();
        return (status, string.Join("\n", provider.Diagnostics));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(2, false)]
    public async Task ReporterLayoutOpensOnlyFf00AndA07LevelNeverAsks09(int state, bool charging)
    {
        var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate(layout) };
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Reply(Level07(64)));
        Exchange(steps, 8, Reply(Charging08(state)));
        steps.Add(Close(Id));
        var (status, text) = await PollOne(steps);
        Assert.Equal(("asus:rog-delta-ii", "ROG Delta II", "headset", "asus"), (status.Key, status.Name, status.Kind, status.Source));
        Assert.Equal((64, charging, true, true), (status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Contains("[ASUS] ROG Delta II pid=1afa usage=ff00:0001", text);
        Assert.Contains("    battery reply: cc 12 07 00 00 00 40", text);
        Assert.DoesNotContain("level field 09", text);
    }

    [Theory]
    [InlineData("level FE")]
    [InlineData("level 101")]
    [InlineData("NAK in bytes 1-2")]
    [InlineData("NAK in bytes 5-6")]
    [InlineData("no reply")]
    public async Task No07LevelAsksField09AndReadsItsByte5ThenCharging(string why)
    {
        byte[]?[] reply07 = why switch
        {
            "level FE" => Reply(Level07(0xfe)),
            "level 101" => Reply(Level07(101)),
            "NAK in bytes 1-2" => Reply(Packet(64, 0xcc, 0xff, 0xaa)),
            "NAK in bytes 5-6" => Reply(Packet(64, 0xcc, 0x12, 7, 0, 0, 0xff, 0xaa)),
            _ => Silent
        };
        var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate(layout) };
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, reply07);
        Exchange(steps, 9, Reply(Level09(42)));
        Exchange(steps, 8, Reply(Charging08(1)));
        steps.Add(Close(Id));
        var (status, text) = await PollOne(steps);
        Assert.True(status is { Key: "asus:rog-delta-ii", Level: 42, Charging: true, ChargingKnown: true }, why);
        Assert.Contains("    level field 09 reply: cc 12 09 00 00 2a 00 00 00 00 00 00 00 00 00 00", text);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(101, null)]
    [InlineData(0xfe, null)]
    public async Task Field09LevelMustBe0To100(int raw, int? expected)
    {
        var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate(layout) };
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Silent);
        Exchange(steps, 9, Reply(Level09(raw)));
        if (expected is not null) Exchange(steps, 8, Reply(Charging08(0)));
        steps.Add(Close(Id));
        var (status, _) = await PollOne(steps);
        Assert.Equal((expected, expected is not null), (status.Level, status.ChargingKnown));
    }

    [Fact]
    public async Task SilentOrNakField09KeepsTheIconWithoutALevelLikeThePelta()
    {
        foreach (var reply09 in new[] { Silent, Reply(Packet(64, 0xcc, 0x12, 9, 0, 0, 0xff, 0xaa)) })
        {
            var layout = Reporter();
            var steps = new List<HidReplayStep> { Enumerate(layout) };
            Begin(steps, Ff00(layout));
            Exchange(steps, 7, Silent);
            Exchange(steps, 9, reply09);
            steps.Add(Close(Id));
            var (status, _) = await PollOne(steps);
            Assert.Equal(("asus:rog-delta-ii", (int?)null, false, false, true), (status.Key, status.Level, status.Charging, status.ChargingKnown, status.Online));
        }
    }

    [Fact]
    public async Task FramesWithoutTheLeadingReportIdAreReadToo()
    {
        var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate(layout) };
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Reply(Level07(0xfe, reportId: false)));
        Exchange(steps, 9, Reply(Level09(37, reportId: false)));
        Exchange(steps, 8, Reply(Charging08(1, reportId: false)));
        steps.Add(Close(Id));
        var (status, _) = await PollOne(steps);
        Assert.Equal((37, true, true), (status.Level, status.Charging, status.ChargingKnown));

        steps = [Enumerate(layout)];
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Reply(Level07(55, reportId: false)));
        Exchange(steps, 8, Reply(Charging08(0, reportId: false)));
        steps.Add(Close(Id));
        (status, _) = await PollOne(steps);
        Assert.Equal((55, false, true), (status.Level, status.Charging, status.ChargingKnown));
    }

    [Fact]
    public async Task PushedFramesBeforeTheEchoAreSkipped()
    {
        var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate(layout) };
        Begin(steps, Ff00(layout));
        // a connect push (field 00), a pushed level field 09 and a volume report, then the FE echo
        Exchange(steps, 7, [Frame(0, 5, 1), Level09(88), Packet(64, 0x02, 0x01, 0x05), Level07(0xfe)]);
        // another 00 push before the 09 echo
        Exchange(steps, 9, [Frame(0, 5, 1), Level09(73)]);
        Exchange(steps, 8, [Frame(0, 5, 1), Charging08(0)]);
        steps.Add(Close(Id));
        var (status, text) = await PollOne(steps);
        Assert.Equal((73, false, true), (status.Level, status.Charging, status.ChargingKnown));
        Assert.Contains("    event frame skipped: cc 12 00", text);
    }

    [Fact]
    public async Task PhantomBladeZeroReceiverAloneGetsItsOwnKeyAndName()
    {
        var layout = Reporter(0x1e6b);
        var steps = new List<HidReplayStep> { Enumerate(layout) };
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Silent);
        Exchange(steps, 9, Reply(Level09(90)));
        Exchange(steps, 8, Reply(Charging08(0)));
        steps.Add(Close(Id));
        var (status, text) = await PollOne(steps);
        Assert.Equal(("asus:rog-delta-ii-1e6b", "ROG Delta II Phantom Blade Zero", 90), (status.Key, status.Name, status.Level));
        Assert.Contains("[ASUS] ROG Delta II Phantom Blade Zero pid=1e6b usage=ff00:0001", text);
    }

    // PR #818 review: both receivers plugged in, each headset answering with its own level.
    private static void BothAnswer(List<HidReplayStep> steps, HidDeviceInfo[] a, HidDeviceInfo[] b, bool standardSilent, bool pbzSilent)
    {
        steps.Add(Enumerate([.. a, .. b]));
        Begin(steps, Ff00(a), "a");
        if (standardSilent) { Exchange(steps, 7, Silent, "a"); Exchange(steps, 9, Silent, "a"); }
        else { Exchange(steps, 7, Reply(Level07(70)), "a"); Exchange(steps, 8, Reply(Charging08(0)), "a"); }
        steps.Add(Close("a"));
        Begin(steps, Ff00(b), "b");
        Exchange(steps, 7, Silent, "b");
        if (pbzSilent) Exchange(steps, 9, Silent, "b");
        else { Exchange(steps, 9, Reply(Level09(30)), "b"); Exchange(steps, 8, Reply(Charging08(1)), "b"); }
        steps.Add(Close("b"));
    }

    [Fact]
    public async Task BothReceiversAnsweringKeepTwoRowsWithTheirOwnLevels()
    {
        var a = Reporter(0x1afa, "a"); var b = Reporter(0x1e6b, "b");
        var steps = new List<HidReplayStep>();
        BothAnswer(steps, a, b, standardSilent: false, pbzSilent: false);
        var test = new AsusTestTransport(steps);
        var result = (await test.Provider().PollAsync()).ToDictionary(status => status.Key);
        test.Complete();
        Assert.Equal(2, result.Count);
        Assert.Equal(("ROG Delta II", 70, false, true), (result["asus:rog-delta-ii"].Name, result["asus:rog-delta-ii"].Level, result["asus:rog-delta-ii"].Charging, result["asus:rog-delta-ii"].ChargingKnown));
        Assert.Equal(("ROG Delta II Phantom Blade Zero", 30, true, true), (result["asus:rog-delta-ii-1e6b"].Name, result["asus:rog-delta-ii-1e6b"].Level, result["asus:rog-delta-ii-1e6b"].Charging, result["asus:rog-delta-ii-1e6b"].ChargingKnown));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReceiverGoingSilentNeverShowsTheOtherReceiversReading(bool standardGoesSilent)
    {
        var a = Reporter(0x1afa, "a"); var b = Reporter(0x1e6b, "b");
        var steps = new List<HidReplayStep>();
        BothAnswer(steps, a, b, standardSilent: false, pbzSilent: false);
        BothAnswer(steps, a, b, standardSilent: standardGoesSilent, pbzSilent: !standardGoesSilent);
        var test = new AsusTestTransport(steps); var provider = test.Provider();
        var first = (await provider.PollAsync()).ToDictionary(status => status.Key);
        var second = (await provider.PollAsync()).ToDictionary(status => status.Key);
        test.Complete();
        Assert.Equal((70, 30), (first["asus:rog-delta-ii"].Level, first["asus:rog-delta-ii-1e6b"].Level));
        Assert.Equal(2, second.Count);
        var silent = second[standardGoesSilent ? "asus:rog-delta-ii" : "asus:rog-delta-ii-1e6b"];
        var answering = second[standardGoesSilent ? "asus:rog-delta-ii-1e6b" : "asus:rog-delta-ii"];
        Assert.Equal(((int?)null, false, false, true), (silent.Level, silent.Charging, silent.ChargingKnown, silent.Online));
        Assert.Equal(standardGoesSilent ? ((int?)30, true) : (70, false), (answering.Level, answering.Charging));
    }

    [Fact]
    public async Task Ff00Usage1IsTriedFirst()
    {
        var other = Col(0xff00, 2, 5); var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate([other, .. layout]) };
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Reply(Level07(20)));
        Exchange(steps, 8, Reply(Charging08(0)));
        steps.Add(Close(Id));
        var (status, _) = await PollOne(steps);
        Assert.Equal(20, status.Level);
    }

    [Fact]
    public async Task WithoutAnFf00CollectionNothingIsOpenedAndTheIconStays()
    {
        var layout = Reporter()[..3];
        var (status, text) = await PollOne([Enumerate(layout)]);
        Assert.Equal(("asus:rog-delta-ii", (int?)null), (status.Key, status.Level));
        Assert.Contains("[ASUS] ROG Delta II pid=1afa: no 0xFF00 vendor collection", text);
    }

    [Fact]
    public async Task NeighbouringPidsAreNotReadAsADeltaIi()
    {
        var test = new AsusTestTransport([Enumerate([.. Reporter(0x1afb), .. Reporter(0x1e6a, "x")])]);
        Assert.Empty(await test.Provider().PollAsync());
        test.Complete();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PeltaNeverGetsAField09Request(bool silent)
    {
        var pelta = Info(0x1b84, 3, 0xff00, 1, "pelta-ff00", "ROG PELTA");
        var steps = new List<HidReplayStep> { Enumerate(pelta) };
        Begin(steps, pelta, "p");
        Exchange(steps, 7, silent ? Silent : Reply(Level07(0xfe)), "p");
        steps.Add(Close("p"));
        var (status, text) = await PollOne(steps);
        Assert.Equal(("asus:rog-pelta", "ROG Pelta", (int?)null), (status.Key, status.Name, status.Level));
        Assert.DoesNotContain("level field 09", text);
    }

    [Fact]
    public async Task PeltaAndDeltaIiTogetherKeepTwoIcons()
    {
        var pelta = Info(0x1b84, 3, 0xff00, 1, "pelta-ff00", "ROG PELTA"); var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate([pelta, .. layout]) };
        Begin(steps, pelta, "p");
        Exchange(steps, 7, Reply(Level07(77)), "p");
        Exchange(steps, 8, Reply(Charging08(0)), "p");
        steps.Add(Close("p"));
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Silent);
        Exchange(steps, 9, Reply(Level09(33)));
        Exchange(steps, 8, Reply(Charging08(1)));
        steps.Add(Close(Id));
        var test = new AsusTestTransport(steps);
        var result = (await test.Provider().PollAsync()).ToDictionary(status => status.Key);
        test.Complete();
        Assert.Equal((77, false), (result["asus:rog-pelta"].Level, result["asus:rog-pelta"].Charging));
        Assert.Equal((33, true), (result["asus:rog-delta-ii"].Level, result["asus:rog-delta-ii"].Charging));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task ReporterOmniReceiverWithAzothStillReadsNextToTheDeltaIi()
    {
        var control = Receiver("omni", 0xff02); var keyboard = Receiver("omni", 0xff00); var mouse = Receiver("omni", 0xff01);
        var layout = Reporter();
        var steps = new List<HidReplayStep> { Enumerate([control, keyboard, mouse, .. layout]) };
        Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1a85), "pairs");
        Ask(steps, keyboard, Packet(64, 2, 0x12, 1), Keyboard(58, charging: true), "azoth");
        Begin(steps, Ff00(layout));
        Exchange(steps, 7, Reply(Level07(81)));
        Exchange(steps, 8, Reply(Charging08(0)));
        steps.Add(Close(Id));
        var test = new AsusTestTransport(steps);
        var result = (await test.Provider().PollAsync()).ToDictionary(status => status.Key);
        test.Complete();
        Assert.Equal(2, result.Count);
        Assert.Equal(("ROG Azoth", "keyboard", 58, true), (result["asus:rog-azoth"].Name, result["asus:rog-azoth"].Kind, result["asus:rog-azoth"].Level, result["asus:rog-azoth"].Charging));
        Assert.Equal(81, result["asus:rog-delta-ii"].Level);
    }

    [Fact]
    public void ParserReadsField09FromByte5WithOrWithoutTheReportId()
    {
        var frame = Level09(42); frame[6] = 0x63;
        Assert.Equal(42, AsusProvider.ParsePeltaReply(frame, 9));
        Assert.Equal(42, AsusProvider.ParsePeltaReply(frame[1..], 9));
        Assert.Null(AsusProvider.ParsePeltaReply(Level07(42), 9));          // another field's echo
        Assert.Null(AsusProvider.ParsePeltaReply([0xcc, 0x12, 9, 0, 0], 9)); // echo without the level byte
        Assert.Null(AsusProvider.ParsePeltaReply(frame, 7));                 // a 09 frame is not a 07 reply
    }
}
