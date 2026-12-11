using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;

namespace HaloBattery.Tests;

/// <summary>Port of the test_device_wdbm_fractal.py cases added by Python 158408f1 (#656):
/// Windows hidapi 0.15 omits report lengths, so a missing length is unknown, not zero.</summary>
public sealed class FractalReportLengthTests
{
    private static readonly HidDeviceInfo Dongle = new("fractal-0001"u8.ToArray(), 0x36bc, 1, null, 0, null, "Fractal Scape", 0xff00, 1, 3);
    private sealed class Caps(HidReportLengths? value) : IGenericHidReportCaps { public int Calls; public HidReportLengths? Get(byte[] path) { Calls++; return value; } }

    [Theory]
    [InlineData(null, 24, false)] [InlineData(0, 24, true)] [InlineData(8, 24, true)] [InlineData(23, 24, true)] [InlineData(24, 24, false)] [InlineData(64, 24, false)]
    [InlineData(null, 4, false)] [InlineData(0, 4, true)] [InlineData(3, 4, true)] [InlineData(4, 4, false)]
    public void OnlyAReportedShortLengthIsTooShort(int? length, int minimum, bool expected) => Assert.Equal(expected, FractalProvider.TooShort(length, minimum));

    [Fact]
    public async Task AMissingLengthNoLongerSkipsTheScapesCollection()
    {
        // the collection is opened now; it vanishes mid-poll, so the poll ends on "no answer"
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x36bc, 0).Returns([Dongle]); hid.OpenPath(Arg.Any<byte[]>()).Returns(_ => throw new IOException("The device is not connected."));
        var provider = new FractalProvider(hid, caps: new Caps(null), nativeWriteErrorsAsNegative: false);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("fractal:scape", (int?)null, false), (status.Key, status.Level, status.Online));
        hid.Received(1).OpenPath(Arg.Is<byte[]>(p => p.SequenceEqual(Dongle.Path)));
    }

    [Theory]
    [InlineData(8, 64)] [InlineData(64, 3)]
    // a Windows caps answer of 0 is known (no such report), not unknown
    [InlineData(0, 64)] [InlineData(64, 0)]
    public async Task AReportedShortCollectionIsSkippedAndExplained(int input, int output)
    {
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x36bc, 0).Returns([Dongle]);
        var provider = new FractalProvider(hid, caps: new Caps(new(input, output, 0)), nativeWriteErrorsAsNegative: false);
        Assert.Empty(await provider.PollAsync()); hid.DidNotReceive().OpenPath(Arg.Any<byte[]>());
        Assert.Contains("no usable ff00:0001 collection", Assert.Single(provider.Diagnostics), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoScapeAtAllStaysSilent()
    {
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x36bc, 0).Returns([Dongle with { ProductId = 0x7777 }]);
        var provider = new FractalProvider(hid, caps: new Caps(new(64, 64, 0)), nativeWriteErrorsAsNegative: false);
        Assert.Empty(await provider.PollAsync()); Assert.Empty(provider.Diagnostics);
    }
}
