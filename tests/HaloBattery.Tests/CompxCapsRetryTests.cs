using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// A failed report-length lookup is retried after HidReportLengthLookup.RetrySeconds instead of
// being cached for the life of the process (PR #1 review, providers part B item 4).
public sealed class CompxCapsRetryTests
{
    private sealed class CountingCaps : IGenericHidReportCaps
    {
        public HidReportLengths? Answer { get; set; }
        public int Calls { get; private set; }
        public HidReportLengths? Get(byte[] path) { Calls++; return Answer; }
    }

    private static async Task AssertRetried(Func<CountingCaps, Func<double>, IDeviceProvider> create)
    {
        double now = 100;
        var caps = new CountingCaps();
        var provider = create(caps, () => now);
        await provider.PollAsync();
        Assert.Equal(1, caps.Calls);
        await provider.PollAsync();
        now += HidReportLengthLookup.RetrySeconds - 1;
        await provider.PollAsync();
        Assert.Equal(1, caps.Calls);                          // still inside the retry window
        now += 1;
        await provider.PollAsync();
        Assert.Equal(2, caps.Calls);                          // asked again: the failure is not kept for good
        caps.Answer = new(0, 0, 0);                   // Windows answered: no feature report
        now += HidReportLengthLookup.RetrySeconds;
        await provider.PollAsync();
        Assert.Equal(3, caps.Calls);
        now += 10 * HidReportLengthLookup.RetrySeconds;
        await provider.PollAsync();
        Assert.Equal(3, caps.Calls);                          // a real answer is kept
    }

    [Fact]
    public async Task FantechRetriesAFailedLookupAfterThirtySeconds()
    {
        // A non-vendor collection with an unknown length is not a command candidate, so the poll
        // only asks for its caps and opens nothing.
        var info = Info(0x25a7, 0xfa7b, "f", 0x0001, 0x0002, 1);
        var clock = new BhFakeClock(); var transport = new BhFakeTransport([info], new BhFakeHid(clock));
        await AssertRetried((caps, mono) => new FantechProvider(transport, clock, caps, false, mono));
        Assert.Equal(0, transport.Device.Opens);
    }

    [Fact]
    public async Task AresonRetriesAFailedLookupAfterThirtySeconds()
    {
        // The command collection alone (no reply collection) is never opened.
        var info = Info(0x25a7, 0xfa07, "a", 0xff02, 0x0002, 1);
        var clock = new BhFakeClock(); var transport = new BhFakeTransport([info], new BhFakeHid(clock));
        await AssertRetried((caps, mono) => new AresonProvider(transport, clock, caps, false, mono));
        Assert.Equal(0, transport.Device.Opens);
    }
}
