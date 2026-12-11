using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// The BatteryHub ports' collection filter (PR #1 review, providers part B item 1): a report
// length Windows cannot tell is accepted, a length it reports is refused only when it is too
// short for the exchange, and a longer one (65 bytes for an unnumbered 64-byte report) is fine.
public sealed class BatteryHubReportLengthTests
{
    private sealed class MapCaps : IGenericHidReportCaps
    {
        public Dictionary<string, HidReportLengths?> Answers { get; } = new(StringComparer.Ordinal);
        public int Calls { get; private set; }
        public HidReportLengths? Get(byte[] path)
        {
            Calls++;
            return Answers.GetValueOrDefault(System.Text.Encoding.ASCII.GetString(path));
        }
    }

    private static MapCaps Caps(string path, HidReportLengths? lengths) { var caps = new MapCaps(); caps.Answers[path] = lengths; return caps; }
    private static readonly BhFakeTransport NoDevice = new([], new(new()));

    public static TheoryData<string, int, int, int, bool> InputOutputCases => new()
    {
        // reader, Windows input, output, feature, accepted
        { "niceboy", 33, 33, 0, true }, { "niceboy", 65, 65, 0, true }, { "niceboy", 6, 33, 0, false }, { "niceboy", 33, 3, 0, false }, { "niceboy", 33, 0, 0, false },
        { "scyrox", 64, 64, 0, true }, { "scyrox", 65, 65, 0, true }, { "scyrox", 63, 65, 0, false }, { "scyrox", 65, 63, 0, false },
        { "semico", 65, 65, 0, true }, { "semico", 64, 64, 0, true }, { "semico", 6, 65, 0, false }, { "semico", 65, 5, 0, false },
        { "crociris", 65, 65, 0, true }, { "crociris", 6, 5, 0, true }, { "crociris", 5, 65, 0, false }, { "crociris", 65, 4, 0, false },
        { "piao", 0, 0, 64, true }, { "piao", 0, 0, 65, true }, { "piao", 0, 0, 7, true }, { "piao", 0, 0, 6, false }, { "piao", 0, 0, 0, false },
        { "evga", 0, 0, 65, true }, { "evga", 0, 0, 9, true }, { "evga", 0, 0, 8, false },
    };

    private static bool Picked(string reader, MapCaps? caps)
    {
        var token = CancellationToken.None;
        return reader switch
        {
            "niceboy" => new NiceboyProvider(NoDevice, caps: caps).Pick([Info(NiceboyProvider.VendorId, NiceboyProvider.ProductId, "p", 0x0001, 0x0000, 0)], token) is not null,
            "scyrox" => new ScyroxProvider(NoDevice, caps: caps).Pick([Info(ScyroxProvider.VendorId, ScyroxProvider.ProductId, "p", 0xff00, 0x0002)], token) is not null,
            "semico" => new SemicoProvider(NoDevice, caps: caps).Pick([Info(SemicoProvider.VendorId, SemicoProvider.Dongle, "p", 0xff02, 0x0002, 0)], token).Count == 1,
            "crociris" => new CrocirisProvider(NoDevice, caps: caps).Pick([Info(CrocirisProvider.VendorId, CrocirisProvider.ProductId, "p", 0xff0a, 0x0001)], token) is not null,
            "piao" => new PiaoProvider(NoDevice, caps: caps).Pick([Info(PiaoProvider.VendorId, 0x1015, "p", 0xff00, 0x0001)], 0x1015, token) is not null,
            "evga" => new EvgaProvider(NoDevice, caps: caps).Pick([Info(EvgaProvider.VendorId, EvgaProvider.Cable, "p", 0xffff, 0x0000, 2)], EvgaProvider.Cable, token) is not null,
            _ => throw new ArgumentOutOfRangeException(nameof(reader)),
        };
    }

    [Theory]
    [MemberData(nameof(InputOutputCases))]
    public void AReportedLengthIsRefusedOnlyWhenTooShort(string reader, int input, int output, int feature, bool accepted) =>
        Assert.Equal(accepted, Picked(reader, Caps("p", new(input, output, feature))));

    [Theory]
    [InlineData("niceboy")] [InlineData("scyrox")] [InlineData("semico")] [InlineData("crociris")] [InlineData("piao")] [InlineData("evga")]
    public void AnUnknownLengthIsAccepted(string reader)
    {
        Assert.True(Picked(reader, Caps("p", null)));      // Windows could not tell
        Assert.True(Picked(reader, null));                  // no caps source (not the native transport)
    }

    [Fact]
    public void AFailedLookupIsAskedAgainAfterTheRetryWindowNotEveryPoll()
    {
        var caps = Caps("p", null);
        var provider = new NiceboyProvider(NoDevice, caps: caps);
        var infos = new[] { Info(NiceboyProvider.VendorId, NiceboyProvider.ProductId, "p", 0x0001, 0x0000, 0) };
        Assert.NotNull(provider.Pick(infos));
        Assert.NotNull(provider.Pick(infos));
        Assert.Equal(1, caps.Calls);                        // the failed lookup is cached, not repeated per poll
        caps.Answers["p"] = new(5, 33, 0);
        Assert.NotNull(provider.Pick(infos));               // still inside HidReportLengthLookup.RetrySeconds
    }

    private static async Task<int> PressPlayOpens(HidReportLengths? lengths)
    {
        var clock = new BhFakeClock();
        byte[] reply = Pad(Bytes(6, 5, 0x26), 64); reply[13] = 64;
        var fake = new BhFakeHid(clock, replies: [reply]);
        var provider = new GenericHidProtocolProvider("pressplay", new BhFakeTransport([Info(0x7768, 0x6434, "p", 0xffb2, 1)], fake), clock, reportCaps: Caps("p", lengths));
        await provider.PollAsync();
        return fake.Opens;
    }

    [Fact]
    public async Task PressPlayRefusesOnlyReportsTooShortForItsExchange()
    {
        Assert.Equal(1, await PressPlayOpens(null));
        Assert.Equal(1, await PressPlayOpens(new(64, 64, 0)));
        Assert.Equal(1, await PressPlayOpens(new(65, 65, 0)));   // refused by the old exact-64 rule
        Assert.Equal(0, await PressPlayOpens(new(13, 64, 0)));
        Assert.Equal(0, await PressPlayOpens(new(64, 1, 0)));
    }

    private static async Task<int> ZebronicsOpens(HidReportLengths? lengths)
    {
        var clock = new BhFakeClock();
        var fake = new BhFakeHid(clock, features: [Bytes(6, 0, 2, 0, 0, 75, 0, 0)]);
        var provider = new GenericHidProtocolProvider("zebronics", new BhFakeTransport([Info(0x3554, 0xfc0a, "p", 0xff02, 2)], fake), clock, reportCaps: Caps("p", lengths));
        await provider.PollAsync();
        return fake.Opens;
    }

    [Fact]
    public async Task ZebronicsRefusesOnlyFeatureReportsTooShortForItsReply()
    {
        Assert.Equal(1, await ZebronicsOpens(null));
        Assert.Equal(1, await ZebronicsOpens(new(0, 0, 8)));
        Assert.Equal(1, await ZebronicsOpens(new(0, 0, 65)));
        Assert.Equal(0, await ZebronicsOpens(new(0, 0, 7)));
    }
}
