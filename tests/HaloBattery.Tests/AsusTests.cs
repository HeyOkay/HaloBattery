using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.AsusTestWire;

namespace HaloBattery.Tests;

public sealed class AsusTests
{
    [Fact]
    public async Task AuthoritativeAbsentAsusVidSkipsAllHidApiAndMetadata()
    {
        var native = Substitute.For<IHidTransport>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var caps = Substitute.For<HaloBattery.Core.Providers.Generic.IGenericHidReportCaps>(); var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new AsusProvider(cache, reportCaps: caps).PollAsync()); Assert.Empty(native.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(1, cache.AbsentSkips);
    }

    [Theory]
    [InlineData(0xffff, 0, 0xff01)]
    [InlineData(0x1a72, 1, 0xff01)]
    [InlineData(0x1a72, 0, 0x0001)]
    [InlineData(0x1ace, 0, 0xff02)]
    public async Task ForeignPidOrUnapprovedCollectionReceivesNoCommand(int pid, int iface, int page)
    {
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x0b05, 0).Returns([Info(pid, iface, page)]);
        Assert.Empty(await new AsusProvider(hid).PollAsync()); Assert.Single(hid.ReceivedCalls());
    }

    [Theory]
    [InlineData(0, false, 1, null)]
    [InlineData(0, true, 1, 0)]
    [InlineData(100, false, 1, 100)]
    [InlineData(101, true, 1, null)]
    [InlineData(4, false, 25, 100)]
    [InlineData(5, true, 25, null)]
    public void MouseStandbyAndScaleBoundariesAreSourceExact(int raw, bool charging, int scale, int? expected)
    {
        var result = AsusProvider.ParseReply(Mouse((byte)raw, charging), scale); Assert.Equal(expected, result?.Level);
        if (result is not null) Assert.Equal(charging, result.Value.Charging);
    }

    [Fact]
    public async Task MouseUsesLiteral65ByteRequestAndDrainsAtMostSixteenStaleReports()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true) };
        steps.AddRange(Enumerable.Range(0, 16).Select(_ => Read(65, 0, Mouse(99, true))));
        steps.Add(Mode(false)); steps.Add(Write(Packet(65, 0, 0x12, 7))); steps.Add(Read(65, 300, Mouse(87))); steps.Add(Close());
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal(87, status.Level); Assert.False(status.Charging); test.Complete();
    }

    [Fact]
    public async Task MouseTimeoutResendsExactlyThreeTimesWithOneTimeoutPerAttempt()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true), Read(65, 0), Mode(false) };
        for (int i = 0; i < 3; i++) { steps.Add(Write(Packet(65, 0, 0x12, 7))); steps.Add(Read(65, 300)); }
        steps.Add(Close()); var test = new AsusTestTransport(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    // Was ErrorMarkerOrAllZeroReplyEndsWithoutResending(error: true/false). The FF AA half changed on purpose: a
    // mouse's first FF AA is now resent once after 40 ms (OpenMouse mouse-protocol src/drivers/asus/hid.ts
    // @fbb6b751); the tests below pin that. An all-zero reply still ends the ask without a resend.
    [Fact]
    public async Task AllZeroReplyEndsWithoutResending()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info) };
        Ask(steps, info, Packet(65, 0, 0x12, 7), new byte[64]);
        var test = new AsusTestTransport(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Fact]
    public async Task MouseFfAaIsResentOnceAfter40MsAndASecondFfAaEndsTheAsk()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true), Read(65, 0), Mode(false),
            Write(Packet(65, 0, 0x12, 7)), Read(65, 300, Packet(64, 0xff, 0xaa)), Write(Packet(65, 0, 0x12, 7)), Read(65, 300, Packet(64, 0xff, 0xaa)), Close() };
        var test = new AsusTestTransport(steps); var provider = test.Provider();
        Assert.Empty(await provider.PollAsync()); Assert.Equal([40.0], test.Clock.Delays);
        Assert.Contains(provider.Diagnostics, line => line.Contains("asking once more", StringComparison.Ordinal)); test.Complete();
    }

    [Fact]
    public async Task MouseWakingWithFfAaIsReadOnTheResend()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true), Read(65, 0), Mode(false),
            Write(Packet(65, 0, 0x12, 7)), Read(65, 300, Packet(64, 0xff, 0xaa)), Write(Packet(65, 0, 0x12, 7)), Read(65, 300, Mouse(87)), Close() };
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((87, false), (status.Level, status.Charging)); test.Complete();
    }

    // The resend does not use up one of the three attempts: silence after it still gets the other two.
    [Fact]
    public async Task MouseSilenceAfterTheWakeResendKeepsItsThreeAttempts()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true), Read(65, 0), Mode(false),
            Write(Packet(65, 0, 0x12, 7)), Read(65, 300, Packet(64, 0xff, 0xaa)) };
        for (int i = 0; i < 3; i++) { steps.Add(Write(Packet(65, 0, 0x12, 7))); steps.Add(Read(65, 300)); }
        steps.Add(Close()); var test = new AsusTestTransport(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Fact]
    public async Task OmniMouseWakingWithFfAaIsReadOnTheResend()
    {
        var control = Receiver("alpha", 0xff02); var mouse = Receiver("alpha", 0xff01);
        var steps = new List<HidReplayStep> { Enumerate(control, mouse) };
        Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1a94), "pairs");
        steps.AddRange([Open(mouse, "mouse"), Mode(true, "mouse"), Read(64, 0, id: "mouse"), Mode(false, "mouse"), Write(Packet(64, 3, 0x12, 7), "mouse"),
            Read(64, 300, Packet(64, 3, 0xff, 0xaa), "mouse"), Write(Packet(64, 3, 0x12, 7), "mouse"), Read(64, 300, OmniMouse(80), "mouse"), Close("mouse")]);
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("ROG Harpe Ace Aim Lab Edition", 80), (status.Name, status.Level)); test.Complete();
    }

    // Keyboards and the Omni pair list keep the old rule: FF AA ends the ask without a resend.
    [Fact]
    public async Task DirectKeyboardFfAaIsNotResent()
    {
        var info = Info(0x1a07, 1, 0xff00, 1); var steps = new List<HidReplayStep> { Enumerate(info) };
        Ask(steps, info, Packet(65, 0, 0x12, 1), Packet(64, 0xff, 0xaa));
        var test = new AsusTestTransport(steps); Assert.Empty(await test.Provider().PollAsync()); Assert.Empty(test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task DrainExceptionStillAllowsCapturedQueryWithoutInventingModeRestore()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true), Read(65, 0) with { Failure = new IOException("queue unavailable") }, Write(Packet(65, 0, 0x12, 7)), Read(65, 300, Mouse(55)), Close() };
        var test = new AsusTestTransport(steps); Assert.Equal(55, Assert.Single(await test.Provider().PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task WriteExceptionAbortsButRawNegativeReturnIsIgnoredAsInSource()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info), Open(info), Mode(true), Read(65, 0), Mode(false), Write(Packet(65, 0, 0x12, 7)) with { Failure = new IOException("gone") }, Close(), Enumerate(info), Open(info), Mode(true), Read(65, 0), Mode(false), Write(Packet(65, 0, 0x12, 7)) with { Result = -1 }, Read(65, 300, Mouse(55)), Close() };
        var test = new AsusTestTransport(steps); var provider = test.Provider(); Assert.Empty(await provider.PollAsync()); Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task TwoInterleavedOmniReceiversRouteOnlyTheirOwnMouseAndKeyboardSlots()
    {
        var ac = Receiver("alpha", 0xff02); var ak = Receiver("alpha", 0xff00); var am = Receiver("alpha", 0xff01);
        var bc = Receiver("beta", 0xff02); var bk = Receiver("beta", 0xff00); var bm = Receiver("beta", 0xff01);
        var steps = new List<HidReplayStep> { Enumerate(bk, ac, bm, ak, bc, am) };
        Ask(steps, bc, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1a72, 0x1b06), "bp");
        Ask(steps, bm, Packet(64, 3, 0x12, 7), OmniMouse(50), "bm");
        Ask(steps, bk, Packet(64, 2, 0x12, 1), Keyboard(70, 11), "bk");
        Ask(steps, ac, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1a94, 0x1a85), "ap");
        Ask(steps, am, Packet(64, 3, 0x12, 7), OmniMouse(80), "am");
        Ask(steps, ak, Packet(64, 2, 0x12, 1), Keyboard(40, charging: true), "ak");
        var test = new AsusTestTransport(steps); var result = (await test.Provider().PollAsync()).ToDictionary(status => status.Name);
        Assert.Equal(4, result.Count); Assert.Equal(50, result["ROG Gladius III Aimpoint"].Level); Assert.Equal(70, result["ROG Falchion RX Low Profile"].Level);
        Assert.Equal(80, result["ROG Harpe Ace Aim Lab Edition"].Level); Assert.Equal(40, result["ROG Azoth"].Level); Assert.True(result["ROG Azoth"].Charging); test.Complete();
    }

    [Fact]
    public async Task OmniOnlyFirstKnownMouseAndKeyboardAreQueriedAndPageDuplicateUsesLastPath()
    {
        var control = Receiver("alpha", 0xff02, usage: 77); var old = Receiver("alpha", 0xff01) with { Path = Receiver("alpha", 0xff01).Path.Concat(new byte[] { 120 }).ToArray() };
        var mouse = Receiver("alpha", 0xff01); var keyboard = Receiver("alpha", 0xff00);
        var steps = new List<HidReplayStep> { Enumerate(control, old, mouse, keyboard) };
        Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0xbeef, 0x1a94, 0x1a72, 0x1a85, 0x1b06), "pairs");
        Ask(steps, mouse, Packet(64, 3, 0x12, 7), OmniMouse(80), "mouse"); Ask(steps, keyboard, Packet(64, 2, 0x12, 1), Keyboard(40), "keyboard");
        var test = new AsusTestTransport(steps); var result = await test.Provider().PollAsync(); Assert.Equal(2, result.Count); test.Complete();
    }

    [Fact]
    public async Task PositiveSpeedNovaAzothIdentitySuppressesHarpeEvenWhenKeyboardChannelMissing()
    {
        var control = Receiver("speed", 0xff02, 0x1ad0); var mouse = Receiver("speed", 0xff01, 0x1ad0);
        var steps = new List<HidReplayStep> { Enumerate(control, mouse) }; Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1c12));
        var test = new AsusTestTransport(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Fact]
    public async Task SpeedNovaFullPairRecordAuthorizesOnlyAzothKeyboardQuery()
    {
        var control = Receiver("speed", 0xff02, 0x1ad0); var mouse = Receiver("speed", 0xff01, 0x1ad0); var keyboard = Receiver("speed", 0xff00, 0x1ad0);
        var steps = new List<HidReplayStep> { Enumerate(mouse, control, keyboard) }; Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1c12), "pairs");
        Ask(steps, keyboard, Packet(64, 2, 0x12, 1), Keyboard(91, charging: true), "keyboard");
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal("ROG Azoth 96 HE", status.Name); Assert.Equal(91, status.Level); Assert.Equal("keyboard", status.Kind); test.Complete();
    }

    [Fact]
    public async Task PartialSpeedNovaPairRecordCannotAuthorizeKeyboardOrSuppressCapturedHarpeRoute()
    {
        var control = Receiver("speed", 0xff02, 0x1ad0); var mouse = Receiver("speed", 0xff01, 0x1ad0); var keyboard = Receiver("speed", 0xff00, 0x1ad0);
        var steps = new List<HidReplayStep> { Enumerate(control, mouse, keyboard) }; Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1c12)[..7], "pairs");
        Ask(steps, mouse, Packet(64, 3, 0x12, 7), OmniMouse(55), "mouse");
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal("ROG Harpe II Ace", status.Name); Assert.Equal(55, status.Level); test.Complete();
    }

    [Theory]
    [InlineData(false, false, 90)]
    [InlineData(false, true, 70)]
    [InlineData(true, true, 90)]
    public async Task CableAndOmniReceiverDedupKeepsFirstReadingUnlessLaterChargingWins(bool cableCharge, bool omniCharge, int expected)
    {
        var cable = Info(0x1a70, path: "cable"); var control = Receiver("alpha", 0xff02); var mouse = Receiver("alpha", 0xff01);
        var steps = new List<HidReplayStep> { Enumerate(control, mouse, cable) }; Ask(steps, cable, Packet(65, 0, 0x12, 7), Mouse(90, cableCharge), "cable");
        Ask(steps, control, Packet(64, 1, 0xa0, 0, 0), Pairs(0x1a72), "pairs"); Ask(steps, mouse, Packet(64, 3, 0x12, 7), OmniMouse(70, omniCharge), "mouse");
        var test = new AsusTestTransport(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal("asus:rog-gladius-iii-aimpoint", status.Key); Assert.Equal(expected, status.Level); Assert.Equal(cableCharge || omniCharge, status.Charging); test.Complete();
    }

    [Fact]
    public async Task CancelledFinalMouseReplyClosesAndCannotLeaveAGreyCachedDevice()
    {
        var info = Info(0x1a72); var steps = new List<HidReplayStep> { Enumerate(info) }; Ask(steps, info, Packet(65, 0, 0x12, 7), Mouse(80)); steps.Add(Enumerate());
        using var cancel = new CancellationTokenSource(); var test = new AsusTestTransport(steps); int reads = 0; test.AfterRead = () => { if (++reads == 2) cancel.Cancel(); }; var provider = test.Provider();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }
}
