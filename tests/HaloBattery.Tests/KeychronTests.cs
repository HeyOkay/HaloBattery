using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class KeychronTests
{
    private static HaloBattery.Core.Transport.HidDeviceInfo Key(string path = "a", int page = 0xffc1, int usage = 1, int iface = 4) => Info(0x3434, 0xd028, path, page, usage, iface);
    [Theory]
    [InlineData(0, false, 0)] [InlineData(0, true, 0)] [InlineData(100, true, 100)] [InlineData(101, false, null)] [InlineData(127, true, null)]
    public void BatteryMasksHighChargingBitAndRejectsOutOfRangeLowBits(byte raw, bool charging, int? expected)
    {
        var r = KeychronProvider.ParseLevel(KeyReply(raw, charging)); if (expected is int value) Assert.Equal((value, charging), r); else Assert.Null(r);
        Assert.Null(KeychronProvider.ParseLevel(KeyReply(raw)[..20])); Assert.Equal(KeyRequest(), KeychronProvider.MakeRequest());
    }
    [Theory]
    [InlineData(0xffc1, 1, 1, true, true)] [InlineData(0xff00, 1, 4, true, false)]
    [InlineData(0xffc1, 2, 4, true, false)] [InlineData(0xff60, 0x61, 4, false, false)]
    [InlineData(1, 6, 4, false, false)] [InlineData(0xff00, 1, 2, false, false)]
    public void BatteryCollectionAndOutputPermissionAreDifferentGates(int page, int usage, int iface, bool battery, bool output)
    { var d = Key(page: page, usage: usage, iface: iface); Assert.Equal(battery, KeychronProvider.IsBatteryCollection(d)); Assert.Equal(output, KeychronProvider.OutputFallbackAllowed(d)); }
    [Fact]
    public void InterfaceFourVendorCandidatesTakePrecedenceAndPathAloneDefinesIdentity()
    {
        var a = Key(iface: 1); var b = Key("b", page: 0xff00); var t = new KeyboardTransactionsTransport([]); var p = new KeychronProvider(t, t.Clock);
        Assert.Equal(new[] { b }, p.Picks([a, b])); Assert.Equal(KeyIdentity(a), KeychronProvider.Identity(a));
        Assert.Equal(KeychronProvider.Identity(a), KeychronProvider.Identity(a with { SerialNumber = "different", Product = "changed" })); Assert.NotEqual(KeychronProvider.Identity(a), KeychronProvider.Identity(b)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task VerifiedFfc1AllowsOutputAfterRefusedOrAcceptedSilentFeature(bool silent)
    {
        var a = Key(); var s = new List<HidReplayStep> { Open(a), Send(KeyRequest(), result: silent ? 64 : -1) }; if (silent) s.Add(Read(64, 500));
        s.Add(Write(KeyRequest())); s.Add(Read(64, 500, KeyReply(66, true))); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); Assert.Equal((66, true), await new KeychronProvider(t, t.Clock).QueryAsync(a)); t.Complete();
    }
    // qu1ncky/BatteryTray mice_platforms.rs @0d0cb99 (MIT): the 8K line's mice on their cable.
    [Theory]
    [InlineData(0xd049, "Keychron M6 8K")] [InlineData(0xd050, "Keychron M3 8K")] [InlineData(0xd051, "Keychron M3 Mini 8K")]
    [InlineData(0xd052, "Keychron M2 8K")] [InlineData(0xd053, "Keychron M4 8K")] [InlineData(0xd054, "Keychron M1 8K")]
    [InlineData(0xd055, "Keychron M2 Mini 8K")] [InlineData(0xd056, "Keychron M7 8K")] [InlineData(0xd060, "Keychron M6")]
    public async Task EightKMiceOnTheirCableAreReadOnFfc1UnderTheirOwnName(int pid, string name)
    {
        var a = Info(0x3434, pid, "cable", 0xffc1, 1, 4); var s = new List<HidReplayStep> { Enum(0x3434, Info(0x3434, pid, "kbd", 1, 6, 0), a) }; KeyQuery(s, a, KeyReply(66, true));
        var t = new KeyboardTransactionsTransport(s); var r = Assert.Single(await new KeychronProvider(t, t.Clock).PollAsync());
        Assert.Equal(($"keychron:{pid:x4}:" + KeyIdentity(a), name, 66, true, true), (r.Key, r.Name, r.Level!.Value, r.Charging, r.Online)); t.Complete();
    }
    [Fact]
    public async Task NonFfc1VendorRetainsFeatureOnlyAcrossThreeFailures()
    {
        var a = Key(page: 0xff00); var s = new List<HidReplayStep> { Open(a) }; for (int i = 0; i < 3; i++) s.Add(Send(KeyRequest(), result: -1)); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); Assert.Null(await new KeychronProvider(t, t.Clock).QueryAsync(a)); Assert.Equal(new double[] { 100, 100 }, t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task InvalidNonemptyFeatureReplyRetriesFeatureWithoutOutputAndReadErrorAborts()
    {
        var a = Key(); var t = new KeyboardTransactionsTransport([Open(a), Send(KeyRequest()), Read(64, 500, KeyReply(101)), Send(KeyRequest()), Read(64, 500) with { Failure = new IOException("unplug") }, Close()]);
        Assert.Null(await new KeychronProvider(t, t.Clock).QueryAsync(a)); Assert.Equal(new double[] { 100 }, t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task TwoReceiversKeepStableKeysAndSilentSiblingStillPreventsLegacyAlias()
    {
        var a = Key(); var b = Key("b"); var s = new List<HidReplayStep> { Enum(0x3434, a) }; KeyQuery(s, a, KeyReply(80));
        s.Add(Enum(0x3434, a, b)); KeyQuery(s, a, KeyReply(79)); s.Add(Open(b, "b")); s.Add(Send(KeyRequest(), "b")); s.Add(Read(64, 500, id: "b") with { Failure = new IOException("gone") }); s.Add(Close("b"));
        s.Add(Enum(0x3434, b)); KeyQuery(s, b, KeyReply(70), "b");
        var t = new KeyboardTransactionsTransport(s); var p = new KeychronProvider(t, t.Clock); var first = Assert.Single(await p.PollAsync()); Assert.Equal("", first.Kind);
        Assert.Equal(first.Key, p.LegacyKeyAliases["keychron:d028"]); Assert.Equal(first.Key, Assert.Single(await p.PollAsync()).Key); Assert.Empty(p.LegacyKeyAliases);
        var last = Assert.Single(await p.PollAsync()); Assert.Equal("keychron:d028:" + KeyIdentity(b), last.Key); Assert.NotEqual(first.Key, last.Key); t.Complete();
    }
    [Fact]
    public async Task ForeignPidAndViaOrKeyboardCollectionsReceiveNoCommands()
    {
        var a = Key(); var t = new KeyboardTransactionsTransport([Enum(0x3434, a with { ProductId = 0xffff }, Key("via", 0xff60, 0x61), Key("kbd", 1, 6))]);
        Assert.Empty(await new KeychronProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationAtReadOrDisposeRestoresPriorAlias(bool close)
    {
        var a = Key(); var s = new List<HidReplayStep> { Enum(0x3434, a) }; KeyQuery(s, a, KeyReply()); s.Add(Enum(0x3434, a)); KeyQuery(s, a, KeyReply(90));
        var t = new KeyboardTransactionsTransport(s); var p = new KeychronProvider(t, t.Clock); await p.PollAsync(); var before = p.LegacyKeyAliases; using var cancel = new CancellationTokenSource();
        if (close) t.AfterClose = cancel.Cancel; else t.AfterRead = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Equal(before, p.LegacyKeyAliases); t.Complete();
    }
}
