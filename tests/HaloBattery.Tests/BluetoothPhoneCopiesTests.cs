using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #774: an iPhone that Windows lists twice, once on its classic hands-free link (BTHENUM, level in
// five HFP steps, e.g. stuck at 80 %) and once on Bluetooth LE (BTHLE, follows the real level).
// The copies are folded only when Windows puts both under one device container (review on #803).
public sealed class BluetoothPhoneCopiesTests
{
    private const string Classic = "C0FFEE000001", Le = "7A0000000002";
    private const uint PhoneClass = 0x5a020c, PhoneAppearance = 0x0040, HeadsetClass = 0x240404;
    private static readonly Guid OnePhone = new("5c3e1a2b-0d4f-4e6a-9b7c-8d1e2f3a4b5c"), OtherPhone = new("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d");
    private static readonly Guid LocalComputer = new("00000000-0000-0000-ffff-ffffffffffff");

    private sealed class Source(BluetoothSnapshot snapshot) : IBluetoothSnapshotSource
    {
        public Task<BluetoothSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(snapshot);
    }

    private static BluetoothNode ClassicNode(string mac, string name, int level, Guid? container = null) => new($"BTHENUM\\DEV_{mac}\\7&1", name, "OK", level, true, null, container);
    private static BluetoothNode LeNode(string mac, string name, int level, Guid? container = null) => new($"BTHLE\\DEV_{mac}\\8&2", name, "OK", level, true, null, container);
    private static BluetoothConnection Conn(string mac, string name, uint cls, bool le, bool connected = true) => new(mac, connected, name, cls, le);

    private static async Task<(IReadOnlyList<DeviceStatus> Rows, IReadOnlyList<string> Notes)> Poll(BluetoothSnapshot snapshot)
    {
        var provider = new BluetoothPnpProvider(new Source(snapshot));
        var rows = await provider.PollAsync(); return (rows, provider.Diagnostics);
    }

    private static BluetoothSnapshot SameNamePhones(Guid? classicContainer, Guid? leContainer) =>
        new([ClassicNode(Classic, "iPhone", 80, classicContainer), LeNode(Le, "iPhone", 77, leContainer)],
            [Conn(Classic, "iPhone", PhoneClass, false), Conn(Le, "iPhone", PhoneAppearance, true)]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveLeCopyImmediatelyReplacesPreviouslyShownHandsFreeRow(bool missedSnapshot)
    {
        var provider = new BluetoothPnpProvider();
        var classic = new BluetoothSnapshot([ClassicNode(Classic, "iPhone", 80, OnePhone)],
            [Conn(Classic, "iPhone", PhoneClass, false)]);
        Assert.Equal("bt:" + Classic, Assert.Single(provider.HandleSnapshot(classic)!).Key);
        if (missedSnapshot)
        {
            var held = Assert.Single(provider.HandleSnapshot(new([], []))!);
            Assert.Equal("bt:" + Classic, held.Key);
            Assert.True(held.Online);
            Assert.NotNull(provider.NextPhoneGraceDeadline());
        }

        var row = Assert.Single(provider.HandleSnapshot(SameNamePhones(OnePhone, OnePhone))!);
        Assert.Equal(("bt:" + Le, 77), (row.Key, row.Level ?? -1));
        Assert.Null(provider.NextPhoneGraceDeadline());
    }

    // #774: one iPhone, both copies under the same Windows container.
    [Fact]
    public async Task TheHandsFreeCopyOfAnLePhoneIsNotShown()
    {
        var (rows, notes) = await Poll(SameNamePhones(OnePhone, OnePhone));
        var row = Assert.Single(rows);
        Assert.Equal(("bt:" + Le, 77, "phone"), (row.Key, row.Level ?? -1, row.Kind));
        Assert.Contains(notes, line => line.Contains("hands-free copy", StringComparison.Ordinal) && line.Contains(Classic, StringComparison.Ordinal)
            && line.Contains("{5c3e1a2b-0d4f-4e6a-9b7c-8d1e2f3a4b5c}", StringComparison.Ordinal));
    }

    // Review on #803: two different phones, both called "iPhone", one classic-only and one LE-only.
    [Fact]
    public async Task DistinctPhonesWithOneNameAndNoContainerBothStay()
    {
        var (rows, notes) = await Poll(SameNamePhones(null, null));
        Assert.Equal(["bt:" + Le, "bt:" + Classic], rows.Select(row => row.Key).Order(StringComparer.Ordinal));
        Assert.Contains(notes, line => line.Contains("no shared Windows container", StringComparison.Ordinal) && line.Contains(Classic, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DistinctPhonesWithOneNameInDifferentContainersBothStay()
    {
        var (rows, _) = await Poll(SameNamePhones(OnePhone, OtherPhone));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task OnlyOneSideWithAContainerIsNotALink()
    {
        Assert.Equal(2, (await Poll(SameNamePhones(OnePhone, null))).Rows.Count);
        Assert.Equal(2, (await Poll(SameNamePhones(null, OnePhone))).Rows.Count);
    }

    [Fact]
    public async Task TheLocalComputerContainerIsNotALink()
    {
        var (rows, _) = await Poll(SameNamePhones(LocalComputer, LocalComputer));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task TheEmptyContainerIsNotALink()
    {
        var (rows, _) = await Poll(SameNamePhones(Guid.Empty, Guid.Empty));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void TheContainerIdPropertyDecodesAsAGuid()
    {
        Assert.Equal(new Guid("5c3e1a2b-0d4f-4e6a-9b7c-8d1e2f3a4b5c"), PnpCfgMgr32.DecodeProperty(0x0D, OnePhone.ToByteArray()));
        Assert.Null(PnpCfgMgr32.DecodeProperty(0x0D, new byte[15]));
    }

    [Fact]
    public async Task PhonesWithDifferentNamesBothStay()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Work phone", 80, OnePhone), LeNode(Le, "My iPhone", 77, OnePhone)],
            [Conn(Classic, "Work phone", PhoneClass, false), Conn(Le, "My iPhone", PhoneAppearance, true)]));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task TwoClassicPhonesWithOneNameBothStay()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Phone", 80, OnePhone), ClassicNode(Le, "Phone", 60, OnePhone)],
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
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Car", 80, OnePhone), LeNode(Le, "Car", 70, OnePhone)],
            [Conn(Classic, "Car", HeadsetClass, false), Conn(Le, "Car", PhoneAppearance, true)]));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task OtherKindsAreNeverFolded()
    {
        var (rows, _) = await Poll(new([ClassicNode(Classic, "Buds", 80, OnePhone), LeNode(Le, "Buds", 70, OnePhone)],
            [Conn(Classic, "Buds", HeadsetClass, false), Conn(Le, "Buds", 0x0941, true)]));
        Assert.Equal(2, rows.Count);
    }
}
