using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

// INCOTT on the shared PixArt ids 093A:522C / 622C, read by WraithProvider. Facts from
// OpenMouse-Project/mouse-protocol src/incott/index.ts and docs/incott-testing.md @fbb6b751
// (AGPL-3.0, facts only): identity 09 8F -> 09 8F 01 <model> ... (byte 2 a fixed 01 guard, model
// codes 01 02 03 06 08 09 0E), and the pushed 09 status, captured over a full charge cycle on a
// G23V2: 09 5F 10 .. = 95 % on battery, 09 E1 10 .. = charging, 225 - 128 = 97 %.
public sealed class OpenMouseIncottTests
{
    private static readonly byte[] G23V2Identity = [9, 0x8f, 1, 0x0e, 2, 0xf0, 0xf1, 0, 0xff];

    [Fact]
    public void TheCapturedIncottStatusFramesDecodeWithTheWraithRule()
    {
        Assert.Equal((95, false), WraithProvider.ParseStatus([9, 0x5f, 0x10, 4, 0, 0x0f, 0x0f, 0x10]));
        Assert.Equal((97, true), WraithProvider.ParseStatus([9, 0xe1, 0x10, 4, 0, 0x0f, 0x0f, 0x10]));
    }

    [Theory]
    [InlineData(0x01)] [InlineData(0x02)] [InlineData(0x03)] [InlineData(0x06)] [InlineData(0x08)] [InlineData(0x09)] [InlineData(0x0e)]
    public async Task ProbeAcceptsEachIncottModelCodeBehindTheGuardByte(int model)
    {
        var a = Wraith(); var t = new VendorMouseQueryTransport([Open(a), Send([9, 0x8f]), Feature([9, 0x8f, 1, (byte)model, 2, 0xf0, 0xf1, 0, 0xff]), Close()]);
        Assert.Equal(model, await new WraithProvider(t, t.Clock, t.Caps).ProbeAsync([a])); t.Complete();
    }

    [Theory]
    [InlineData(0, 0x0e)]   // an INCOTT code without the 01 guard byte
    [InlineData(1, 0x05)]   // the guard byte with a code in neither table
    [InlineData(1, 0x0f)]
    public async Task ProbeRefusesUnguardedOrUnknownIncottCodes(int guard, int model)
    {
        var a = Wraith(); var t = new VendorMouseQueryTransport([Open(a), Send([9, 0x8f]), Feature([9, 0x8f, (byte)guard, (byte)model]), Close()]);
        Assert.Null(await new WraithProvider(t, t.Clock, t.Caps).ProbeAsync([a])); t.Complete();
    }

    [Theory]
    [InlineData(false, "incott:522c", "2.4 GHz receiver")]
    [InlineData(true, "incott:622c", "USB cable")]
    public async Task AnIncottIsReadFromItsPushedStatusUnderItsOwnKeyAndName(bool cable, string key, string via)
    {
        var a = Wraith(cable: cable);
        var t = new VendorMouseQueryTransport([Enum(0x093a, a), Open(a, "probe"), Send([9, 0x8f], id: "probe"), Feature(G23V2Identity, id: "probe"), Close("probe"),
            Open(a, "r"), Open(a, "cmd"), Send([9, 0x86, 0], id: "cmd"), Feature(id: "cmd"), Feature(id: "cmd"),
            Read([9, 0xe1, 0x10, 4, 0, 0x0f, 0x0f, 0x10], timeout: 50, id: "r"), Close("r"), Close("cmd")]);
        t.Caps.Set(a, input: 9, feature: 9);
        var r = Assert.Single(await new WraithProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal((key, "INCOTT G23V2", (int?)97, true, true, via), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Via));
        t.Complete();
    }

    [Fact]
    public async Task AWraithKeepsItsKeyAndName()
    {
        var a = Wraith();
        var t = new VendorMouseQueryTransport([Enum(0x093a, a), Open(a, "probe"), Send([9, 0x8f], id: "probe"), Feature([9, 0x8f, 0, 20], id: "probe"), Close("probe"),
            Open(a, "r"), Open(a, "cmd"), Send([9, 0x86, 0], id: "cmd"), Feature(id: "cmd"), Feature(id: "cmd"),
            Read([9, 0x2c], timeout: 50, id: "r"), Close("r"), Close("cmd")]);
        t.Caps.Set(a, input: 2, feature: 9);
        var r = Assert.Single(await new WraithProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, false), (r.Key, r.Name, r.Level, r.Charging));
        t.Complete();
    }

    [Fact]
    public void WraithCodesStayWraithAndTheGoldenModelNameIsUnchanged()
    {
        Assert.Equal("Wraith W1", WraithProvider.DisplayName(18));
        Assert.Equal("Wraith W1", WraithProvider.ModelName(1));   // golden record: ModelName(1)
        Assert.Equal("INCOTT Ghero", WraithProvider.DisplayName(1));
        Assert.Equal("INCOTT G23V2", WraithProvider.DisplayName(8));
    }
}
