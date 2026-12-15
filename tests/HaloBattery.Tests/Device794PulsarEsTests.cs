using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;

namespace HaloBattery.Tests;

/// <summary>#794: Pulsar eS LINK Dongle (3710:5602) and the eS mice on their cables
/// (3710:9604 eS Xlite, 3710:9605 eS X2) take the VAXEE feature-report exchange through
/// Providers/Definitions/pulsar_es.json. Strict replays pin every HID call.</summary>
public sealed class Device794PulsarEsTests
{
    private const ushort Pulsar = 0x3710, Dongle = 0x5602, EsXlite = 0x9604, EsX2 = 0x9605;

    private static HidDeviceInfo Info(ushort vid, ushort pid, ushort page, ushort usage, int iface, string product) =>
        new(Encoding.ASCII.GetBytes($"vid_{vid:x4}&pid_{pid:x4}&mi_{iface:x2}&{page:x4}_{usage:x4}"), vid, pid, null, 0, "Pulsar", product, page, usage, iface);

    // The reporter's Diagnostics (Halo 2.0.0): every collection of the eS LINK dongle.
    private static HidDeviceInfo[] ReporterDongle() =>
    [
        Info(Pulsar, Dongle, 0x0001, 0x0006, 0, "Pulsar eS LINK Dongle"),
        Info(Pulsar, Dongle, 0x0001, 0x0002, 1, "Pulsar eS LINK Dongle"),
        Info(Pulsar, Dongle, 0xff00, 0x0001, 1, "Pulsar eS LINK Dongle"),
        Info(Pulsar, Dongle, 0xff05, 0x0001, 1, "Pulsar eS LINK Dongle"),
        Info(Pulsar, Dongle, 0x000c, 0x0001, 1, "Pulsar eS LINK Dongle"),
        Info(Pulsar, Dongle, 0x0001, 0x0080, 1, "Pulsar eS LINK Dongle")
    ];

    // The mouse on its cable as BatteryHub's request form logged it (if1 FF00:0001 and FF05:0001).
    private static HidDeviceInfo[] Cable(ushort pid, string product) =>
    [
        Info(Pulsar, pid, 0x0001, 0x0002, 0, product),
        Info(Pulsar, pid, 0xff00, 0x0001, 1, product),
        Info(Pulsar, pid, 0xff05, 0x0001, 1, product)
    ];

    private static HidDeviceInfo Vendor(HidDeviceInfo[] collections) => collections.Single(info => info.UsagePage == 0xff05 && info.Usage == 1);

    private static byte[] Packet(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }
    private static byte[] Request(byte command) => Packet(64, 0x0e, 0xa5, command, 0x01, 0x01);
    private static byte[] Reply(byte command, byte value, byte status = 0x01) => Packet(64, 0x0e, 0xa5, command, status, 0x01, value);

    private static HidReplayStep Enumerate(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    private static HidReplayStep Open(HidDeviceInfo info, string id) => new(HidReplayOperation.OpenPath) { Request = info.Path, DeviceId = id };
    private static HidReplayStep Send(byte command, string id) => new(HidReplayOperation.SendFeatureReport) { DeviceId = id, Request = Request(command), Result = 64 };
    private static HidReplayStep Feature(int length, byte[] response, string id) => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, ReportId = 14, Length = length, Response = response };
    private static HidReplayStep Close(string id) => new(HidReplayOperation.Close) { DeviceId = id };

    private static IEnumerable<HidReplayStep> Pair(string id, byte level, byte charging) =>
        [Send(0x0b, id), Feature(64, Reply(0x0b, level), id), Send(0x10, id), Feature(64, Reply(0x10, charging), id)];
    private static IEnumerable<HidReplayStep> Silent(string id) =>
        Enumerable.Range(0, 2).SelectMany(_ => new byte[] { 0x0b, 0x10 }.SelectMany(command =>
            new[] { Send(command, id), Feature(64, [], id), Feature(65, [], id) }));
    private static IEnumerable<HidReplayStep> Read(HidDeviceInfo info, string id, IEnumerable<HidReplayStep> exchange) =>
        [Open(info, id), .. exchange, Close(id)];

