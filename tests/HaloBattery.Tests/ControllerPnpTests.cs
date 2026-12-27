using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class ControllerPnpTests
{
    private static readonly ControllerId Alias = new(0x045e, 0x02ff);
    private static readonly ControllerId Pad = new(0x3537, 0x105e);
    private static readonly ControllerId Board = new(0x19f5, 0x6138);
    private const string PadHid = @"HID\VID_045E&PID_02FF&IG_00\pad";
    private const string PadUsb = @"USB\VID_045E&PID_02FF&IG_00\pad";
    private const string PadRoot = @"USB\VID_3537&PID_105E\pad";
    private const string BoardHid = @"HID\VID_19F5&PID_6138&IG_00\board";
    private const string BoardUsb = @"USB\VID_19F5&PID_6138&IG_00\board";
    private const string Xbox = @"USB\VID_19F5&PID_6138&MI_00\board";
    private const string Keys = @"HID\VID_19F5&PID_6138&MI_01&COL01\board";
    private const string Keyboard = @"USB\VID_19F5&PID_6138&MI_01\board";
    private const string BoardRoot = @"USB\VID_19F5&PID_6138\board";

    private sealed class Clock : IClock { public double UnixSeconds { get; set; } }
    private static Dictionary<string, ControllerNode> Tree() => new()
    {
        [PadHid] = new(PadUsb, null, null, false),
        [PadUsb] = new(PadRoot, null, "HidUsb", false),
        [PadRoot] = new(@"USB\ROOT_HUB30\hub", "GameSir-G7 Pro", "dc1-controller", false),
        [BoardHid] = new(BoardUsb, null, null, false),
        [BoardUsb] = new(Xbox, "Controller (NuPhy Air75 HE)", "HidUsb", false),
        [Xbox] = new(BoardRoot, "NuPhy Air75 HE", "xusb22", false),
        [BoardRoot] = new(@"USB\ROOT_HUB30\hub", "NuPhy Air75 HE", "usbccgp", false),
        [Keys] = new(Keyboard, null, "kbdhid", false),
        [Keyboard] = new(BoardRoot, "NuPhy Air75 HE", "HidUsb", true)
    };

    private static ControllerDevice[] Build(Dictionary<string, ControllerNode> nodes) =>
        ControllerPnp.Build([BoardHid, Keys, PadHid], id => nodes.GetValueOrDefault(id));

    private static XInputReading Slot(int slot, ControllerId? id, byte type = 2, byte grade = 2) =>
        new(slot, true, type, grade) { Hardware = id };

    private static ControllerNativeSource Source(XInputReading[] slots, WgiReading[] reports,
        Func<CancellationToken, ControllerDevice[]>? reader = null, Clock? clock = null) =>
        new(clock, i => slots.FirstOrDefault(s => s.Slot == i) ?? new(i, false, 0, 0),
            _ => Task.FromResult(new WgiSnapshot(reports, []))) { DeviceReader = reader ?? (_ => Build(Tree())) };

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 0)]
    public async Task PhysicalNameAndOriginalSlotSurviveBootKeyboardAndReversedWgiOrder(int pad, int keyboard)
    {
        var source = Source([Slot(pad, Alias), Slot(keyboard, Board, 1)],
            [new(0x19f5, 0x6138, "Xbox 360 Controller for Windows", false, "discharging", 1000, 1000),
             new(0x3537, 0x105e, "Xbox One Game Controller", true, "discharging", 1000, 1000)]);
        var provider = new ControllerProvider(source);
        Assert.Equal(pad, Assert.Single(await provider.ConnectedSlotsAsync()));
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal($"xinput:{pad}", status.Key);
        Assert.Equal("GameSir-G7 Pro", status.Name);
        Assert.Equal(55, status.Level);
        Assert.Contains("medium", status.Approx);
        Assert.Equal(0x3537, Assert.Single((await source.ReadAsync(default)).Reports).VendorId);
    }

    [Fact]
    public async Task OnlyKeyboardDoesNotEnterBatteryReadOrVendorProbe()
    {
        var source = new ControllerNativeSource(null, i => i == 2 ? Slot(i, Board, 1) : new(i, false, 0, 0),
            _ => throw new InvalidOperationException("WGI should not run")) { DeviceReader = _ => Build(Tree()) };
        var provider = new ControllerProvider(source);
        Assert.Empty(await provider.ConnectedSlotsAsync());
        Assert.Empty(await provider.PollAsync());
        Assert.False(provider.Pending);
    }

    [Fact]
    public async Task NoDeviceIdOrAbsentPnpDoesNotGuessByListPosition()
    {
        var provider = new ControllerProvider(Source([Slot(0, null), Slot(3, null, 1)], []));
        var both = await provider.PollAsync();
        Assert.Equal(["Gamepad 1", "Gamepad 2"], both.Select(x => x.Name));
        Assert.False(both[1].ChargingKnown);
        var ambiguous = Build(Tree()).Append(new(Alias, Board, "Second pad", false)).ToArray();
        Assert.Null(ControllerPnp.Match(Alias, ambiguous));
        var same = new ControllerProvider(Source([Slot(0, Board, 1), Slot(1, Board, 1)], []));
        Assert.Equal(2, (await same.PollAsync()).Count);
    }

    [Theory]
    [InlineData("non-boot")]
    [InlineData("different-parent")]
    [InlineData("media-keys")]
    [InlineData("no-xusb")]
    [InlineData("receiver")]
    [InlineData("real-controller")]
    [InlineData("missing-metadata")]
    public async Task AmbiguousCompositeDevicesStayVisible(string variant)
    {
        var nodes = Tree();
        switch (variant)
        {
            case "non-boot": nodes[Keyboard] = nodes[Keyboard] with { BootKeyboard = false }; break;
            case "different-parent": nodes[Keyboard] = nodes[Keyboard] with { Parent = BoardRoot + "2" }; break;
            case "media-keys": nodes[Keys] = nodes[Keys] with { Service = null }; break;
            case "no-xusb": nodes[Xbox] = nodes[Xbox] with { Service = null }; break;
            case "receiver": nodes[BoardRoot] = nodes[BoardRoot] with { Product = "Wireless Receiver" }; break;
            case "real-controller": nodes[BoardRoot] = nodes[BoardRoot] with { Product = "Pro Gamepad" }; break;
            case "missing-metadata": nodes.Remove(BoardRoot); break;
        }
        var provider = new ControllerProvider(Source([Slot(0, Board, 1)], [], _ => Build(nodes)));
        Assert.Single(await provider.PollAsync());
    }

    [Fact]
    public async Task RecognizesOtherIdsWithoutProductOrVendorAllowlist()
    {
        static string Swap(string path) => path.Replace("19F5&PID_6138", "AbCd&PID_9876");
        var nodes = Tree().ToDictionary(p => Swap(p.Key), p => p.Value with
        {
            Product = "Model K", Parent = p.Value.Parent is null ? null : Swap(p.Value.Parent)
        });
        var devices = ControllerPnp.Build([Swap(Keys), Swap(BoardHid)], id => nodes.GetValueOrDefault(id));
        var device = Assert.Single(devices);
        Assert.True(device.Keyboard);
        var provider = new ControllerProvider(Source([Slot(2, device.Interface, 1)], [], _ => devices));
        Assert.Empty(await provider.PollAsync());
        var wireless = new ControllerProvider(Source([Slot(2, device.Interface, 3)], [], _ => devices));
        Assert.Single(await wireless.PollAsync());
    }

    [Fact]
    public async Task MatchedWgiBatteryAndNamesAreIndependent()
    {
        var source = Source([Slot(0, Board, 1), Slot(2, Alias)],
            [new(0x3537, 0x105e, "Xbox One Game Controller", true, "discharging", 68, 100),
             new(0x19f5, 0x6138, "Controller", false, "discharging", 1000, 1000)]);
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Equal(68, status.Level);
        Assert.Equal("GameSir-G7 Pro", status.Name);
        var unmatched = Source([Slot(1, Board, 1), Slot(0, null)],
            [new(0x19f5, 0x6138, "Controller", false, "discharging", 1000, 1000)]);
        Assert.Empty((await unmatched.ReadAsync(default)).Reports);
    }

    [Fact]
    public async Task PnpFailureDegradesToOldNamesWithoutStaleFlagOrCancellationLoss()
    {
        var source = Source([Slot(0, Alias)], [], _ => throw new IOException("transient"));
        var result = await source.ReadAsync(default);
        Assert.Empty(result.Errors!);
        Assert.Equal("Gamepad", Assert.Single(await new ControllerProvider(source).PollAsync()).Name);
        var canceled = Source([Slot(0, Alias)], [], _ => throw new OperationCanceledException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.ReadAsync(default));
    }

    [Fact]
    public async Task CacheExpiresAndSameSlotReplacementInvalidatesImmediately()
    {
        var clock = new Clock();
        int reads = 0;
        var slots = new[] { Slot(1, Board, 1) };
        var source = Source(slots, [], _ => { reads++; return Build(Tree()); }, clock);
        var provider = new ControllerProvider(source);
        Assert.Empty(await provider.PollAsync());
        clock.UnixSeconds = 7;
        Assert.Empty(await provider.ConnectedSlotsAsync());
        Assert.Equal(1, reads);
        slots[0] = Slot(1, Alias);
        Assert.Equal("GameSir-G7 Pro", Assert.Single(await provider.PollAsync()).Name);
        Assert.Equal(2, reads);
        clock.UnixSeconds = 15;
        Assert.Single(await provider.PollAsync());
        Assert.Equal(3, reads);
    }

    [Fact]
    public async Task SwappingModelsInOccupiedSlotDoesNotDonateLastWirelessGrade()
    {
        var slots = new[] { Slot(1, Alias) };
        var source = Source(slots, [], _ => [new(Alias, Pad, "First Pad", false), new(Board, Board, "Second Pad", false)]);
        var provider = new ControllerProvider(source);
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        slots[0] = Slot(1, Board, 1);
        var replacement = Assert.Single(await provider.PollAsync());
        Assert.Equal("Second Pad", replacement.Name);
        Assert.NotEqual(55, replacement.Level);
    }

    [Fact]
    public async Task SoleReportCanSupplyNameWithoutCapsButMustNotHideOrPairTwoPads()
    {
        var source = Source([Slot(2, null)], [new(0x3537, 0x105e, "Controller", true, null, null, null)]);
        Assert.Equal("GameSir-G7 Pro", Assert.Single(await new ControllerProvider(source).PollAsync()).Name);
        var board = Source([Slot(1, null, 1)], [new(0x19f5, 0x6138, "Controller", false, null, null, null)]);
        Assert.Single(await board.ConnectedSlotsAsync(default));
        Assert.Single((await board.ReadAsync(default)).Slots);
    }

    [Fact]
    public async Task TwoIdenticalNamesRetainCollisionNumbersAndIndependentBatteryGrades()
    {
        var source = Source([Slot(0, Alias, 2, 1), Slot(2, Board, 2, 3)], [],
            _ => [new(Alias, Pad, "Pro Pad", false), new(Board, Board, "Pro Pad", false)]);
        var results = await new ControllerProvider(source).PollAsync();
        Assert.Equal(["Pro Pad 1", "Pro Pad 2"], results.Select(d => d.Name));
        Assert.Equal([20, 100], results.Select(d => d.Level));
    }

    [Theory]
    [InlineData(" HID-compliant game controller ")]
    [InlineData("Xbox Gaming Device")]
    [InlineData("  ")]
    [InlineData("bad\nname")]
    public void InvalidOrGenericNamesDoNotOverrideExistingNames(string name) =>
        Assert.Null(ControllerPnp.CleanName(name));
}
