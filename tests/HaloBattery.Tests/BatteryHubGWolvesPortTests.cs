using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// G-Wolves x19 cables from BatteryHub 1.1.4 src/drivers/glorious.cpp GWolvesModelName /
// GWolvesIsCable (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0; protocol
// reference only; names from mouse.xyz Config/env-models.json). They join the shared "gwolves"
// group and its 8K exchange: feature report 0 [00 00 02 02 00 83 ..] (65 bytes), reply
// [00 a1 00 02 02 00 83 <charging> <battery %>] on the 65-byte feature collection.
public sealed class BatteryHubGWolvesPortTests
{
    [Theory]
    [InlineData(0x2619, "G-Wolves HTX Mini Asym")]
    [InlineData(0x1619, "G-Wolves Fenrir Max Asym")]
    [InlineData(0x2119, "G-Wolves VUK Mini")]
    public async Task X19CableIsReadOnItsSixtyFiveByteFeatureCollectionAsACable(int pid, string name)
    {
        var hid = new FakeHid((ushort)pid, [0, 0xa1, 0, 2, 2, 0, 0x83, 1, 76]);
        var provider = new GenericHidProtocolProvider("gwolves", hid, new Clock(), new Caps());
        var r = Assert.Single(await provider.PollAsync());
        Assert.Equal(("gwolves", name, (int?)76, true, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        Assert.Equal(["vendor"], hid.Opened);
        Assert.Equal(new byte[] { 0, 0, 0, 2, 2, 0, 0x83 }, hid.Sent.Single()[..7]); Assert.Equal(65, hid.Sent.Single().Length);
    }

    [Fact]
    public void NewCablesAreBoundOnlyInTheSharedGroup()
    {
        var definition = GenericHidDefinitions.Get("gwolves");
        foreach (int pid in new[] { 0x2619, 0x1619, 0x2119 })
        {
            var binding = Assert.Single(definition.Groups.SelectMany(g => g.Bindings.Select(b => (g.Key, b))), x => x.b.Pid == pid);
            Assert.Equal(("gwolves", true, "new"), (binding.Key, binding.b.Cable, binding.b.Exchange));
        }
    }

    private sealed class Clock : IClock
    {
        public double UnixSeconds { get; private set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { UnixSeconds += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Caps : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => Encoding.ASCII.GetString(path) == "vendor" ? new(0, 0, 65) : new(8, 0, 0);
    }
    private sealed class FakeHid(ushort pid, byte[] reply) : IHidTransport
    {
        public List<string> Opened { get; } = [];
        public List<byte[]> Sent { get; } = [];
        public byte[] Reply { get; } = reply;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x33e4, vendorId);
            return [new("mouse"u8.ToArray(), 0x33e4, pid, null, 0, null, "", 0x0001, 2, 0), new("vendor"u8.ToArray(), 0x33e4, pid, null, 0, null, "", 0xffff, 0, 1)];
        }
        public IHidDevice OpenPath(byte[] path) { Opened.Add(Encoding.ASCII.GetString(path)); return new Device(this); }
        private sealed class Device(FakeHid owner) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("feature reports only");
            public int SendFeatureReport(ReadOnlySpan<byte> report) { owner.Sent.Add(report.ToArray()); return report.Length; }
            public byte[] GetFeatureReport(byte reportId, int length) { Assert.Equal(0, reportId); return [.. owner.Reply, .. new byte[length - owner.Reply.Length]]; }
            public byte[] Read(int length, int timeoutMilliseconds) => [];
            public void SetNonBlocking(bool nonBlocking) { }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
            public HidReportLengths? GetReportLengths() => new(0, 0, 65);
            public void Dispose() { }
        }
    }
}
