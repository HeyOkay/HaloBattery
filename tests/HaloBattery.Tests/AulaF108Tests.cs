using System.Security.Cryptography;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

public sealed class AulaF108Tests
{
    [Theory]
    [InlineData(0)] [InlineData(33)] [InlineData(100)] [InlineData(101)]
    public void LiteralThirtyThreeByteQueryAndChecksummedReplyHaveStrictLength(byte level)
    {
        Assert.Equal(SonixRequest(), AulaF108Provider.MakeRequest()); var r = SonixReply(level); Assert.Equal(level <= 100 ? (int?)level : null, AulaF108Provider.ParseReply(r)); Assert.Equal(level <= 100 ? (int?)level : null, AulaF108Provider.ParseReply(r[1..]));
        Assert.Null(AulaF108Provider.ParseReply(r[..5])); Assert.Null(AulaF108Provider.ParseReply([.. r, 0])); r[32] ^= 1; Assert.Null(AulaF108Provider.ParseReply(r));
    }
    [Theory]
    [InlineData(32, 33)] [InlineData(33, 32)] [InlineData(0, 0)]
    public async Task PresentMetadataWithUndersizedInputOrOutputClosesBeforeWriting(int input, int output)
    {
        var a = Aula(); var t = new KeyboardTransactionsTransport([Open(a), Close()]); t.Caps.Set(a, input, output); Assert.Null(await new AulaF108Provider(t, t.Clock, t.Caps).QueryAsync(a.Path)); Assert.Single(t.Caps.Calls); t.Complete();
    }
    [Fact]
    public async Task PresentNullMetadataRejectsButExplicitAbsentLegacyMetadataAllowsCanonicalWrite()
    {
        var a = Aula(); var t = new KeyboardTransactionsTransport([Open(a), Close(), Open(a), Write(SonixRequest()), Read(33, 150, SonixReply()), Close()]);
        Assert.Null(await new AulaF108Provider(t, t.Clock, t.Caps).QueryAsync(a.Path)); Assert.Equal(33, await new AulaF108Provider(t, t.Clock, t.Caps, legacyWithoutReportMetadata: true).QueryAsync(a.Path)); Assert.Single(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData(33, false)] [InlineData(63, false)] [InlineData(64, true)] [InlineData(-1, false)]
    public async Task SuccessfulWriteCountMustEqualAdvertisedOutputEvenThoughRequestRemainsCanonical(int count, bool accepted)
    {
        var a = Aula(); var s = new List<HidReplayStep> { Open(a), Write(SonixRequest(), result: count) }; if (accepted) s.Add(Read(33, 150, SonixReply())); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 33, 64);
        Assert.Equal(accepted ? 33 : (int?)null, await new AulaF108Provider(t, t.Clock, t.Caps).QueryAsync(a.Path)); t.Complete();
    }
    [Theory]
    [InlineData("Apple Keyboard", 3, 0xff60, 0x61)] [InlineData("2.4G Wireless Receiver", 3, 0xff60, 0x61)]
    [InlineData("F108Pro Dongle", 4, 0xff60, 0x61)] [InlineData("F108Pro Dongle", 3, 0xff02, 2)]
    public async Task ForeignSharedPidProductOrCollectionDoesNotOpenOrQueryCaps(string product, int iface, int page, int usage)
    {
        var a = Aula() with { Product = product, InterfaceNumber = iface, UsagePage = (ushort)page, Usage = (ushort)usage }; var t = new KeyboardTransactionsTransport([Enum(0x05ac, a)]); Assert.Empty(await new AulaF108Provider(t, t.Clock, t.Caps).PollAsync()); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Fact]
    public async Task CanonicalPathsAreSortedDeduplicatedAndSilentSiblingStillPreventsAlias()
    {
        var a = Aula("B"); var b = Aula("a"); var duplicate = Aula("A"); var s = new List<HidReplayStep> { Enum(0x05ac, a, b, duplicate), Open(b), Write(SonixRequest()), Read(33, 150, SonixReply(10)), Close(), Open(a), Write(SonixRequest()) };
        for (int i = 0; i < 4; i++) s.Add(Read(33, 150)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 33, 33); t.Caps.Set(b, 33, 33);
        var p = new AulaF108Provider(t, t.Clock, t.Caps); var r = Assert.Single(await p.PollAsync()); var hash = Convert.ToHexString(SHA256.HashData("path:a"u8)).ToLowerInvariant(); Assert.Equal("aula_f108:024f:" + hash, r.Key); Assert.False(r.ChargingKnown); Assert.Empty(p.LegacyKeyAliases); t.Complete();
    }
    [Fact]
    public void ReceiverPathStrictlyValidatesUtf8AndCasefoldsBeforeHashing()
    {
        Assert.Equal("strasse"u8.ToArray(), AulaF108Provider.ReceiverPath("Straße")); Assert.Null(AulaF108Provider.ReceiverPath(new byte[] { 0xff })); Assert.Null(AulaF108Provider.ReceiverPath("a\0b")); Assert.Null(AulaF108Provider.ReceiverPath(""));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationAtFinalReadOrCloseRestoresSingletonAlias(bool close)
    {
        var a = Aula(); var s = new List<HidReplayStep>(); for (int i = 0; i < 2; i++) { s.Add(Enum(0x05ac, a)); s.Add(Open(a)); s.Add(Write(SonixRequest())); s.Add(Read(33, 150, SonixReply())); s.Add(Close()); }
        var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 33, 33); var p = new AulaF108Provider(t, t.Clock, t.Caps); await p.PollAsync(); var old = p.LegacyKeyAliases; using var c = new CancellationTokenSource(); if (close) t.AfterClose = c.Cancel; else t.AfterRead = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Equal(old, p.LegacyKeyAliases); t.Complete();
    }
}
