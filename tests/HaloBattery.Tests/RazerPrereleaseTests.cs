using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.Golden.RazerMainAdapters;

namespace HaloBattery.Tests;

// Python pre-release razer.py changes not covered by a golden poll record:
// a55613a1 (#703), e83f41d7 / 632cf486 (PR #716 review), 22e18f40 / 80728c32.
public sealed class RazerPrereleaseTests
{
    // tests/test_razer_foreign.py issue_108_entries(): the Basilisk V3 X HyperSpeed receiver.
    private static HidDeviceInfo[] Issue108Entries()
    {
        (int Iface, ushort Page, ushort Usage)[] shapes = [(-1, 12, 1), (-1, 1, 0x80), (0, 1, 2), (1, 1, 0), (1, 1, 0), (1, 1, 2), (1, 1, 0), (1, 12, 1), (1, 1, 0x80), (1, 1, 0), (1, 1, 6), (2, 1, 6)];
        return shapes.Select((shape, index) => Entry(0x00b9, "c" + index, "Razer Basilisk V3 X HyperSpeed", shape.Iface, shape.Page, shape.Usage)).ToArray();
    }
    private static Fixture Busy(int answerOn = 0)
    {
        var fixture = new Fixture { Entries = Issue108Entries() };
        fixture.Mice = fixture.Entries.ToDictionary(info => Encoding.UTF8.GetString(info.Path), _ => new Mouse { Foreign = true, AnswerOn = answerOn });
        return fixture;
    }

    [Fact]
    public void BlackWidowV4LowProfileUsesTheTenkeylessPairsIdsAndInterfaces()
    {
        Assert.Equal(("Razer BlackWidow V4 Low-profile HyperSpeed", (byte)0x9f), RazerProvider.Known[0x02c9]);
        Assert.Equal(("Razer BlackWidow V4 Low-profile HyperSpeed", (byte)0x1f), RazerProvider.Known[0x02cc]);
        Assert.Equal(2, RazerProvider.KeyboardInterfaces[0x02c9]); Assert.Equal(3, RazerProvider.KeyboardInterfaces[0x02cc]);
        Assert.True(RazerProvider.MaybeWireless(0x02c9, "Razer BlackWidow V4 Low-profile HyperSpeed"));
    }

    [Theory]
    [InlineData(0x057c)] [InlineData(0x057d)] [InlineData(0x0a5b)] [InlineData(0x0a54)]
    public void TheBlackSharkV3XIdsIncludingTheXboxEditionStayOutOfTheGenericReader(int pid)
    {
        // test_razer_standard_path_does_not_claim_the_xbox_cable_0a54 / ..._0a5b_is_read_and_named.
        Assert.False(RazerProvider.MaybeWireless((ushort)pid, "BlackShark V3 X Xbox USB wireless"));
    }

    [Fact]
    public async Task TheXboxCable0a54IsNeverOpened()
    {
        var fixture = new Fixture { Entries = [Entry(0x0a54, "xbox-usb-ff90", "BlackShark V3 X Xbox USB", 0, 0xff90, 1, ""), Entry(0x0a54, "xbox-usb-000c", "BlackShark V3 X Xbox USB", 0, 12, 1, "")] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.Opens);
    }

    [Fact]
    public async Task EachForeignPacketSendsTheRequestAgainAtOnceUpToTenTimes()
    {
        // test_one_collection_one_transaction_id_bounded_sends + test_each_foreign_packet_sends_the_request_again_at_once.
        var fixture = Busy(); using var provider = new RazerProvider(fixture, fixture.Clock);
        double start = fixture.Clock.Now;
        Assert.Empty(await provider.PollAsync());
        var used = Assert.Single(fixture.Mice.Values, mouse => mouse.Requests.Count > 0);
        Assert.Equal(RazerProvider.Sends, used.Requests.Count);
        Assert.All(used.Requests, request => Assert.Equal((0x1f, 7, 0x80), (request[1], request[6], request[7])));
        Assert.True(used.Reads <= RazerProvider.Sends + 20, used.Reads.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(fixture.Clock.Now - start < 1.5);
        Assert.Contains(provider.Diagnostics, line => line.Contains("another app", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheCollectionIsKeptAndReadOnceTheOtherAppCloses()
    {
        // test_the_collection_is_kept_for_the_next_poll, with the 10-send round.
        var fixture = Busy(); using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync());
        var first = fixture.Mice.Where(pair => pair.Value.Requests.Count > 0).Select(pair => pair.Key).ToArray();
        foreach (var mouse in fixture.Mice.Values) mouse.AnswerOn = 1;
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((71, true, true), (status.Level, status.Online, status.ChargingKnown));
        Assert.Equal(first, fixture.Mice.Where(pair => pair.Value.Requests.Count > 0).Select(pair => pair.Key).ToArray());
    }

    [Fact]
    public async Task AChargingReadThatFailsMidPollLeavesChargingUnknown()
    {
        // e83f41d7: the level came back, the 07:84 read did not (device gone mid-poll).
        var fixture = new Fixture { Entries = [Entry(0x00b9, "c2", "Razer Basilisk V3 X HyperSpeed", 0, 1, 2)] };
        fixture.Mice["c2"] = new Mouse();
        int reads = 0; fixture.FeatureFailure = _ => ++reads == 2 ? new IOException("device disconnected") : null;
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((71, false, false, true), (status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Contains(provider.Diagnostics, line => line.Contains("charging: no state came back; shown as unknown", StringComparison.Ordinal));
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task AKeptReadingKeepsItsKnownChargingState()
    {
        // 632cf486: the kept (greyed) reading carries charging as read; a known state stays known.
        var fixture = new Fixture { Entries = [Entry(0x00b9, "c2", "Razer Basilisk V3 X HyperSpeed", 0, 1, 2)] };
        fixture.Mice["c2"] = new Mouse(charging: 1);
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var live = Assert.Single(await provider.PollAsync()); Assert.Equal((71, true, true), (live.Level, live.Charging, live.ChargingKnown));
        fixture.Mice["c2"].Asleep = true;
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((71, true, true, false), (kept.Level, kept.Charging, kept.ChargingKnown, kept.Online));
    }

    [Fact]
    public async Task AnUnprovenCachedIdThatTimesOutIsDroppedAndTheWalkFindsTheRightOne()
    {
        // a55613a1 (#703): another app was busy on the first poll, so 1f was cached from its
        // packets; once it went quiet 1f answered 04. That timeout is not kept: the walk runs
        // again and the id that really answers (3f here) is read.
        var fixture = new Fixture { Entries = [Entry(0x00b9, "c2", "Razer Basilisk V3 X HyperSpeed", 0, 1, 2)] };
        var mouse = new Mouse(0x3f, 0xff) { WrongTidStatus = 4, Foreign = true, AnswerOn = 0 };
        fixture.Mice["c2"] = mouse;
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.All(mouse.Requests, request => Assert.Equal(0x1f, request[1]));
        mouse.Foreign = false; mouse.Requests.Clear();
        var awake = Assert.Single(await provider.PollAsync());
        Assert.Equal((100, true), (awake.Level, awake.Online));
        Assert.Equal(new byte[] { 0x1f, 0x1f, 0x3f, 0x3f }, mouse.Requests.Select(request => request[1]).ToArray());
    }
}
