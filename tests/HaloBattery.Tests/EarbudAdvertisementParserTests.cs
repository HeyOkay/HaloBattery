using HaloBattery.Core.Providers.Vendors.Earbuds;

namespace HaloBattery.Tests;

/// <summary>#40: the AirPods proximity-pairing and Fast Pair battery decoders. Vectors from Python
/// PR #699 (tests/test_airpods.py, tests/test_fastpair.py): messages built byte by byte from the
/// documented layouts, a live AirPods 3 capture and a live Fast Pair advertisement.</summary>
public sealed class EarbudAdvertisementParserTests
{
    // The start of a real AirPods 3 advertisement captured on the project's test PC (#40):
    // 07 19 01 13 20 2b 98 8f; the remaining bytes (lid, colour, encrypted part) are zeros here.
    internal static readonly byte[] Capture = [.. Convert.FromHexString("07190113202b988f"), .. new byte[19]];

    internal static byte[] Message(ushort model = 0x2013, byte status = 0x2B, byte pods = 0x98, byte flags = 0x8F,
        byte prefix = 0x01, byte length = 0x19) =>
        [0x07, length, prefix, (byte)(model & 0xFF), (byte)(model >> 8), status, pods, flags, .. new byte[length - 6]];

    [Fact]
    public void TheCapturedAirPods3()
    {
        var p = AirPodsAdvertisement.Parse(Capture)!;
        Assert.Equal("AirPods 3", p.Model);
        // status bit 5 set: the left earbud broadcasts, so it is the low nibble
        Assert.Equal((80, 90, (int?)null), (p.Left, p.Right, p.Case));
        Assert.Equal((false, false, false), (p.LeftCharging, p.RightCharging, p.CaseCharging));
        Assert.Equal((true, true), (p.LeftInEar, p.RightInEar));          // 0x2B: both in ears
    }

    [Fact]
    public void TheRightEarbudBroadcastingSwapsTheNibblesAndChargeBits()
    {
        var p = AirPodsAdvertisement.Parse(Message(status: 0x0B, pods: 0x47, flags: 0x16))!;
        Assert.Equal((40, 70), (p.Left, p.Right));
        Assert.Equal((false, true), (p.LeftCharging, p.RightCharging));    // primary = right
        Assert.Equal(60, p.Case);
    }

    [Fact]
    public void CaseAndChargingBits()
    {
        var p = AirPodsAdvertisement.Parse(Message(status: 0x75, pods: 0x55, flags: 0x73))!;
        Assert.Equal((50, 50, 30), (p.Left, p.Right, p.Case));
        Assert.Equal((true, true, true), (p.LeftCharging, p.RightCharging, p.CaseCharging));
        Assert.True(p.InCase);
    }

    [Theory]
    [InlineData(0x0, 0)] [InlineData(0x9, 90)] [InlineData(0xA, 100)]
    [InlineData(0xB, null)] [InlineData(0xE, null)] [InlineData(0xF, null)]
    public void LevelNibbles(int nibble, int? level)
    {
        var p = AirPodsAdvertisement.Parse(Message(pods: (byte)nibble, flags: (byte)(0x80 | nibble)))!;
        Assert.Equal(level, p.Left);
        Assert.Equal(level, p.Case);
    }

    [Fact]
    public void ThePairingMessageMayFollowAnotherOne()
    {
        byte[] nearby = Convert.FromHexString("10050118000000");             // a Nearby Info message first
        Assert.Equal(80, AirPodsAdvertisement.Parse([.. nearby, .. Capture])!.Left);
    }

    [Fact]
    public void AnythingElseIsRefused()
    {
        Assert.Null(AirPodsAdvertisement.Parse([]));
        Assert.Null(AirPodsAdvertisement.Parse(Convert.FromHexString("10050118000000")));
        Assert.Null(AirPodsAdvertisement.Parse(Capture.AsSpan(0, 20)));                  // cut short
        Assert.Null(AirPodsAdvertisement.Parse(Message(length: 0x12)));                  // other length
        Assert.Null(AirPodsAdvertisement.Parse(Message(prefix: 0x00)));                  // pairing mode
        Assert.Null(AirPodsAdvertisement.Parse(Message(model: 0x200A))!.Model);          // AirPods Max: not here
        Assert.Null(AirPodsAdvertisement.Parse([0x07]));
    }

