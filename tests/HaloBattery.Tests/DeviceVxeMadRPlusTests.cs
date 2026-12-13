using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// VXE MAD R+ CompX tests (8K receiver 373B:1040 and wired USB 373B:104B).
// Protocol source: NasirA1991/atk-control (4822253b) atk_control/protocol.py,
// atk_control/devices.py, docs/PROTOCOL.md, and Windows hardware captures.
public sealed class DeviceVxeMadRPlusTests
{
    private static readonly HidDeviceInfo Receiver = Info(0x373b, 0x1040, "mad-r-plus-8k", product: "MAD 8K DONGLE");
    private static readonly HidDeviceInfo Cable = Info(0x373b, 0x104b, "mad-r-plus-cable", product: "MAD R+");

    private static List<HidReplayStep> OnePoll(HidDeviceInfo[] infos, Action<List<HidReplayStep>> queries)
    {
        var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x373b && !sonix) queries(steps); });
        return steps;
    }

    [Fact]
    public void ClaimedIdsAndReceiverAliasMatchHardware()
    {
        Assert.Equal("VXE MAD R+ (8K receiver)", PulsarProvider.Pids[0x373b][0x1040]);
        Assert.Equal("VXE MAD R+ (wired)", PulsarProvider.Pids[0x373b][0x104b]);
        Assert.Equal("pulsar:373b1040", PulsarProvider.ReceiverOf["pulsar:373b104b"]);
    }

    [Fact]
    public async Task ReceiverDecodesRealHardwareBatteryAndExternalPowerFrames()
    {
        // Real captures from MAD 8K DONGLE (373B:1040) on interface 1, FF02:0002:
        // battery: 55%, flag 0, 3900 mV; external power: 95%, flag 1, 4080 mV.
        byte[] discharging = Convert.FromHexString("08040000000237000f3c000000000000c5");
        byte[] externalPower = Convert.FromHexString("0804000000025f010ff0000000000000e8");
        var steps = new List<HidReplayStep>();
        Poll(steps, [Receiver], (vid, sonix) => { if (vid == 0x373b && !sonix) Query(steps, Receiver, discharging); });
        Poll(steps, [Receiver], (vid, sonix) => { if (vid == 0x373b && !sonix) Query(steps, Receiver, externalPower); });
        var transport = new PulsarTestTransport(steps);
        var provider = transport.Provider();

        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b1040", "VXE MAD R+ (8K receiver)", (int?)55, false, true, "mouse"),
            (first.Key, first.Name, first.Level, first.Charging, first.Online, first.Kind));
        Assert.Contains("  3900 mV", provider.Diagnostics);

        var second = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b1040", "VXE MAD R+ (8K receiver)", (int?)95, true, true, "mouse"),
            (second.Key, second.Name, second.Level, second.Charging, second.Online, second.Kind));
        Assert.Contains("  4080 mV", provider.Diagnostics);
        transport.Complete();
    }

    [Fact]
    public async Task WiredCableAndReceiverShareOneIconAndPreferCable()
    {
        // Real wired capture from MAD R+ (373B:104B): 95%, flag 1, 4076 mV.
        byte[] wiredFrame = Convert.FromHexString("0804000000025f010fec000000000000ec");
        byte[] receiverFrame = Convert.FromHexString("08040000000237000f3c000000000000c5");
        var steps = new List<HidReplayStep>();
        // Cable id is polled before its receiver; both answer, and cable wins under receiver key.
        Poll(steps, [Receiver, Cable], (vid, sonix) =>
        {
            if (vid != 0x373b || sonix) return;
            Query(steps, Cable, wiredFrame, id: "cable");
            Query(steps, Receiver, receiverFrame, id: "receiver");
        });
        // Cable unplugged while mouse is silent on receiver: kept greyed under receiver name, not charging.
        Poll(steps, [Receiver], (vid, sonix) =>
        {
            if (vid == 0x373b && !sonix) Query(steps, Receiver, null, id: "receiver");
        });
        // Mouse answers on receiver again.
        Poll(steps, [Receiver], (vid, sonix) =>
        {
            if (vid == 0x373b && !sonix) Query(steps, Receiver, receiverFrame, id: "receiver");
        });
        // Receiver unplugged: icon is dropped.
        Poll(steps, []);

        var transport = new PulsarTestTransport(steps);
        var provider = transport.Provider();

        var wired = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b1040", "VXE MAD R+ (wired)", (int?)95, true, true),
            (wired.Key, wired.Name, wired.Level, wired.Charging, wired.Online));
        Assert.Equal("pulsar:373b1040", provider.LegacyKeyAliases["pulsar:373b104b"]);
        Assert.Contains("    already read on its cable this poll; not used", provider.Diagnostics);

        var grey = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b1040", "VXE MAD R+ (8K receiver)", (int?)95, false, false, true),
            (grey.Key, grey.Name, grey.Level, grey.Charging, grey.Online, grey.Asleep));
        Assert.Empty(provider.LegacyKeyAliases);

        var wireless = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pulsar:373b1040", "VXE MAD R+ (8K receiver)", (int?)55, false, true),
            (wireless.Key, wireless.Name, wireless.Level, wireless.Charging, wireless.Online));

        Assert.Empty(await provider.PollAsync());
        Assert.Empty(provider.SnapshotState().Last);
        transport.Complete();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    [InlineData(255, false)]
    public async Task LevelBoundsAcceptZeroToHundredAndRejectOutOfRange(int level, bool accepted)
    {
        var reply = Power((byte)level);
        var steps = OnePoll([Receiver], s =>
        {
            s.Add(Open(Receiver));
            s.Add(Read(timeout: 30));
            s.Add(Write(PowerRequest()));
            s.Add(Read(reply: reply));
            if (!accepted) s.Add(Read());
            s.Add(Close());
        });
        var transport = new PulsarTestTransport(steps);
        var result = await transport.Provider().PollAsync();
        if (accepted) Assert.Equal(level, Assert.Single(result).Level);
        else Assert.Empty(result);
        transport.Complete();
    }

    [Theory]
    [InlineData("bad-checksum")]
    [InlineData("short")]
    [InlineData("wrong-command")]
    public async Task TruncatedBadChecksumAndGarbageRepliesAreRejected(string kind)
    {
        byte[] bad = kind switch
        {
            "bad-checksum" => [.. Power(55)[..16], (byte)(Power(55)[16] ^ 0xff)],
            "short" => [0x08, 0x04, 0x00, 0x00, 0x00, 0x02, 0x37],
            _ => Power(55, command: 0x0a),
        };
        var steps = OnePoll([Receiver], s =>
        {
            s.Add(Open(Receiver));
            s.Add(Read(timeout: 30));
            s.Add(Write(PowerRequest()));
            s.Add(Read(reply: bad));
            s.Add(Read());
            s.Add(Close());
        });
        var transport = new PulsarTestTransport(steps);
        Assert.Empty(await transport.Provider().PollAsync());
        transport.Complete();
    }

    [Fact]
    public async Task ReceiverDisappearanceMidPollProducesNoErrorAndNoReading()
    {
        var steps = OnePoll([Receiver], s =>
        {
            s.Add(Open(Receiver));
            s.Add(Read(timeout: 30));
            s.Add(Write(PowerRequest()));
            s.Add(Read() with { Failure = new IOException("device removed") });
            s.Add(Close());
        });
        var transport = new PulsarTestTransport(steps);
        Assert.Empty(await transport.Provider().PollAsync());
        transport.Complete();
    }
}
