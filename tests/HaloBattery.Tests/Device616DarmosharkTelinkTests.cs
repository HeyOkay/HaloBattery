using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_device_616_darmoshark_telink.py (#616, #682, #684). The frames are the ones
// BatteryTray's own tests pin: dms_status(51 06 01 00 34 34 33 D0 00 00 01 57 00) -> 87 % with
// the mouse linked behind the receiver.
public sealed class Device616DarmosharkTelinkTests
{
    private static byte[] H(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static readonly HidDeviceInfo Receiver = ScriptedHidTransport.Info("recv", 0x248A, 0xFF30, 0x008C, 0x0001, 1, "RF Dongle");
    private static readonly HidDeviceInfo Wired = ScriptedHidTransport.Info("wired", 0x248A, 0xFF10, 0x008C, 0x0001, 1, "N3");
    // Both fixtures declare the 1001-byte feature report Windows advertises for the collection.
    private static int? Declared(HidDeviceInfo d) => 1001;
    private static readonly byte[] Bond = H("51 03 01 8A 24 10 FF 01 00 00 00 00 00 00 00 00 00 00 00 00 00");
    private static readonly byte[] BondEmpty = H("51 03 01 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00");
    private static readonly byte[] Status = H("51 06 01 00 8A 24 10 FF 05 01 09 57 00 00 00 00 00 00 00 00 00");

    /// <summary>Answers report 51 per path: frames[path][command]; the last command sent decides.</summary>
    private sealed class FakeDevice(Dictionary<string, Dictionary<byte, byte[]>> frames, bool echo = true, int? failSize = null) : IHidTransport, IHidDevice
    {
        public string Path = "";
        public byte Command;
        public readonly List<byte[]> Sent = [];
        public readonly List<(string Path, byte Command)> Asked = [];
        public IReadOnlyList<HidDeviceInfo> Infos = [Receiver];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos;
        public IHidDevice OpenPath(byte[] path) { Path = System.Text.Encoding.ASCII.GetString(path); return this; }
        public int SendFeatureReport(ReadOnlySpan<byte> data) { Command = data[1]; Sent.Add(data.ToArray()); Asked.Add((Path, data[1])); return data.Length; }
        public byte[] GetFeatureReport(byte reportId, int size)
        {
            if (failSize == size) throw new IOException("(0x00000057) The parameter is incorrect.");
            var reply = new byte[size]; reply[0] = reportId;
            if (!frames.TryGetValue(Path, out var byPath) || !byPath.TryGetValue(Command, out var frame)) return reply;
            if (!echo) { reply[1] = 0x7F; return reply; }
            frame.AsSpan(0, Math.Min(frame.Length, size)).CopyTo(reply); return reply;
        }
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no output report on this collection");
        public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }
    private static Dictionary<string, Dictionary<byte, byte[]>> Frames(params (string Path, byte Command, byte[] Frame)[] items)
    {
        var result = new Dictionary<string, Dictionary<byte, byte[]>>();
        foreach (var (path, command, frame) in items) { if (!result.TryGetValue(path, out var map)) result[path] = map = []; map[command] = frame; }
        return result;
    }
    private static async Task<(IReadOnlyList<DeviceStatus> Out, string Diag)> Poll(FakeDevice device, params HidDeviceInfo[] infos)
    {
        if (infos.Length > 0) device.Infos = infos;
        var provider = new DarmosharkTelinkProvider(device, new ReceiverClock(), Declared);
        var output = await provider.PollAsync();
        return (output, string.Join("\n", provider.Diagnostics));
    }

    [Fact]
    public async Task APairedMouseBehindTheReceiverIsReported()
    {
        var (output, _) = await Poll(new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, Status))));
        var s = Assert.Single(output);
        Assert.Equal((87, "Darmoshark N3", "darmoshark_telink:ff10", true, false, "mouse", "darmoshark_telink"), (s.Level, s.Name, s.Key, s.Online, s.Charging, s.Kind, s.Source));
    }

    [Fact]
    public async Task TheReportIsAskedForAtItsOwnLength()
    {
        var device = new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, Status)));
        await Poll(device);
        Assert.All(device.Sent, s => Assert.Equal(21, s.Length));
        Assert.Equal(0x06, device.Command);
    }

    [Theory]
    [InlineData(1, true)] [InlineData(2, true)]
    public async Task ChargingSetsTheFlagAndFullSetsIt(int power, bool charging)
    {
        // Python also sets full=True for power 2; DeviceStatus has no Full field yet.
        var frame = H($"51 06 01 00 8A 24 10 FF 05 01 09 4A 0{power}");
        var (output, _) = await Poll(new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, frame))));
        Assert.Equal(charging, Assert.Single(output).Charging);
    }

    [Fact]
    public async Task AReceiverWithNothingPairedReportsNothing()
    {
        var (output, diag) = await Poll(new FakeDevice(Frames(("recv", 0x03, BondEmpty))));
        Assert.Empty(output); Assert.Contains("no mouse paired", diag);
    }

    [Fact]
    public async Task AClearedLinkBitIsNoCurrentReading()
    {
        var frame = H("51 06 01 00 8A 24 10 FF 05 01 01 57 00");   // [10] = 01: linked bit clear
        var (output, diag) = await Poll(new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, frame))));
        Assert.Empty(output); Assert.Contains("linked bit clear", diag);
    }

    [Fact]
    public async Task ASleepingMouseNeverEchoesTheCommand()
    {
        var (output, diag) = await Poll(new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, Status)), echo: false));
        Assert.Empty(output); Assert.Contains("no echo", diag);
    }

    [Fact]
    public async Task AnUnknownModelIsNotNamed()
    {
        var frame = H("51 06 01 00 8A 24 99 FF 05 01 09 57 00");
        var (output, diag) = await Poll(new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, frame))));
        Assert.Empty(output); Assert.Contains("not a known model", diag);
    }

    [Fact]
    public async Task ALevelAbove100IsNotAReading()
    {
        var frame = H("51 06 01 00 8A 24 10 FF 05 01 09 65 00");
        Assert.Empty((await Poll(new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, frame))))).Out);
    }

    [Fact]
    public async Task TheDeclaredSizeIsTriedWhen21IsRefused()
    {
        // Python stubs the bond check; the cable needs none, so the status read alone is under test.
        var device = new FakeDevice(Frames(("wired", 0x06, Status)), failSize: 21);
        var (output, diag) = await Poll(device, Wired);
        Assert.Equal(87, Assert.Single(output).Level);
        Assert.Contains("in 21 bytes", diag);
    }

    [Fact]
    public async Task WithoutADeclaredLengthOnly21BytesAreAsked()
    {
        // hidapi 0.15 on Windows leaves feature_report_byte_length out: no second size to try.
        var device = new FakeDevice(Frames(("wired", 0x06, Status)), failSize: 21) { Infos = [Wired] };
        var provider = new DarmosharkTelinkProvider(device, new ReceiverClock());
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("feat=None", string.Join("\n", provider.Diagnostics));
    }

    [Fact]
    public async Task AWiredMouseNeedsNoBondCheck()
    {
        var device = new FakeDevice(Frames(("wired", 0x06, H("51 06 01 00 8A 24 10 FF 05 01 00 4A 00"))));
        var (output, _) = await Poll(device, Wired);
        Assert.Equal(74, Assert.Single(output).Level);
        Assert.Equal(0x06, device.Asked[0].Command);    // the status was the first command sent
    }

    // --- review on #682: a dongle left plugged in must not hide the mouse on its cable

    [Fact]
    public async Task TheMouseOnItsCableIsReadWhileAnUnlinkedDongleIsPluggedIn()
    {
        var device = new FakeDevice(Frames(("recv", 0x03, BondEmpty), ("wired", 0x06, H("51 06 01 00 8A 24 10 FF 05 01 00 4A 00"))));
        var (output, diag) = await Poll(device, Receiver, Wired);
        Assert.Equal(new[] { ("Darmoshark N3", (int?)74) }, output.Select(d => (d.Name, d.Level)));
        Assert.Contains("no mouse paired to this receiver", diag);
    }

    [Fact]
    public async Task BothTransportsReportingGiveOneReading()
    {
        var device = new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, Status), ("wired", 0x06, H("51 06 01 00 8A 24 10 FF 05 01 00 4A 00"))));
        var (output, diag) = await Poll(device, Receiver, Wired);
        Assert.Equal(74, Assert.Single(output).Level);      // the body on its cable is read first
        Assert.Contains("already read on the other transport", diag);
    }

    [Fact]
    public async Task ASilentFirstCollectionDoesNotStopTheSecond()
    {
        // review on #684: the wired collection gives no status reply at all, so only the live
        // receiver can supply the level - and its status query must have been sent
        var device = new FakeDevice(Frames(("recv", 0x03, Bond), ("recv", 0x06, Status)));
        var (output, _) = await Poll(device, Wired, Receiver);
        Assert.Equal(new[] { ("Darmoshark N3", (int?)87) }, output.Select(d => (d.Name, d.Level)));
        Assert.Contains(("wired", (byte)0x06), device.Asked);
        Assert.Contains(("recv", (byte)0x06), device.Asked);
        Assert.True(device.Asked.IndexOf(("wired", (byte)0x06)) < device.Asked.IndexOf(("recv", (byte)0x06)));
    }

    [Fact]
    public void EveryMatchingCollectionIsReturnedWiredFirst() =>
        Assert.Equal(new[] { Wired, Receiver }, DarmosharkTelinkProvider.CollectionsOf([Receiver, Wired], Declared));

    [Fact]
    public void OnlyTheDocumentedCollectionIsTaken() =>
        Assert.Equal(new[] { Receiver }, DarmosharkTelinkProvider.CollectionsOf([Receiver with { UsagePage = 0x0001 }, Receiver], Declared));

    [Fact]
    public void ACollectionTooShortForTheReportIsSkipped() =>
        Assert.Empty(DarmosharkTelinkProvider.CollectionsOf([Receiver], _ => 8));

    [Fact]
    public void NothingMatchingGivesAnEmptyList() =>
        Assert.Empty(DarmosharkTelinkProvider.CollectionsOf([Receiver with { ProductId = 0x1234 }], Declared));
}
