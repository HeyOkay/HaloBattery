using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_device_endorfy.py: ENDORFY Viro Wireless on the Airoha RACE reader. Wire shapes:
// BatteryHub 1.1.2 src/drivers/endorfy.cpp (Airoha RACE on the stock dongle layout).
public sealed class DeviceEndorfyTests
{
    private static byte[] Report(int level = 57)
    {
        var b = new byte[62]; b[0] = 0x07; b[1] = 9; b[2] = 0x80;
        new byte[] { 0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00, 0x00, (byte)level }.CopyTo(b, 3);
        return b;
    }
    private static HidDeviceInfo Entry(ushort pid = EndorfyProvider.ProductId, int iface = 3, ushort page = 0xFF13) =>
        ScriptedHidTransport.Info("viro", 0x3738, pid, page, 1, iface);
    private static async Task<(IReadOnlyList<DeviceStatus> Out, ScriptedHidDevice Device)> Run(HidDeviceInfo info, params object[] inputs)
    {
        var clock = new ReceiverClock();
        var device = new ScriptedHidDevice();
        foreach (var input in inputs) device.InputReports.Enqueue(input);
        var hid = new ScriptedHidTransport(info) { Clock = clock }; hid.Next.Enqueue(device);
        return (await new EndorfyProvider(hid, clock).PollAsync(), device);
    }

    [Fact]
    public void TheRequestIsTheAirohaBatteryAsk()
    {
        Assert.Equal(new byte[] { 0x06, 0x07, 0x80, 0x05, 0x5A, 0x03, 0x00, 0xD6, 0x0C, 0x00 }, EndorfyProvider.MakeRequest()[..10]);
        Assert.Equal(62, EndorfyProvider.MakeRequest().Length);
    }

    [Fact]
    public void TheLevelIsReadInsideTheValidWindow()
    {
        Assert.Equal(57, EndorfyProvider.FindLevel(Report(57)));
        var stale = Report(99); stale[1] = 0;
        Assert.Null(EndorfyProvider.FindLevel(stale));
    }

    [Fact]
    public void AForeignReportOrLevelIsRefused()
    {
        Assert.Null(EndorfyProvider.FindLevel([0x06, .. new byte[61]]));
        Assert.Null(EndorfyProvider.FindLevel(Report(101)));
        Assert.Null(EndorfyProvider.FindLevel([]));
    }

    [Fact]
    public async Task PollNamesTheHeadsetAndSaysChargingIsUnknown()
    {
        var (output, device) = await Run(Entry(), Report(64));
        var found = Assert.Single(output);
        Assert.Equal(("endorfy:viro", "ENDORFY Viro Wireless", (int?)64, false, false, "headset", "endorfy"),
            (found.Key, found.Name, found.Level, found.Charging, found.ChargingKnown, found.Kind, found.Source));
        Assert.Equal(EndorfyProvider.MakeRequest(), Assert.Single(device.Writes));
    }

    [Fact]
    public async Task AnotherDeviceOnTheVendorIdIsLeftAlone()
    {
        var (output, device) = await Run(Entry(pid: 0x00BB), Report(64));
        Assert.Empty(output); Assert.Empty(device.Writes);
    }

    [Fact]
    public async Task AnotherCollectionIsNotOpened()
    {
        var (output, device) = await Run(Entry(page: 0xFF00), Report(64));
        Assert.Empty(output); Assert.Empty(device.Writes);
    }

    [Fact]
    public async Task AReadThatIsNotReadyYetIsRetried()
    {
        var (output, _) = await Run(Entry(), new IOException("not ready"), new IOException("not ready"), Report(43));
        Assert.Equal(43, Assert.Single(output).Level);
    }

    [Fact]
    public async Task NoAnswerShowsNothing() => Assert.Empty((await Run(Entry())).Out);

    [Fact]
    public async Task KnownLengthsOtherThan62AreNotOpened()
    {
        var hid = new ScriptedHidTransport(Entry()) { Clock = new ReceiverClock() };
        Assert.Empty(await new EndorfyProvider(hid, hid.Clock, _ => new HidReportLengths(64, 64, 0)).PollAsync());
        Assert.Empty(hid.Opened);
    }
}
