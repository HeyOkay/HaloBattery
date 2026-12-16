using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #701: the JBL Quantum 810's 2.4 GHz receiver (0ECB:2069) answers the level (feature 0x49) but has no
// charging signal. While the headset charges from the PC's USB port it shows up as its own USB device,
// 0ECB:206A "JBL Quantum 810" (interface 0, 000c:0001 and ff13:0001), next to the receiver (the
// reporter's Diagnostics). While 206A is listed the 810 is shown as charging; 206A is never opened.
public sealed class Device701JblQuantum810ChargingTests
{
    private static HidDeviceInfo Receiver(ushort page = 0xff13) => BhPortTransport.Info(0x0ecb, 0x2069, "receiver", page, 1, 5, "JBL Quantum810 Wireless");
    private static HidDeviceInfo[] Headset() =>
    [
        BhPortTransport.Info(0x0ecb, 0x206a, "headset-cc", 0x000c, 1, 0, "JBL Quantum 810"),
        BhPortTransport.Info(0x0ecb, 0x206a, "headset-ff13", 0xff13, 1, 0, "JBL Quantum 810"),
    ];

    private static (BhPortTransport Transport, GenericHidProtocolProvider Provider) Setup(int level, bool linked, params HidDeviceInfo[] extra)
    {
        var transport = new BhPortTransport([Receiver(), .. extra]);
        transport.Device("receiver", featureReplies: [[0x68, (byte)(linked ? 1 : 0)], [0x49, (byte)level]]);
        return (transport, new GenericHidProtocolProvider("jbl_quantum350", transport, transport.Clock));
    }

    [Fact]
    public async Task WhileTheHeadsetIsListedOnThePcsUsbItIsShownCharging()
    {
        var (transport, provider) = Setup(90, true, Headset());
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("jbl:2069", "JBL Quantum 810 Wireless", (int?)90, true, true, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Equal(["receiver"], transport.Opened);
        Assert.Contains(provider.Diagnostics, line => line.Contains("0ecb:206a is listed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutTheHeadsetDeviceChargingStaysUnknown()
    {
        var (transport, provider) = Setup(90, true);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)90, false, false), (status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["receiver"], transport.Opened);
    }

    [Fact]
    public async Task OnlyTheHeadsetsOwnIdCountsNotAnotherJblDevice()
    {
        // The Quantum 610's receiver id, listed next to the 810: no charging for the 810.
        var (_, provider) = Setup(55, true, BhPortTransport.Info(0x0ecb, 0x205c, "other", 0xff13, 1, 5, "JBL Quantum610 Wireless"));
        var status = (await provider.PollAsync()).Single(s => s.Key == "jbl:2069");
        Assert.Equal(((int?)55, false, false), (status.Level, status.Charging, status.ChargingKnown));
    }

    [Fact]
    public async Task AHeadsetThatIsOffIsNotMadeCharging()
    {
        // The receiver says the headset is off: no reading, so 206A can't make one charging.
        var (_, provider) = Setup(90, false, Headset());
        foreach (var status in await provider.PollAsync()) Assert.False(status.ChargingKnown && status.Charging);
    }

    [Fact]
    public async Task AnotherVendorsDeviceWithTheSameProductIdIsNeverSeen()
    {
        var (_, provider) = Setup(90, true, BhPortTransport.Info(0x1234, 0x206a, "foreign", 0xff00, 1, 0, "Other"));
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((false, false), (status.Charging, status.ChargingKnown));
    }

    // Review on #828: 206A says only that SOME 810 is on the PC's USB cable. Windows HID paths of two
    // receivers (distinct device instances) and of a second collection of the first receiver's interface 5.
    private const string ReceiverA1 = @"\\?\hid#vid_0ecb&pid_2069&mi_05&col01#8&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string ReceiverA2 = @"\\?\hid#vid_0ecb&pid_2069&mi_05&col02#8&1a2b3c4d&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string ReceiverB1 = @"\\?\hid#vid_0ecb&pid_2069&mi_05&col01#8&5e6f7a8b&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static HidDeviceInfo At(string path, ushort page = 0xff13) => BhPortTransport.Info(0x0ecb, 0x2069, path, page, 1, 5, "JBL Quantum810 Wireless");

    [Fact]
    public async Task WithTwoReceiversTheHeadsetOnUsbCantBeTiedToOneSoChargingStaysUnknown()
    {
        // The first receiver's headset is off the cable; the second receiver's headset is the one on USB.
        var transport = new BhPortTransport([At(ReceiverA1), At(ReceiverB1), .. Headset()]);
        transport.Device(ReceiverA1, featureReplies: [[0x68, 1], [0x49, 90]]);
        transport.Device(ReceiverB1, featureReplies: [[0x68, 1], [0x49, 40]]);
        var provider = new GenericHidProtocolProvider("jbl_quantum350", transport, transport.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("jbl:2069", (int?)90, false, false, true), (status.Key, status.Level, status.Charging, status.ChargingKnown, status.Online));
        Assert.Equal([ReceiverA1], transport.Opened);
        Assert.Contains(provider.Diagnostics, line => line.Contains("0ecb:206a is listed, but 2 receivers are attached", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("PC's USB cable: charging", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OneReceiverWithTwoCollectionsCountsOnceAndStillShowsCharging()
    {
        // Physical receivers are counted, not HID collections: two collections of one receiver's interface 5.
        var transport = new BhPortTransport([At(ReceiverA1), At(ReceiverA2, 0xff14), .. Headset()]);
        transport.Device(ReceiverA1, featureReplies: [[0x68, 1], [0x49, 90]]);
        var provider = new GenericHidProtocolProvider("jbl_quantum350", transport, transport.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("jbl:2069", (int?)90, true, true), (status.Key, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal([ReceiverA1], transport.Opened);
        Assert.Contains(provider.Diagnostics, line => line.Contains("0ecb:206a is listed, so the headset is on the PC's USB cable: charging", StringComparison.Ordinal));
    }
}
