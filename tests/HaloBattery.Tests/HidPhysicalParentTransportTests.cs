using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// The physical receiver of a HID collection, from its Windows path and device tree. HidPhysicalParent
// is shared with #850 (byte-identical there), whose HidPhysicalParentTests (in Device816EweadnX87Tests.cs)
// run the same cases; this copy keeps #842 covered on its own and has its own class name so both merge.
public sealed class HidPhysicalParentTransportTests
{
    [Theory]
    [InlineData(@"\\?\hid#vid_0c45&pid_fefe&mi_03#8&2a1b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"HID\VID_0C45&PID_FEFE&MI_03\8&2A1B3C4D&0&0000")]
    [InlineData(@"\\?\HID#VID_0C45&PID_FEFE&MI_02&Col01#8&11aa22&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}", @"HID\VID_0C45&PID_FEFE&MI_02&COL01\8&11AA22&0&0000")]
    [InlineData("x87-fefe-3-ff60-0061", null)]
    [InlineData(@"\\?\hid#vid_0c45&pid_fefe#{4d1e55b2-f16f-11cf-88cb-001111000030}", null)]
    [InlineData(@"\\?\hid#vid_0c45&pid_fefe&mi_03#8&2a1b3c4d&0&0000", null)]
    public void TheInstanceIdComesFromTheHidPath(string path, string? expected) =>
        Assert.Equal(expected, HidPhysicalParent.InstanceIdFromPath(path));

    [Fact]
    public void BothInterfacesOfOneReceiverNameTheSameCompositeDevice()
    {
        string[] interface3 = [@"USB\VID_0C45&PID_FEFE&MI_03\7&3A4B&0&0003", @"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", @"USB\ROOT_HUB30\4&ABC&0&0"];
        string[] interface4 = [@"USB\VID_0C45&PID_FEFE&MI_04\7&3A4B&0&0004", @"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", @"USB\ROOT_HUB30\4&ABC&0&0"];
        Assert.Equal(@"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", HidPhysicalParent.PickComposite(interface3));
        Assert.Equal(@"USB\VID_0C45&PID_FEFE\6&1F2E&0&2", HidPhysicalParent.PickComposite(interface4));
        Assert.Equal(@"USB\VID_0C45&PID_FEFE\6&5D6E&0&4",
            HidPhysicalParent.PickComposite([@"usb\vid_0c45&pid_fefe&mi_03\7&9&0&0003", @"usb\vid_0c45&pid_fefe\6&5d6e&0&4"]));
    }

    [Fact]
    public void ADeviceWithoutInterfacesIsItsOwnParent() =>
        Assert.Equal(@"USB\VID_1234&PID_5678\SN01", HidPhysicalParent.PickComposite([@"USB\VID_1234&PID_5678\SN01", @"USB\ROOT_HUB30\4&ABC&0&0"]));

    [Fact]
    public void AnAdapterOrHubFurtherUpIsNeverTheReceiver()
    {
        // Bluetooth: the USB node above is the PC's Bluetooth adapter, shared by every paired device.
        Assert.Null(HidPhysicalParent.PickComposite([@"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&02046D_PID&B023\8&1&0&0016",
            @"BTHLE\DEV_D1A2B3C4D5E6\7&2&0&D1A2B3C4D5E6", @"BTH\MS_BTHLE\6&3&0&2", @"USB\VID_8087&PID_0029\5&4&0&10"]));
        Assert.Null(HidPhysicalParent.PickComposite([@"USB\VID_0C45&PID_FEFE&MI_03\7&3A4B&0&0003"]));
        Assert.Null(HidPhysicalParent.PickComposite([]));
    }

    [Fact]
    public void APathThatIsNotAWindowsHidPathResolvesToUnknown() =>
        Assert.Null(HidPhysicalParent.Resolve(System.Text.Encoding.ASCII.GetBytes("x87-fefe-3-ff60-0061")));
}