    [Fact]
    public void EveryKnownModelIsAnEarbudModel()
    {
        Assert.Equal(new ushort[] { 0x2002, 0x200E, 0x200F, 0x2013, 0x2014, 0x2019, 0x201B, 0x2024, 0x2027 },
            AirPodsAdvertisement.Models.Keys.Order());
        Assert.DoesNotContain((ushort)0x200A, AirPodsAdvertisement.Models.Keys);       // AirPods Max
    }

    // ---- Fast Pair

    private static readonly byte[] Filter = [0x40, 0x0a, 0x1b, 0x2c, 0x3d];    // account key filter, 4 bytes, show UI
    private static readonly byte[] Salt = [0x21, 0x5e, 0x77];                  // salt, 2 bytes

    internal static byte[] AccountData(int kind = FastPairAdvertisement.BatteryShow, params byte[] battery) =>
        battery.Length == 0 ? [0x00, .. Filter, .. Salt]
            : [0x00, .. Filter, .. Salt, (byte)(battery.Length << 4 | kind), .. battery];

    // Heard on the project's test PC on 2026-12-06 from somebody's earbuds two rooms away
    // (-90 dBm): filter 00 08 69 80, salt ce 7a, battery "show": left unknown (0xff: the
    // charging bit over 0x7f), right 85 %, case 90 %.
    internal static readonly byte[] LiveFastPair = Convert.FromHexString("00400008698021ce7a33ff555a");

    [Fact]
    public void ALiveFastPairAdvertisement()
    {
        var p = FastPairAdvertisement.Parse(LiveFastPair)!;
        Assert.Equal(new FastPairBatteryValue[] { new(null, false), new(85, false), new(90, false) }, p.Values);
        Assert.True(p.Shown);
    }

    [Fact]
    public void LeftRightCaseWithChargingAndUnknown()
    {
        var p = FastPairAdvertisement.Parse(AccountData(FastPairAdvertisement.BatteryShow, 0x55, 0x80 | 64, 0x7F))!;
        Assert.Equal(new FastPairBatteryValue[] { new(85, false), new(64, true), new(null, false) }, p.Values);
        Assert.True(p.Shown);
    }

    [Fact]
    public void TheHideUiTypeStillCarriesTheValues()
    {
        var p = FastPairAdvertisement.Parse(AccountData(FastPairAdvertisement.BatteryHide, 50, 51, 90))!;
        Assert.Equal(new FastPairBatteryValue[] { new(50, false), new(51, false), new(90, false) }, p.Values);
        Assert.False(p.Shown);
    }

    [Fact]
    public void NoBatteryFieldPairingModeOrDamageIsNothing()
    {
        Assert.Null(FastPairAdvertisement.Parse(AccountData()));                                     // account data only
        Assert.Null(FastPairAdvertisement.Parse(Convert.FromHexString("123456")));                   // model id, pairing mode
        Assert.Null(FastPairAdvertisement.Parse(AccountData(FastPairAdvertisement.BatteryShow, 50, 51, 90)[..^1]));   // cut short
        Assert.Null(FastPairAdvertisement.Parse([0x10, .. AccountData(FastPairAdvertisement.BatteryShow, 50)[1..]])); // version 1
        Assert.Null(FastPairAdvertisement.Parse([]));
        Assert.Null(FastPairAdvertisement.Parse([0x00, 0x13, 0x32])); // model ID, not a 50% battery
        Assert.Null(FastPairAdvertisement.Parse([0x00, 0x14, 0x64]));
    }

    [Fact]
    public void AValueOver100IsUnknown() =>
        Assert.Equal(new FastPairBatteryValue[] { new(null, false) }, FastPairAdvertisement.Parse(AccountData(FastPairAdvertisement.BatteryShow, 0x80 | 101))!.Values);
}
