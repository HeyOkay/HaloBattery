using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.VendorMouseQueryWire;

namespace HaloBattery.Tests;

/// <summary>
/// tests/test_hidapi_report_lengths.py ReadersWithoutLengthsTests (#687, 831e1aee): hidapi 0.15-shaped
/// entries carry no report lengths, so the reader must still try when Windows cannot tell them
/// either, and must still skip a collection whose Windows lengths are really too short.
/// </summary>
public sealed class HidReportLengthReadersTests
{
    [Fact]
    public async Task MoondropIsQueriedWhenNoLengthIsKnown()
    {
        // report_length(d, "output_report_byte_length") or 64: the request keeps its 64 bytes.
        var a = Moon(); var s = new List<HidReplayStep> { Enum(0x35d8, a) }; MoonRead(s, a, MoonBattery());
        var t = new VendorMouseQueryTransport(s); t.Caps.Values[Convert.ToHexString(a.Path)] = null;
        var r = Assert.Single(await new MoondropProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal((50, true), (r.Level, r.Online)); Assert.Single(t.Caps.Calls); t.Complete();
    }

    [Fact]
    public async Task MoondropUsesTheWindowsLengthsWhenAvailable()
    {
        // _query_caps -> (8, 2, 0): really too short, so nothing is written.
        var a = Moon(); var t = new VendorMouseQueryTransport([Enum(0x35d8, a)]); t.Caps.Set(a, input: 8, output: 2);
        var r = Assert.Single(await new MoondropProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Null(r.Level); Assert.False(r.Online); Assert.Equal("", r.Via); t.Complete();
    }

    [Fact]
    public async Task MoondropSendsAtTheOutputLengthWindowsReports()
    {
        var a = Moon(); var s = new List<HidReplayStep> { Enum(0x35d8, a) }; MoonRead(s, a, MoonBattery(70), length: 32);
        var t = new VendorMouseQueryTransport(s); t.Caps.Set(a, input: 10, output: 32);
        Assert.Equal(70, Assert.Single(await new MoondropProvider(t, t.Clock, t.Caps).PollAsync()).Level); t.Complete();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MsiQueryModelIsOpenedWithOrWithoutWindowsLengths(bool known)
    {
        // test_msi_query_model_is_opened_when_hidapi_gives_no_lengths / _with_windows_lengths (65, 65, 0):
        // out_len = report_length(...) or 65, so both send the 65-byte request.
        var a = Msi(0x9e22, page: 0xff0d, usage: 0xb0);
        var t = new VendorMouseQueryTransport([Enum(0x0db0, a), Open(a), Write(MsiRequest()), Read(MsiReply()), Close()]);
        if (known) t.Caps.Set(a, input: 65, output: 65); else t.Caps.Values[Convert.ToHexString(a.Path)] = null;
        var r = Assert.Single(await new MsiProvider(t, t.Clock, t.Caps, () => 1000).PollAsync());
        Assert.Equal(("msi:9e22", 86, true), (r.Key, r.Level, r.Online)); t.Complete();
    }

    [Theory]
    [InlineData(64, 65)] [InlineData(65, 64)] [InlineData(0, 0)]
    public async Task MsiQueryModelWithAKnownShortReportIsNotOpened(int input, int output)
    {
        var a = Msi(0x9e22, page: 0xff0d, usage: 0xb0); var t = new VendorMouseQueryTransport([Enum(0x0db0, a)]); t.Caps.Set(a, input, output);
        Assert.Empty(await new MsiProvider(t, t.Clock, t.Caps, () => 1000).PollAsync()); t.Complete();
    }

    [Fact]
    public async Task MsiPassiveModelListensWhenTheInputLengthIsUnknown()
    {
        var a = Msi(0x0d4c, page: 0xff10, usage: 6);
        var t = new VendorMouseQueryTransport([Enum(0x0db0, a), Open(a), Read([0xa0, 77, 7, 0]), Close()]); t.Caps.Values[Convert.ToHexString(a.Path)] = null;
        Assert.Equal(57, Assert.Single(await new MsiProvider(t, t.Clock, t.Caps, () => 1000).PollAsync()).Level); t.Complete();
    }

    [Fact]
    public async Task MsiPassiveModelWithAKnownShortInputIsNotOpened()
    {
        var a = Msi(0x0d4c, page: 0xff10, usage: 6); var t = new VendorMouseQueryTransport([Enum(0x0db0, a)]); t.Caps.Set(a, input: 6);
        Assert.Empty(await new MsiProvider(t, t.Clock, t.Caps, () => 1000).PollAsync()); t.Complete();
    }

    [Fact]
    public async Task WraithProbesAndListensWhenNoLengthIsKnown()
    {
        // wraith.py: length_at_least(feature, 9) admits the probe; length_at_least(input, 2) the listener.
        var a = Wraith();
        var t = new VendorMouseQueryTransport([Enum(0x093a, a), Open(a, "probe"), Send([9, 0x8f], id: "probe"), Feature([9, 0x8f, 0, 18], id: "probe"), Close("probe"),
            Open(a, "r") with { Failure = new IOException("busy") }, Open(a, "cmd"), Close("cmd")]);
        t.Caps.Values[Convert.ToHexString(a.Path)] = null;
        var r = Assert.Single(await new WraithProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(("Wraith W1", null, false), (r.Name, r.Level, r.Online)); t.Complete();
    }

    [Fact]
    public async Task WraithListenerWithUnknownInputLengthIsOpened()
    {
        var a = Wraith("first"); var b = Wraith("last");
        var t = new VendorMouseQueryTransport([Open(a, "r1"), Open(b, "r2"), Open(b, "cmd"), Send([9, 0x86, 0], id: "cmd"), Feature(id: "cmd"), Feature(id: "cmd"),
            Read(timeout: 50, id: "r1"), Read([9, 0xac], timeout: 50, id: "r2"), Close("r1"), Close("r2"), Close("cmd")]);
        Assert.Equal((44, true), await new WraithProvider(t, t.Clock, t.Caps).ReadStatusAsync([a, b], [a, b], false)); t.Complete();
    }
}
