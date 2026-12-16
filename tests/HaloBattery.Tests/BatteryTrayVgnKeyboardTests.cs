using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

/// <summary>VGN / VXE boards on the shared 320F:5088 receiver, by their exact receiver product string, from
/// qu1ncky/BatteryTray src/providers/devices/keyboards.rs @0d0cb99 (BOARDS_5088; MIT, facts only). Same request,
/// reply and typing gate as the VGN N75 PRO; each board has its own key. All Unverified.</summary>
public sealed class BatteryTrayVgnKeyboardTests
{
    private static AtkKeyboardProvider Provider(KeyboardTransactionsTransport t, MchoseFakeActivity gate) => new(t, t.Clock, gate, () => t.Clock.Milliseconds / 1000d);

    [Theory]
    [InlineData("VGN S99 2.4G Dongle", "VGN S99", "atk_keyboard:320f:5088:vgn-s99")]
    [InlineData("VGN V98 PRO 2.4G Dongle", "VGN V98 PRO", "atk_keyboard:320f:5088:vgn-v98-pro")]
    [InlineData("VGN V98pro V2 2.4G Dongle", "VGN V98 PRO V2", "atk_keyboard:320f:5088:vgn-v98-pro-v2")]
    [InlineData("VGN VXE75 2.4G Dongle", "VGN VXE75", "atk_keyboard:320f:5088:vgn-vxe75")]
    [InlineData("VGN VXE75 V2 2.4G Dongle", "VGN VXE75 V2", "atk_keyboard:320f:5088:vgn-vxe75-v2")]
    [InlineData("VXE V87 2.4G Dongle", "VXE V87", "atk_keyboard:320f:5088:vxe-v87")]
    [InlineData("vgn s99 2.4g dongle", "VGN S99", "atk_keyboard:320f:5088:vgn-s99")]
    public async Task ReceiverProductStringNamesTheBoardAndItsOwnKey(string product, string name, string key)
    {
        var a = Atk(product: product); var keys = a with { Path = "keys"u8.ToArray(), UsagePage = 1, Usage = 6 };
        var s = new List<HidReplayStep> { Enum(0x320f, a, keys) }; AtkQuery(s, a, 71, 1);
        var t = new KeyboardTransactionsTransport(s); var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal((key, name, (int?)71, true, "keyboard"), (r.Key, r.Name, r.Level, r.Charging, r.Kind));
        Assert.Equal(keys.Path, Assert.Single(activity.Configured)); t.Complete();
    }

    [Theory]
    [InlineData("VGN S99", 0x5088)]                  // the bare string is not one of the receiver's
    [InlineData("VGN S99 2.4G Dongle", 0x5055)]      // the cable id stays ATK V75X only
    [InlineData("VXE V87", 0x5055)]
    [InlineData("VXE V87 RGB", 0x5088)]
    [InlineData("VGN V98 Pro V3 2.4G Dongle", 0x5088)]
    // "Wireless Gaming Keyboard" on 5088 was pinned here (#834 left the generic string out); #847 reads it
    // under its own name, read after any named receiver (AtkKeyboardTests).
    [InlineData("Wireless Gaming Keyboard", 0x5055)]
    public async Task OtherStringsOnTheSharedIdsAreNeverOpened(string product, int pid)
    {
        var a = Atk() with { Product = product, ProductId = (ushort)pid };
        var t = new KeyboardTransactionsTransport([Enum(0x320f, a)]); var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        Assert.Empty(await p.PollAsync()); Assert.Equal(0, activity.Starts); t.Complete();
    }

    // Review on PR #834: the provider reads one 320F:5088 receiver at a time. An idle VGN S99 listed before an
    // active VXE V87 is the one watched and asked; the V87 is never opened and its keyboard is not watched. That
    // limit is documented, and Diagnostics names the receiver that is not read.
    [Fact]
    public async Task IdleReceiverListedFirstIsTheOneReadAndTheOtherIsNamedAsNotRead()
    {
        var s99 = Atk("s99", product: "VGN S99 2.4G Dongle"); var s99Keys = s99 with { Path = "s99-keys"u8.ToArray(), UsagePage = 1, Usage = 6 };
        var v87 = Atk("v87", product: "VXE V87 2.4G Dongle"); var v87Keys = v87 with { Path = "v87-keys"u8.ToArray(), UsagePage = 1, Usage = 6 };
        var t = new KeyboardTransactionsTransport([Enum(0x320f, s99, v87, s99Keys, v87Keys)]); var activity = new MchoseFakeActivity { IsActive = false }; using var p = Provider(t, activity);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("atk_keyboard:320f:5088:vgn-s99", "VGN S99", true), (r.Key, r.Name, r.PollingPaused));
        Assert.Equal("s99-keys"u8.ToArray(), Assert.Single(activity.Configured));
        Assert.Contains("  VXE V87 receiver also connected: not watched or asked (one 320f:5088 receiver is read at a time)", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("VGN S99 receiver also connected", StringComparison.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task SingleActiveReceiverIsReadWithNoNotReadLine()
    {
        var v87 = Atk("v87", product: "VXE V87 2.4G Dongle"); var keys = v87 with { Path = "v87-keys"u8.ToArray(), UsagePage = 1, Usage = 6 };
        var s = new List<HidReplayStep> { Enum(0x320f, v87, keys) }; AtkQuery(s, v87, 64, 0);
        var t = new KeyboardTransactionsTransport(s); var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("atk_keyboard:320f:5088:vxe-v87", "VXE V87", (int?)64, true), (r.Key, r.Name, r.Level, r.Online));
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("not watched or asked", StringComparison.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task AtkCableNamesAnotherBoardsReceiverButNotItsOwn()
    {
        var cable = Atk("c", true); var own = Atk("own"); var v87 = Atk("v87", product: "VXE V87 2.4G Dongle");
        var s = new List<HidReplayStep> { Enum(0x320f, own, cable, v87) }; AtkQuery(s, cable, 91, 1);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        var r = Assert.Single(await p.PollAsync()); Assert.Equal(("atk_keyboard:320f:5088", (int?)91), (r.Key, r.Level));
        Assert.Equal(["  VXE V87 receiver also connected: not watched or asked (one 320f:5088 receiver is read at a time)"], p.Diagnostics.Where(line => line.Contains("not watched or asked", StringComparison.Ordinal)));
        t.Complete();
    }

    [Fact]
    public void EveryProductNameHasItsOwnKey()
    {
        Assert.Equal(9, AtkKeyboardProvider.ProductNames.Count); // 8 + "Wireless Gaming Keyboard" (#847)
        Assert.Equal(AtkKeyboardProvider.ProductNames.Values.Distinct().Order(), AtkKeyboardProvider.ProductKeys.Keys.Order());
        Assert.Equal(AtkKeyboardProvider.ProductKeys.Count, AtkKeyboardProvider.ProductKeys.Values.Distinct().Count());
        Assert.Equal("atk_keyboard:320f:5088", AtkKeyboardProvider.ProductKeys["ATK V75X"]);
        Assert.Equal("atk_keyboard:320f:5088:vgn-n75-pro", AtkKeyboardProvider.ProductKeys["VGN N75 PRO"]);
    }
}
