using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #728: LeadJoy controller (Saber Plus) on its LiteEMF dongle 4131:3519 in XInput mode. XInput says
// wired at full grade and Windows.Gaming.Input has only its 1000/1000 placeholder (the reporter's
// diagnostics), so the level is read from the dongle's FF80:0001 collection.
// The answer frame is the Saber Plus capture documented by Voltide (LeadjoyProvider.cs, e62007d):
//   A5 1A CC 83 A1 63 0E A1 65 00 A1 72 83 A2 6D 62 4D A2 73 62 00 A2 63 73 00 69
//   = {"c":14,"e":0,"r":{"mb":77,"sb":0,"cs":0}}
public sealed class Device728LeadjoyTests
{
    private static byte[] H(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static readonly byte[] Capture = H("A5 1A CC 83 A1 63 0E A1 65 00 A1 72 83 A2 6D 62 4D A2 73 62 00 A2 63 73 00 69");

    // A frame like the capture with other values; the checksum is recomputed.
    private static byte[] Answer(byte level = 77, byte cs = 0, byte command = 14, byte error = 0, bool reportId = false)
    {
        var f = Capture.ToArray(); f[6] = command; f[9] = error; f[16] = level; f[24] = cs;
        f[^1] = (byte)f[..^1].Sum(b => b);
        var r = new byte[reportId ? 65 : 64]; f.CopyTo(r, reportId ? 1 : 0); return r;
    }

    private static HidDeviceInfo Collection(string path = "vendor", ushort page = LeadjoyBatteryReader.Page, ushort usage = LeadjoyBatteryReader.Usage, int iface = 4) =>
        ScriptedHidTransport.Info(path, LeadjoyBatteryReader.Vid, LeadjoyBatteryReader.Pid, page, usage, iface, "Controller");

    [Fact]
    public void TheCaptureIsAReading()
    {
        var got = LeadjoyBatteryReader.ParseAnswer(Capture);
        Assert.NotNull(got);
        Assert.Equal((77, false, true, "LeadJoy controller"), (got.Level, got.Charging, got.ChargingKnown, got.Name));
    }

    // #728 confirmation (issuecomment-7681019508): the reporter's Saber Plus on its dongle with the
    // cable in, from the [LeadJoy] answer line of their Diagnostics: mb 0x38 = 56 %, cs 1.
    private static readonly byte[] ChargingCapture = H("A5 1A CC 83 A1 63 0E A1 65 00 A1 72 83 A2 6D 62 38 A2 73 62 00 A2 63 73 01 55");

    [Fact]
    public void TheReportersChargingAnswerIsAReading()
    {
        var got = LeadjoyBatteryReader.ParseAnswer([.. ChargingCapture, .. new byte[38]]);
        Assert.NotNull(got);
        Assert.Equal((56, true, true), (got.Level, got.Charging, got.ChargingKnown));
    }

    [Fact]
    public void TheRequestIsTheBatteryQueryAfterReportIdZero()
    {
        var r = LeadjoyBatteryReader.Request();
        Assert.Equal(65, r.Length);
        Assert.Equal(H("00 A5 08 CC 81 A1 63 0E 0C"), r[..9]);
        Assert.All(r[9..], b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(1, true, true)]
    [InlineData(2, false, false)]
    public void ChargingComesFromCs(byte cs, bool charging, bool known)
    {
        var got = LeadjoyBatteryReader.ParseAnswer(Answer(cs: cs))!;
        Assert.Equal((charging, known), (got.Charging, got.ChargingKnown));
    }

    [Fact]
    public void AReadWithTheZeroReportIdIsParsedToo() => Assert.Equal(64, LeadjoyBatteryReader.ParseAnswer(Answer(64, reportId: true))!.Level);

    [Fact]
    public void ABadChecksumIsRefused() { var f = Answer(); f[25] ^= 1; Assert.Null(LeadjoyBatteryReader.ParseAnswer(f)); }

    [Fact]
    public void AnErrorOrAnotherCommandIsNotAReading()
    {
        Assert.Null(LeadjoyBatteryReader.ParseAnswer(Answer(error: 3)));
        Assert.Null(LeadjoyBatteryReader.ParseAnswer(Answer(command: 42)));
        Assert.Null(LeadjoyBatteryReader.ParseAnswer(Capture[..20]));
        Assert.Null(LeadjoyBatteryReader.ParseAnswer([]));
    }

    [Theory]
    [InlineData(0)] [InlineData(101)]
    public void ALevelOutsideOneToOneHundredIsNotAReading(byte level) => Assert.Null(LeadjoyBatteryReader.ParseAnswer(Answer(level)));

    private static (ControllerBatteryReading? Got, List<string> Diag, ScriptedHidTransport Hid, ScriptedHidDevice Device) RunRead(byte[][] replies, params HidDeviceInfo[] infos)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(infos.Length == 0 ? [Collection()] : infos) { Clock = clock };
        var device = new ScriptedHidDevice([[], .. replies]);   // nothing queued: the drain stops at once
        hid.Next.Enqueue(device);
        var diag = new List<string>();
        return (new LeadjoyBatteryReader(hid, clock).ReadConnected(diag), diag, hid, device);
    }

    [Fact]
    public void AmbiguousPathsOrWrongInterfaceDoNotOpenAnyDevice()
    {
        foreach (var infos in new[] { new[] { Collection(iface: 3) }, new[] { Collection("first"), Collection("second") } })
        {
            var (got, _, hid, _) = RunRead([Answer(64)], infos);
            Assert.Null(got);
            Assert.Empty(hid.Opened);
        }
    }

    [Fact]
    public void ALiveControllerIsReadOnItsVendorCollectionOnly()
    {
        var (got, _, hid, device) = RunRead([Answer(64)],
            Collection("xinput", 0x0001, 0x0005, 0), Collection("consumer", 0x000C, 0x0001, 2), Collection("mouse", 0x0001, 0x0002, 3), Collection());
        Assert.Equal(64, got!.Level);
        Assert.Equal(new[] { "vendor" }, hid.Opened);
        Assert.Equal(LeadjoyBatteryReader.Request(), Assert.Single(device.Writes));
        Assert.Equal(1, device.Closed);
    }

    [Fact]
    public void FramesForOtherCommandsAreSkipped()
    {
        var (got, diag, _, _) = RunRead([Answer(command: 42), H("01 02 03"), Answer(55)]);
        Assert.Equal(55, got!.Level);
        Assert.Contains("other frame skipped", string.Join("\n", diag));
    }

    [Fact]
    public void ASilentDongleIsAskedTwiceThenReportsNothing()
    {
        var (got, diag, _, device) = RunRead([]);
        Assert.Null(got);
        Assert.Equal(2, device.Writes.Count);
        Assert.Contains("no battery answer", string.Join("\n", diag));
    }

    // --- the controller provider: the dongle supplies the level for the slot it occupies

    private sealed class Source(ControllerSnapshot snapshot) : IControllerSnapshotSource
    { public Task<ControllerSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(snapshot); }
    private static WgiReading Placeholder() =>
        new(LeadjoyBatteryReader.Vid, LeadjoyBatteryReader.Pid, "Controlador de Xbox 360 para Windows", false, "Discharging", 1000, 1000);

    [Fact]
    public async Task TheDongleReadingReplacesWiredFull()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], Answer(77, cs: 1)));
        var source = new Source(new([new(0, true, 1, 3)], [Placeholder()]));
        var res = await new ControllerProvider(source, hid, clock).PollAsync();
        var only = Assert.Single(res);
        Assert.Equal(("xinput:0", "LeadJoy controller", (int?)77, true, true), (only.Key, only.Name, only.Level, only.Charging, only.ChargingKnown));
    }

    [Fact]
    public async Task NoAnswerShowsNoLevelRatherThanWiredFull()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        var source = new Source(new([new(0, true, 1, 3)], [Placeholder()]));
        var only = Assert.Single(await new ControllerProvider(source, hid, clock).PollAsync());
        Assert.Null(only.Level); Assert.False(only.ChargingKnown); Assert.Equal("state.unreported", only.UiMessage);
    }

    [Fact]
    public async Task ALeadjoyDongleNextToAnotherPadIsNotAsked()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        var source = new Source(new([new(0, true, 1, 3)], [Placeholder(), new(0x045E, 0x0B12, "Xbox", false, "Discharging", 800, 1000)]));
        await new ControllerProvider(source, hid, clock).PollAsync();
        Assert.Empty(hid.Opened);
    }

    // --- #778 review: the cable and the dongle share 4131:3519, so two devices can show FF80:0001
    // while XInput has one pad. Windows-style paths: interface 4 of two devices (different parent
    // instances), and two collections of one device (same parent instance, &colNN and index differ).
    private const string Guid = "{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string DonglePath = @"\\?\hid#vid_4131&pid_3519&mi_04#8&1a2b3c4d&0&0000#" + Guid;
    private const string CablePath = @"\\?\hid#vid_4131&pid_3519&mi_04#8&5e6f7a8b&0&0000#" + Guid;
    private const string Col1Path = @"\\?\hid#vid_4131&pid_3519&mi_04&col01#8&1a2b3c4d&0&0000#" + Guid;
    private const string Col2Path = @"\\?\hid#vid_4131&pid_3519&mi_04&col02#8&1a2b3c4d&0&0001#" + Guid;

    private static (ControllerBatteryReading? Got, List<string> Diag, ScriptedHidTransport Hid) RunRouted(params (string Path, byte[][] Replies)[] endpoints)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(endpoints.Select(e => Collection(e.Path)).ToArray()) { Clock = clock };
        foreach (var (path, replies) in endpoints) hid.ByPath[path] = new ScriptedHidDevice([[], .. replies]);
        var diag = new List<string>();
        return (new LeadjoyBatteryReader(hid, clock).ReadConnected(diag), diag, hid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneSlotWithTwoAnsweringDevicesShowsNoLevel(bool swapped)
    {
        var clock = new ReceiverClock();
        (string Path, byte[] Reply)[] endpoints = [(DonglePath, Answer(77, cs: 0)), (CablePath, Answer(23, cs: 1))];
        if (swapped) Array.Reverse(endpoints);
        var hid = new ScriptedHidTransport(endpoints.Select(e => Collection(e.Path)).ToArray()) { Clock = clock };
        foreach (var (path, reply) in endpoints) hid.ByPath[path] = new ScriptedHidDevice([], reply);
        var source = new Source(new([new(0, true, 1, 3)], [Placeholder()]));
        var provider = new ControllerProvider(source, hid, clock);
        var only = Assert.Single(await provider.PollAsync());
        Assert.Equal(("xinput:0", (int?)null, false, false), (only.Key, only.Level, only.Charging, only.ChargingKnown));
        Assert.Equal("state.unreported", only.UiMessage);
        Assert.Equal(endpoints.Select(e => e.Path), hid.Opened);
        Assert.Contains("2 devices answered for one controller", string.Join("\n", provider.Diagnostics));
    }

    [Fact]
    public void TwoCollectionsOfOneDongleAreOneDevice()
    {
        var (got, diag, hid) = RunRouted((Col1Path, [Answer(64)]), (Col2Path, [Answer(31)]));
        Assert.Equal(64, got!.Level);
        Assert.Equal(new[] { Col1Path }, hid.Opened);
        Assert.DoesNotContain("devices", string.Join("\n", diag));
    }

    [Fact]
    public void OfTwoDevicesTheOnlyOneThatAnswersIsUsed()
    {
        var (got, diag, hid) = RunRouted((DonglePath, []), (CablePath, [Answer(61, cs: 1)]));
        Assert.Equal((61, true, true), (got!.Level, got.Charging, got.ChargingKnown));
        Assert.Equal(new[] { DonglePath, CablePath }, hid.Opened);
        Assert.Contains("2 devices with the vendor collection", string.Join("\n", diag));
    }

    [Theory]
    [InlineData(Col1Path, Col2Path, true)]
    [InlineData(DonglePath, CablePath, false)]
    [InlineData(CablePath, Col2Path, false)]
    public void EndpointGroupsCollectionsOfOneInterface(string a, string b, bool same) =>
        Assert.Equal(same, LeadjoyBatteryReader.Endpoint(System.Text.Encoding.ASCII.GetBytes(a)) == LeadjoyBatteryReader.Endpoint(System.Text.Encoding.ASCII.GetBytes(b)));
}
