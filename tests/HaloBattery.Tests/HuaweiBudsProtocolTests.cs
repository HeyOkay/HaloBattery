using HaloBattery.Core.Providers.Vendors.Earbuds;

namespace HaloBattery.Tests;

/// <summary>#663: HUAWEI FreeBuds' private protocol, against the published FreeBuds Pro 5 capture
/// (hrbtnog/freebuds-client docs/PROTOCOL.md 4.2, the Python test build's test vectors).</summary>
public sealed class HuaweiBudsProtocolTests
{
    internal static readonly byte[] Tx = Convert.FromHexString("5A0009000108010002000300FBB9");
    internal static readonly byte[] Rx = Convert.FromHexString("5A001B0001080101530203535345030301010104020A140502010106010A9F73");

    [Fact]
    public void TheOnlyRequestIsThePublishedBatteryFrame()
    {
        Assert.Equal(Tx, HuaweiBudsProtocol.BatteryRequest);
        Assert.Equal(0xFBB9, HuaweiBudsProtocol.Crc16Xmodem(Tx.AsSpan(0, Tx.Length - 2)));
        Assert.Equal(Tx, HuaweiBudsProtocol.Encode(HuaweiBudsProtocol.CommandBattery, [(1, []), (2, []), (3, [])]));
    }

    [Fact]
    public void ThePublishedReplyDecodesTo83And83And69Charging()
    {
        var buffer = new List<byte>(Rx);
        var frame = Assert.Single(HuaweiBudsProtocol.Split(buffer));
        Assert.Empty(buffer);
        Assert.Equal(HuaweiBudsProtocol.CommandBattery, frame.Command);
        var battery = HuaweiBudsProtocol.ParseBattery(frame)!;
        Assert.Equal((83, 83, 69, 83), (battery.Left, battery.Right, battery.Case, battery.Overall));
        Assert.Equal(new byte[] { 1, 1, 1 }, battery.Flags);
        Assert.Equal((83, 69, true, true, true), (battery.BudsLevel, battery.CaseLevel, battery.ChargingKnown, battery.BudsCharging, battery.CaseCharging));
        Assert.Equal("1=53 2=535345 3=010101 4=0A14 5=0101 6=0A", frame.Describe());
    }

    [Fact]
    public void ASplitReplyAfterGarbageIsJoined()
    {
        var buffer = new List<byte> { 0x00, 0x11 };
        buffer.AddRange(Rx[..10]);
        Assert.Empty(HuaweiBudsProtocol.Split(buffer));
        Assert.Equal(Rx[..10], buffer);                       // garbage dropped, the partial frame kept
        buffer.AddRange(Rx[10..]);
        Assert.Single(HuaweiBudsProtocol.Split(buffer));
        Assert.Empty(buffer);
    }

    [Fact]
    public void AWrongCrcIsDroppedAndTheNextFrameStillFound()
    {
        var bad = (byte[])Rx.Clone();
        bad[^1] ^= 1;
        Assert.Empty(HuaweiBudsProtocol.Split(new List<byte>(bad)));
        var buffer = new List<byte>(bad.Concat(Rx));
        var frame = Assert.Single(HuaweiBudsProtocol.Split(buffer));
        Assert.Equal(83, HuaweiBudsProtocol.ParseBattery(frame)!.Left);
    }

    [Fact]
    public void ImpossibleHeadersAndOverrunningParametersAreNotFrames()
    {
        // length 0x7FFF is over the frame limit: skipped, then the real frame is found
        var buffer = new List<byte> { 0x5A, 0x7F, 0xFF, 0x00, 0x01, 0x08 };
        buffer.AddRange(Rx);
        Assert.Single(HuaweiBudsProtocol.Split(buffer));
        // a CRC-valid frame whose TLV claims more bytes than it has is dropped whole
        var body = new byte[] { 0x5A, 0x00, 0x06, 0x00, 0x01, 0x08, 0x02, 0x09, 0x50 };
        ushort crc = HuaweiBudsProtocol.Crc16Xmodem(body);
        var overrun = new List<byte>(body) { (byte)(crc >> 8), (byte)crc };
        Assert.Empty(HuaweiBudsProtocol.Split(overrun));
        Assert.Empty(overrun);
    }

    [Fact]
    public void TheNotificationFormIsReadToo()
    {
        var frame = Assert.Single(HuaweiBudsProtocol.Split(new List<byte>(HuaweiBudsProtocol.Encode(
            HuaweiBudsProtocol.CommandBatteryNotify, [(1, [0x64]), (2, [0x5A, 0x50, 0x46]), (3, [0x00, 0x01])]))));
        var battery = HuaweiBudsProtocol.ParseBattery(frame)!;
        Assert.Equal(((ushort)0x0127, (int?)90, (int?)80, (int?)70, (int?)100), (frame.Command, battery.Left, battery.Right, battery.Case, battery.Overall));
        Assert.False(battery.ChargingKnown);                  // two flags: not the three-flag layout
        Assert.False(battery.BudsCharging);
    }

    [Fact]
    public void UnknownLevelsAndOtherCommands()
    {
        static HuaweiBudsFrame Frame(ushort command, params (byte, byte[])[] parameters) =>
            new(command, parameters.ToDictionary(p => p.Item1, p => p.Item2));
        var over = HuaweiBudsProtocol.ParseBattery(Frame(0x0108, (2, [0x65, 0x50, 0x46])))!;
        Assert.Equal((null, 80, 70, null), (over.Left, over.Right, over.Case, over.Overall));
        Assert.Null(HuaweiBudsProtocol.ParseBattery(Frame(0x0108, (3, [1, 1, 1]))));      // no levels at all
        Assert.Null(HuaweiBudsProtocol.ParseBattery(Frame(0x0108, (2, [0x50, 0x50]))));   // two levels only
        Assert.Null(HuaweiBudsProtocol.ParseBattery(Frame(0x0109, (1, [0x50]))));         // another command
        var overallOnly = HuaweiBudsProtocol.ParseBattery(Frame(0x0127, (1, [0x37])))!;
        Assert.Equal((55, null), (overallOnly.BudsLevel, overallOnly.CaseLevel));
    }

    [Theory]
    [InlineData(83, 60, 83, 60)]       // the earbud that runs out first
    [InlineData(0, 60, 60, 60)]        // 0 next to a live earbud: taken as absent
    [InlineData(0, 0, 40, 40)]         // both 0: the overall level
    public void TheEarbudsShowTheLowerLiveBud(int left, int right, int overall, int shown) =>
        Assert.Equal(shown, new HuaweiBudsBattery(left, right, 50, overall, []).BudsLevel);
}
