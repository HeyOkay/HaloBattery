using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>Port of the #608 case in tests/test_bluetooth_native.py: the native backend's charging state.</summary>
public sealed class BluetoothNativeTests
{
    private const string Mac = "AABBCCDDEEFF";
    private const string Root = "BTHENUM\\DEV_" + Mac + "\\7&123";

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void PnpBackendCarriesTheOptionalChargeProperty(int state, bool charging)
    {
        // cfgmgr32 decodes DEVPROP_TYPE_BYTE as int and DEVPROP_TYPE_UINT32 as uint; both are a state.
        foreach (object value in new object[] { state, (uint)state })
        {
            var provider = new BluetoothPnpProvider();
            var status = Assert.Single(provider.HandleSnapshot(new BluetoothSnapshot(
                [new BluetoothNode(Root, "Windows Headset", "OK", 75, null, value)], []))!);
            Assert.Equal(charging, status.Charging);
            Assert.True(status.ChargingKnown);
        }
    }

    [Fact]
    public void NodeWithoutTheChargePropertyKeepsTheLevelOnlyBehaviour()
    {
        var status = Assert.Single(new BluetoothPnpProvider().HandleSnapshot(new BluetoothSnapshot(
            [new BluetoothNode(Root, "Windows Headset", "OK", 75, null)], []))!);
        Assert.False(status.Charging);
        Assert.True(status.ChargingKnown);
    }

    [Fact]
    public void UInt32PropertyDecodesAsTheChargeState() =>
        Assert.Equal(1u, PnpCfgMgr32.DecodeProperty(7, [1, 0, 0, 0]));
}
