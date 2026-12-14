using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #774: an iPhone that Windows lists twice, once on its classic hands-free link (BTHENUM, level in
// five HFP steps, e.g. stuck at 80 %) and once on Bluetooth LE (BTHLE, follows the real level).
public sealed class BluetoothPhoneCopiesTests
{
    private const string Classic = "C0FFEE000001", Le = "7A0000000002";
    private const uint PhoneClass = 0x5a020c, PhoneAppearance = 0x0040, HeadsetClass = 0x240404;

    private sealed class Source(BluetoothSnapshot snapshot) : IBluetoothSnapshotSource
    {
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(snapshot);
    }

    private static BluetoothNode ClassicNode(string mac, string name, int level) => new($"BTHENUM\\DEV_{mac}\\7&1", name, "OK", level, true);
    private static BluetoothNode LeNode(string mac, string name, int level) => new($"BTHLE\\DEV_{mac}\\8&2", name, "OK", level, true);
    private static BluetoothConnection Conn(string mac, string name, uint cls, bool le, bool connected = true) => new(mac, connected, name, cls, le);

    private static async Task<(IReadOnlyList<DeviceStatus> Rows, IReadOnlyList<string> Notes)> Poll(BluetoothSnapshot snapshot)
    {
        var provider = new BluetoothPnpProvider(new Source(snapshot));
        var rows = await provider.PollAsync(); return (rows, provider.Diagnostics);
    }

    [Fact]
    public async Task TheHandsFreeCopyOfAnLePhoneIsNotShown()
    {
        var (rows, notes) = await Poll(new([ClassicNode(Classic, "My iPhone", 80), LeNode(Le, "My iPhone", 77)],
            [Conn(Classic, "My iPhone", PhoneClass, false), Conn(Le, "My iPhone", PhoneAppearance, true)]));
        var row = Assert.Single(rows);
        Assert.Equal(("bt:" + Le, 77, "phone"), (row.Key, row.Level ?? -1, row.Kind));
        Assert.Contains(notes, line => line.Contains("hands-free copy", StringComparison.Ordinal) && line.Contains(Classic, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PhonesWithDifferentNamesBothStay()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Work phone", 80), LeNode(Le, "My iPhone", 77)],
            [Conn(Classic, "Work phone", PhoneClass, false), Conn(Le, "My iPhone", PhoneAppearance, true)]));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task TwoClassicPhonesWithOneNameBothStay()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Phone", 80), ClassicNode(Le, "Phone", 60)],
            [Conn(Classic, "Phone", PhoneClass, false), Conn(Le, "Phone", PhoneClass, false)]));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task WithoutALiveLeCopyTheHandsFreeReadingStays()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "My iPhone", 80)], [Conn(Classic, "My iPhone", PhoneClass, false)]));
        Assert.Equal("bt:" + Classic, Assert.Single(rows).Key);
    }

    [Fact]
    public async Task AClassicHeadsetNamedLikeAnLePhoneStays()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Car", 80), LeNode(Le, "Car", 70)],
            [Conn(Classic, "Car", HeadsetClass, false), Conn(Le, "Car", PhoneAppearance, true)]));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task OtherKindsAreNeverFolded()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Buds", 80), LeNode(Le, "Buds", 70)],
            [Conn(Classic, "Buds", HeadsetClass, false), Conn(Le, "Buds", 0x0941, true)]));
        Assert.Equal(2, rows.Count);
    }
}