    private static (GenericHidProtocolProvider Provider, MockHidTransport Hid, ReceiverClock Clock) Create(IEnumerable<HidReplayStep> steps)
    {
        var hid = new MockHidTransport(steps); var clock = new ReceiverClock();
        return (new GenericHidProtocolProvider("pulsar_es", hid, clock, Substitute.For<IGenericHidReportCaps>(), () => clock.UnixSeconds), hid, clock);
    }

    [Fact]
    public async Task ReporterDongleLayoutOpensOnlyTheFf05CollectionAndReadsLevelThenCharging()
    {
        var dongle = ReporterDongle();
        var (provider, hid, _) = Create([Enumerate(Pulsar, dongle), .. Read(Vendor(dongle), "dongle", Pair("dongle", 20, 1))]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es", "Pulsar eS mouse", (int?)100, true, true, true, "mouse", "2.4 GHz receiver", "vaxee"),
            (status.Key, status.Name, status.Level, status.Charging, status.Online, status.ChargingKnown, status.Kind, status.Via, status.Source));
        hid.AssertComplete();
    }

    [Fact]
    public async Task DongleNotChargingAndChargeStateTwoReadAsNotCharging()
    {
        var dongle = ReporterDongle();
        var (provider, hid, _) = Create([Enumerate(Pulsar, dongle), .. Read(Vendor(dongle), "dongle", Pair("dongle", 13, 2))]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)65, false, true), (status.Level, status.Charging, status.ChargingKnown));
        hid.AssertComplete();
    }

    [Fact]
    public void RequestsAndRepliesFollowTheVaxeeFrames()
    {
        var provider = new GenericHidProtocolProvider("pulsar_es", Substitute.For<IHidTransport>());
        Assert.Equal(Request(0x0b), provider.BuildRequest("battery"));
        Assert.Equal(Request(0x10), provider.BuildRequest("charging"));
        Assert.Equal(100, provider.Parse("battery", Reply(0x0b, 20))?.Level);
        Assert.Equal(0, provider.Parse("battery", Reply(0x0b, 0))?.Level);
        Assert.Equal(35, provider.Parse("battery", Reply(0x0b, 7))?.Level);
        Assert.Null(provider.Parse("battery", Reply(0x0b, 21)));
        Assert.Null(provider.Parse("battery", Reply(0x0b, 0xff)));          // not ready
        Assert.Null(provider.Parse("battery", Reply(0xff, 7)));             // busy
        Assert.Null(provider.Parse("battery", Reply(0x10, 7)));             // another command's answer
        Assert.True(provider.Parse("charging", Reply(0x10, 1))?.Charging);
        Assert.False(provider.Parse("charging", Reply(0x10, 0))?.Charging);
        Assert.False(provider.Parse("charging", Reply(0x10, 2))?.Charging);
        Assert.True(provider.Parse("charging", Reply(0x10, 0), cable: true)?.Charging); // the cable counts as charging
        Assert.Null(provider.Parse("charging", Reply(0x0b, 1)));
    }

    [Fact]
    public async Task BusyReplyIsNotTakenAsALevelAndTheNextReadIsUsed()
    {
        var dongle = ReporterDongle(); const string id = "dongle";
        var (provider, hid, _) = Create([Enumerate(Pulsar, dongle), Open(Vendor(dongle), id),
            Send(0x0b, id), Feature(64, Reply(0xff, 7), id), Feature(65, Packet(65, 0x0e, 0xa5, 0x0b, 1, 1, 12), id),
            Send(0x10, id), Feature(64, Reply(0x10, 0), id), Close(id)]);
        Assert.Equal(60, Assert.Single(await provider.PollAsync()).Level);
        hid.AssertComplete();
    }

    [Fact]
    public async Task PendingReplyForTheAskedCommandIsSkipped()
    {
        var dongle = ReporterDongle(); const string id = "dongle";
        var (provider, hid, _) = Create([Enumerate(Pulsar, dongle), Open(Vendor(dongle), id),
            Send(0x0b, id), Feature(64, Reply(0x0b, 5, status: 3), id), Feature(65, Packet(65, 0x0e, 0xa5, 0x0b, 1, 1, 16), id),
            Send(0x10, id), Feature(64, Reply(0x10, 1, status: 3), id), Feature(65, Packet(65, 0x0e, 0xa5, 0x10, 1, 1, 0), id), Close(id)]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)80, false), (status.Level, status.Charging));
        hid.AssertComplete();
    }

    [Fact]
    public async Task EsXliteCableAndDongleShareOneIconTheCableWinsAndTheDongleIsStillAsked()
    {
        var dongle = ReporterDongle(); var cable = Cable(EsXlite, "Pulsar eS Xlite");
        var (provider, hid, _) = Create([Enumerate(Pulsar, [.. dongle, .. cable]),
            .. Read(Vendor(cable), "cable", Pair("cable", 15, 0)),
            .. Read(Vendor(dongle), "dongle", Pair("dongle", 10, 0))]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es", "Pulsar eS Xlite", (int?)75, true, true, "USB cable"),
            (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Via));
        hid.AssertComplete();
    }

    [Fact]
    public async Task ChargingDongleReadingBeatsACableReadingWithoutAChargeAnswer()
    {
        var dongle = ReporterDongle(); var cable = Cable(EsXlite, "Pulsar eS Xlite");
        var cableSteps = new[] { Send(0x0b, "cable"), Feature(64, Reply(0x0b, 15), "cable"), Send(0x10, "cable"), Feature(64, [], "cable"), Feature(65, [], "cable") };
        var (provider, hid, _) = Create([Enumerate(Pulsar, [.. cable, .. dongle]),
            .. Read(Vendor(cable), "cable", cableSteps),
            .. Read(Vendor(dongle), "dongle", Pair("dongle", 12, 1))]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es", "Pulsar eS mouse", (int?)60, true, true, "2.4 GHz receiver"),
            (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Via));
        hid.AssertComplete();
    }

    [Fact]
    public async Task CableWithoutAChargeAnswerKeepsItsLevelWithChargingUnknown()
    {
        var cable = Cable(EsXlite, "Pulsar eS Xlite");
        var (provider, hid, _) = Create([Enumerate(Pulsar, cable), .. Read(Vendor(cable), "cable",
            [Send(0x0b, "cable"), Feature(64, Reply(0x0b, 9), "cable"), Send(0x10, "cable"), Feature(64, [], "cable"), Feature(65, [], "cable")])]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)45, false, false, "USB cable"), (status.Level, status.Charging, status.ChargingKnown, status.Via));
        hid.AssertComplete();
    }

    [Fact]
    public async Task EsX2CableAloneGetsItsOwnRowUnderItsOwnKey()
    {
        var cable = Cable(EsX2, "Pulsar eS X2");
        var (provider, hid, _) = Create([Enumerate(Pulsar, cable), .. Read(Vendor(cable), "cable", Pair("cable", 18, 0))]);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es_x2", "Pulsar eS X2", (int?)90, true, "USB cable"), (status.Key, status.Name, status.Level, status.Charging, status.Via));
        hid.AssertComplete();
    }

    // Review on #825: a USB eS Xlite and a USB eS X2 plugged in together are two different
    // mice. Each keeps its own row, level and key, whatever order Windows lists them in.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EsXliteAndEsX2CablesAtOnceGetTwoRowsWithTheirOwnLevelsAndKeys(bool x2ListedFirst)
    {
        var xlite = Cable(EsXlite, "Pulsar eS Xlite"); var x2 = Cable(EsX2, "Pulsar eS X2");
        var (provider, hid, _) = Create([Enumerate(Pulsar, x2ListedFirst ? [.. x2, .. xlite] : [.. xlite, .. x2]),
            .. Read(Vendor(xlite), "xlite", Pair("xlite", 15, 0)),
            .. Read(Vendor(x2), "x2", Pair("x2", 8, 0))]);
        var statuses = await provider.PollAsync();
        Assert.Equal(2, statuses.Count);
        var a = statuses.Single(status => status.Key == "pulsar_es");
        var b = statuses.Single(status => status.Key == "pulsar_es_x2");
        Assert.Equal(("Pulsar eS Xlite", (int?)75, true, true, "USB cable"), (a.Name, a.Level, a.Charging, a.Online, a.Via));
        Assert.Equal(("Pulsar eS X2", (int?)40, true, true, "USB cable"), (b.Name, b.Level, b.Charging, b.Online, b.Via));
        hid.AssertComplete();
    }

    [Fact]
    public async Task SilentEsX2CableKeepsItsOwnLevelWhileTheEsXliteCableAnswers()
    {
        var xlite = Cable(EsXlite, "Pulsar eS Xlite"); var x2 = Cable(EsX2, "Pulsar eS X2");
        var (provider, hid, clock) = Create([
            Enumerate(Pulsar, [.. xlite, .. x2]), .. Read(Vendor(xlite), "a", Pair("a", 15, 0)), .. Read(Vendor(x2), "b", Pair("b", 8, 0)),
            Enumerate(Pulsar, [.. xlite, .. x2]), .. Read(Vendor(xlite), "c", Pair("c", 14, 0)), .. Read(Vendor(x2), "d", Silent("d"))]);
        Assert.Equal(2, (await provider.PollAsync()).Count);
        clock.Now += 60;
        var statuses = await provider.PollAsync();
        Assert.Equal(2, statuses.Count);
        var a = statuses.Single(status => status.Key == "pulsar_es");
        var b = statuses.Single(status => status.Key == "pulsar_es_x2");
        Assert.Equal(("Pulsar eS Xlite", (int?)70, true), (a.Name, a.Level, a.Online));
        Assert.Equal(("Pulsar eS X2", (int?)40, false, true), (b.Name, b.Level, b.Online, b.Asleep));
        hid.AssertComplete();
    }

    [Fact]
    public async Task BothCablesAndTheDongleGiveTheXliteHandoffRowAndASeparateX2Row()
    {
        var dongle = ReporterDongle(); var xlite = Cable(EsXlite, "Pulsar eS Xlite"); var x2 = Cable(EsX2, "Pulsar eS X2");
        var (provider, hid, _) = Create([Enumerate(Pulsar, [.. dongle, .. x2, .. xlite]),
            .. Read(Vendor(xlite), "xlite", Pair("xlite", 15, 0)),
            .. Read(Vendor(dongle), "dongle", Pair("dongle", 10, 0)),
            .. Read(Vendor(x2), "x2", Pair("x2", 8, 0))]);
        var statuses = await provider.PollAsync();
        Assert.Equal(2, statuses.Count);
        var a = statuses.Single(status => status.Key == "pulsar_es");
        var b = statuses.Single(status => status.Key == "pulsar_es_x2");
        Assert.Equal(("Pulsar eS Xlite", (int?)75, "USB cable"), (a.Name, a.Level, a.Via));
        Assert.Equal(("Pulsar eS X2", (int?)40, "USB cable"), (b.Name, b.Level, b.Via));
        hid.AssertComplete();
    }

    // The dongle doesn't say which eS model is paired, and only the eS Xlite's dongle-to-cable
    // handoff is confirmed, so an eS X2 cable next to an answering dongle stays its own row.
    [Fact]
    public async Task EsX2CableNextToTheDongleKeepsItsOwnRow()
    {
        var dongle = ReporterDongle(); var x2 = Cable(EsX2, "Pulsar eS X2");
        var (provider, hid, _) = Create([Enumerate(Pulsar, [.. dongle, .. x2]),
            .. Read(Vendor(dongle), "dongle", Pair("dongle", 12, 0)),
            .. Read(Vendor(x2), "x2", Pair("x2", 8, 0))]);
        var statuses = await provider.PollAsync();
        Assert.Equal(2, statuses.Count);
        var a = statuses.Single(status => status.Key == "pulsar_es");
        var b = statuses.Single(status => status.Key == "pulsar_es_x2");
        Assert.Equal(("Pulsar eS mouse", (int?)60, "2.4 GHz receiver"), (a.Name, a.Level, a.Via));
        Assert.Equal(("Pulsar eS X2", (int?)40, "USB cable"), (b.Name, b.Level, b.Via));
        hid.AssertComplete();
    }

    // Review on #825 (round 2): one eS X2 moves from the dongle to its USB cable while the
    // dongle stays plugged in but no longer answers. The dongle doesn't report which model is
    // paired, so nothing ties its old row to the X2 cable: that row keeps its last level greyed
    // (asleep) for 300 seconds after the dongle's last answer, next to the live cable row, and
    // then disappears while the dongle is still listed.
    [Fact]
    public async Task EsX2MovedFromTheDongleToItsCableLeavesTheSilentDongleRowGreyedFor300Seconds()
    {
        var dongle = ReporterDongle(); var x2 = Cable(EsX2, "Pulsar eS X2");
        var (provider, hid, clock) = Create([
            Enumerate(Pulsar, dongle), .. Read(Vendor(dongle), "d1", Pair("d1", 11, 0)),
            Enumerate(Pulsar, [.. dongle, .. x2]), .. Read(Vendor(dongle), "d2", Silent("d2")), .. Read(Vendor(x2), "x2", Pair("x2", 12, 1)),
            Enumerate(Pulsar, [.. dongle, .. x2]), .. Read(Vendor(dongle), "d3", Silent("d3")), .. Read(Vendor(x2), "x3", Pair("x3", 12, 1)),
            Enumerate(Pulsar, [.. dongle, .. x2]), .. Read(Vendor(dongle), "d4", Silent("d4")), .. Read(Vendor(x2), "x4", Pair("x4", 11, 1))]);

        // Poll 1: only the dongle, with the X2 paired to it, answers under the shared key.
        var paired = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es", "Pulsar eS mouse", (int?)55, false, true, "2.4 GHz receiver"),
            (paired.Key, paired.Name, paired.Level, paired.Charging, paired.Online, paired.Via));
        double answered = clock.Now; // the fake clock also moves through the reader's retry waits

        // Poll 2, 15 s later: the X2 is on its cable and answers; the dongle is still listed but silent.
        clock.Now = answered + 15;
        var moved = await provider.PollAsync();
        Assert.Equal(new[] { "pulsar_es", "pulsar_es_x2" }, moved.Select(status => status.Key));
        var old = moved[0]; var cable = moved[1];
        Assert.Equal(("Pulsar eS mouse", (int?)55, false, true, false, false, ""),
            (old.Name, old.Level, old.Online, old.Asleep, old.Charging, old.ChargingKnown, old.Via));
        Assert.Equal(("Pulsar eS X2", (int?)60, true, true, false, "USB cable"),
            (cable.Name, cable.Level, cable.Charging, cable.Online, cable.Asleep, cable.Via));

        // Just under 300 s after the dongle's last answer (298 s plus the silent read's retry
        // waits) its row is still greyed with 55 %.
        clock.Now = answered + 298;
        var stillGreyed = await provider.PollAsync();
        Assert.Equal(new[] { "pulsar_es", "pulsar_es_x2" }, stillGreyed.Select(status => status.Key));
        Assert.Equal(((int?)55, false, true), (stillGreyed[0].Level, stillGreyed[0].Online, stillGreyed[0].Asleep));
        Assert.Equal(((int?)60, true), (stillGreyed[1].Level, stillGreyed[1].Online));

        // At 300 s the dongle row is gone although the dongle is still listed; the cable row stays.
        clock.Now = answered + 300;
        var after = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es_x2", "Pulsar eS X2", (int?)55, true, true, "USB cable"),
            (after.Key, after.Name, after.Level, after.Charging, after.Online, after.Via));
        hid.AssertComplete();
    }

    [Fact]
    public void TheEsXliteCableAndTheDongleShareTheOriginalKeyAndTheEsX2HasItsOwn()
    {
        var provider = new GenericHidProtocolProvider("pulsar_es", Substitute.For<IHidTransport>());
        Assert.Equal(new[] { "pulsar_es", "pulsar_es_x2" }, provider.Definition.Groups.Select(group => group.Key));
        Assert.Equal("pulsar_es", provider.Model(EsXlite)?.Key);
        Assert.Equal("pulsar_es", provider.Model(Dongle)?.Key);
        Assert.Equal("pulsar_es_x2", provider.Model(EsX2)?.Key);
    }

    [Fact]
    public async Task SilentDongleKeepsTheLastLevelAsleepForAtMost300Seconds()
    {
        var dongle = ReporterDongle(); var info = Vendor(dongle);
        var (provider, hid, clock) = Create([
            Enumerate(Pulsar, dongle), .. Read(info, "a", Pair("a", 14, 1)),
            Enumerate(Pulsar, dongle), .. Read(info, "b", Silent("b")),
            Enumerate(Pulsar, dongle), .. Read(info, "c", Silent("c"))]);
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);
        clock.Now += 60;
        var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar_es", (int?)70, false, true, false, false),
            (asleep.Key, asleep.Level, asleep.Online, asleep.Asleep, asleep.Charging, asleep.ChargingKnown));
        clock.Now += 300;
        Assert.Empty(await provider.PollAsync());
        hid.AssertComplete();
    }

    [Theory]
    [InlineData(0x5502, 0xff02, 0x0002)] // CompX 8K receiver read by PulsarProvider
    [InlineData(0x5502, 0xff05, 0x0001)]
    [InlineData(0x3524, 0xff05, 0x0001)]
    [InlineData(0x5604, 0xff05, 0x0001)] // Bibimbap /pMouse ids
    [InlineData(0x9606, 0xff05, 0x0001)]
    [InlineData(0x9602, 0xff05, 0x0001)]
    [InlineData(0x5603, 0xff05, 0x0001)]
    [InlineData(0x5602, 0xff00, 0x0001)] // the eS dongle's other vendor collection
    [InlineData(0x5602, 0xff05, 0x0002)]
    [InlineData(0x9604, 0xff00, 0x0001)]
    [InlineData(0x9604, 0xff05, 0x0000)] // each cable binding keeps its usage 1 gate
    [InlineData(0x9605, 0xff05, 0x0002)]
    public async Task OtherPulsarIdsAndCollectionsAreNeverOpened(int pid, int page, int usage)
    {
        var (provider, hid, _) = Create([Enumerate(Pulsar,
            Info(Pulsar, (ushort)pid, (ushort)page, (ushort)usage, 1, "Pulsar 8K Dongle"),
            Info(Pulsar, (ushort)pid, 0x0001, 0x0002, 0, "Pulsar 8K Dongle"))]);
        Assert.Empty(await provider.PollAsync());
        hid.AssertComplete();
    }

    [Fact]
    public async Task VaxeeIdsStayWithTheVaxeeDefinition()
    {
        // pulsar_es enumerates only 0x3710, so a VAXEE dongle is never asked by it...
        var (provider, hid, _) = Create([Enumerate(Pulsar)]);
        Assert.Empty(await provider.PollAsync());
        hid.AssertComplete();
        Assert.Equal(new[] { 0x3710 }, provider.Definition.VendorIds);
        // ...and the VAXEE definition still enumerates only 0x3057 under its own key.
        var vaxee = GenericHidDefinitions.Get("vaxee");
        Assert.Equal(new[] { 0x3057 }, vaxee.VendorIds);
        Assert.Equal("vaxee", Assert.Single(vaxee.Groups).Key);
        var vaxeeHid = new MockHidTransport([Enumerate(0x3057, Info(0x3057, 0x2001, 0xff05, 0, 1, "VXD02 4K Dongle") with { Path = "v"u8.ToArray() }),
            new(HidReplayOperation.OpenPath) { Request = "v"u8.ToArray(), DeviceId = "v" },
            .. Pair("v", 17, 0), Close("v")]);
        var clock = new ReceiverClock();
        var status = Assert.Single(await new GenericHidProtocolProvider("vaxee", vaxeeHid, clock, Substitute.For<IGenericHidReportCaps>(), () => clock.UnixSeconds).PollAsync());
        Assert.Equal(("vaxee", "VAXEE mouse", (int?)85), (status.Key, status.Name, status.Level));
        vaxeeHid.AssertComplete();
    }

    [Fact]
    public void RegistryAdmitsTheReaderUnderTheVaxeeToggle()
    {
        static IEnumerable<string> Definitions(IEnumerable<IDeviceProvider> providers) =>
            providers.OfType<GenericHidProtocolProvider>().Select(provider => provider.Definition.Name);
        var all = ProviderRegistry.Create(new(), Substitute.For<IHidTransport>());
        Assert.Contains("pulsar_es", Definitions(all));
        Assert.Equal("vaxee", all.OfType<GenericHidProtocolProvider>().Single(provider => provider.Definition.Name == "pulsar_es").Name);
        var off = ProviderRegistry.Create(new() { DisabledProviders = new HashSet<string> { "vaxee" } }, Substitute.For<IHidTransport>());
        Assert.DoesNotContain("pulsar_es", Definitions(off));
        Assert.DoesNotContain("vaxee", Definitions(off));
    }
}
