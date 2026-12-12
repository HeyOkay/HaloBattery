using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

/// <summary>Port of tests/test_bt_duplicates.py PhoneFallbackTests (Python f429396b, bcd34784):
/// one phone icon when the phone is linked in Phone Link and live over Bluetooth.</summary>
public sealed class PhoneLinkFallbackTests
{
    private const string PL = "phone_link:11111111-1111-4111-8111-111111111111", BT = "bt:A8D162906B27", Phone = "Kasparas's S26 Ultra";

    private static DeviceStatus PhoneLink(int? level = 43, bool online = true, bool stale = false, string name = Phone) =>
        new(PL, name, level, false, online, "phone_link", Kind: "phone", PollingStale: stale);
    private static DeviceStatus BtPhone(int? level = 60, bool online = true, bool stale = false, string name = Phone) =>
        new(BT, name, level, false, online, "bluetooth", Kind: "phone", PollingStale: stale);
    private static string[] Merged(params DeviceStatus[] results) => DeviceDeduplicator.Merge(results).Select(status => status.Key).ToArray();

    [Fact]
    public void LivePhoneLinkWinsOverBluetooth() => Assert.Equal([PL], Merged(PhoneLink(), BtPhone()));

    [Fact]
    public void UnreadablePhoneLinkFallsBackToLiveBluetooth()
    {
        foreach (var entry in new[] { PhoneLink(null, false), PhoneLink(null, true), PhoneLink(43, true, stale: true) })
            Assert.Equal([BT], Merged(entry, BtPhone()));
    }

    [Fact]
    public void BluetoothFallbackLevelIsShownAsApproximate()
    {
        var source = BtPhone(60);
        var output = DeviceDeduplicator.Merge([PhoneLink(null, false), source]);
        var phone = Assert.Single(output);
        Assert.Equal(BT, phone.Key);
        Assert.Equal((60, "about 60%", "state.approx"), (phone.Level, phone.Approx, phone.UiMessage));
        Assert.Equal(60, phone.UiParams!["level"]);
        Assert.True(phone.IsCoarseReading);
        Assert.Equal("", source.Approx);            // the provider's status is not changed
    }

    [Fact]
    public void BluetoothPhoneAloneKeepsItsPlainLevel()
    {
        var phone = Assert.Single(DeviceDeduplicator.DropPhoneLinkFallbacks([BtPhone(60)], new HashSet<string>()));
        Assert.Equal((60, ""), (phone.Level, phone.Approx));
    }

    [Fact]
    public void LastReportedPhoneLinkKeepsItsMarkerWhileBluetoothIsConnected()
    {
        var last = PhoneLink(42, false) with { ChargingKnown = false, UiMessage = "state.phone_link_last_reported", UiParams = new Dictionary<string, object?> { ["level"] = 42 } };
        var phone = Assert.Single(DeviceDeduplicator.Merge([last, BtPhone(60)]));
        Assert.Equal((PL, 42, false, false, "state.phone_link_last_reported"), (phone.Key, phone.Level, phone.Online, phone.ChargingKnown, phone.UiMessage));
        Assert.Equal(42, phone.UiParams!["level"]);
    }

    [Fact]
    public async Task FrozenPhoneLinkCardPastFreshnessLimitStaysLastReported()
    {
        // Review of #622: a card admitted at 12% and then left unchanged for 24 hours, beside a
        // connected Bluetooth reading of 80%, must not turn into a current 12%.
        var identities = new System.Text.Json.Nodes.JsonObject { ["DeviceMetadatas"] = new System.Text.Json.Nodes.JsonObject { ["account"] = new System.Text.Json.Nodes.JsonArray(PhoneLinkWaveOneFixtures.Identity(Phone)) } };
        var frozen = PhoneLinkWaveOneFixtures.Snapshot(PhoneLinkWaveOneFixtures.Card(12, Phone), identities);
        var clock = new OsWaveOneAdapters.Clock();
        var provider = new PhoneLinkProvider(() => frozen, clock);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal((12, true), (first.Level, first.Online));
        clock.UnixSeconds += PhoneLinkProvider.FreshCacheAge + 24 * 3600;
        var polled = (await provider.PollAsync()).Append(BtPhone(80)).ToArray();
        Assert.Equal((12, false, "state.phone_link_last_reported"), (polled[0].Level, polled[0].Online, polled[0].UiMessage));
        var phone = Assert.Single(DeviceDeduplicator.Merge(polled));
        Assert.Equal((PL, 12, false, false), (phone.Key, phone.Level, phone.Online, phone.ChargingKnown));
    }

    [Fact]
    public void PhoneLinkStaysWhenBluetoothHasNothingLive()
    {
        foreach (var copy in new[] { BtPhone(null), BtPhone(60, false), BtPhone(60, stale: true) })
            Assert.Contains(PL, Merged(PhoneLink(null, false), copy));
    }

    [Fact]
    public void OnlyTheSamePhoneIsReplaced()
    {
        Assert.Equal(new[] { BT, PL }.Order(), Merged(PhoneLink(null, false), BtPhone(name: "Galaxy Tab S9")).Order());
        // A Bluetooth headset with a matching name is not a phone copy.
        var headset = new DeviceStatus("bt:headset", Phone, 70, false, true, "bluetooth", Kind: "headset");
        Assert.Contains(PL, Merged(PhoneLink(null, false), headset));
    }

    [Fact]
    public void DroppingIsLoggedOnce()
    {
        var logged = new HashSet<string>();
        var lines = new List<string>();
        for (int i = 0; i < 3; i++) DeviceDeduplicator.DropPhoneLinkFallbacks([PhoneLink(null, false), BtPhone()], logged, lines.Add);
        Assert.Single(lines, line => line.Contains("Phone Link", StringComparison.Ordinal));
        // Shown again without a twin: the next drop is logged again.
        DeviceDeduplicator.DropPhoneLinkFallbacks([PhoneLink(null, false)], logged, lines.Add);
        DeviceDeduplicator.DropPhoneLinkFallbacks([PhoneLink(null, false), BtPhone()], logged, lines.Add);
        Assert.Equal(2, lines.Count);
    }
}
