using System.Security.Cryptography;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.AudioDialectTestWire;

namespace HaloBattery.Tests;

public sealed class SonyH9iiTests
{
    private static SonyH9IIProvider Provider(KeyboardTransactionsTransport t, bool legacy = false) => new(t, t.Clock, t.Caps, () => t.Clock.Milliseconds / 1000d, legacy);
    [Theory]
    [InlineData(0, 0, 0, false, true)] [InlineData(100, 1, 100, true, true)] [InlineData(60, 2, 60, false, false)] [InlineData(60, 255, 60, false, false)] [InlineData(101, 0, null, false, false)]
    public void ExactSixtyFourByteAudioStatusAcceptsUnknownChargeWithoutInventedMagicOrChecksum(byte raw, byte charge, int? level, bool charging, bool known)
    {
        var r = H9IIStatus(raw, charge); r[6] = 0; r[7] = 0; r[8] = 0x14; r[11] = 77; r[13] = 33; var got = SonyH9IIProvider.ParseStatus(r); if (level is int n) Assert.Equal((n, charging, known), got); else Assert.Null(got); Assert.Null(SonyH9IIProvider.ParseStatus(r[..63])); Assert.Null(SonyH9IIProvider.ParseStatus([.. r, 0])); Assert.Null(SonyH9IIProvider.ParseStatus(H9IIRequest()));
    }
    [Fact]
    public void PathIdentityIsCasefoldedStrictUtf8AndIndependentOfSerial()
    {
        Assert.Equal(SonyH9IIProvider.PathKey("ONE"), SonyH9IIProvider.PathKey("one"u8.ToArray())); Assert.Equal("sony_h9ii:" + Convert.ToHexString(SHA256.HashData("strasse"u8)).ToLowerInvariant(), SonyH9IIProvider.PathKey("Straße")); Assert.Null(SonyH9IIProvider.PathKey(new byte[] { 255 })); Assert.Null(SonyH9IIProvider.PathKey("a\0b")); Assert.Null(SonyH9IIProvider.PathKey(""));
    }
    [Theory]
    [InlineData(63, 64)] [InlineData(64, 63)] [InlineData(0, 0)]
    public async Task InvalidPresentCapsCloseBeforeDrainOrWrite(int input, int output)
    { var a = H9II(); var t = new KeyboardTransactionsTransport([Open(a), Close()]); t.Caps.Set(a, input, output); Assert.Null(await Provider(t).ReadAsync(a.Path, 1)); t.Complete(); }
    [Theory]
    [InlineData(64, false)] [InlineData(127, false)] [InlineData(128, true)]
    public async Task LargerOutputMetadataRequiresFullPaddedCompletionWhileCanonicalQueryRemains64(int sent, bool valid)
    {
        var a = H9II(); var s = new List<HidReplayStep> { Open(a), Read(64, 1), Write(H9IIRequest(), result: sent) }; if (valid) s.Add(Read(64, 25, H9IIStatus())); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 128, 128); var got = await Provider(t).ReadAsync(a.Path, 1); if (valid) Assert.Equal((60, false, true), got); else Assert.Null(got); t.Complete();
    }
    [Fact]
    public async Task PresentUnknownCapsRejectButExplicitLegacyModeUsesSourceCanonicalReport()
    {
        var a = H9II(); var s = new List<HidReplayStep> { Open(a), Close() }; H9IIQuery(s, a); var t = new KeyboardTransactionsTransport(s); Assert.Null(await Provider(t).ReadAsync(a.Path, 1)); Assert.Equal((60, false, true), await Provider(t, true).ReadAsync(a.Path, 1)); Assert.Single(t.Caps.Calls); t.Complete();
    }
    [Fact]
    public async Task ContinuouslyNonemptyDrainStopsAtThirtyTwoAndNeverQueries()
    {
        var a = H9II(); var s = new List<HidReplayStep> { Open(a) }; for (int n = 0; n < 32; n++) s.Add(Read(64, 1, H9IIStatus())); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 64, 64); Assert.Null(await Provider(t).ReadAsync(a.Path, 1)); Assert.Equal(32, t.Clock.Milliseconds); t.Complete();
    }
    [Theory]
    [InlineData(0x1234, 0xfa8, 5, 0xff04, 1)] [InlineData(0x054c, 0xe53, 5, 0xff04, 1)] [InlineData(0x054c, 0xfa8, 4, 0xff04, 1)] [InlineData(0x054c, 0xfa8, 5, 0xff13, 1)] [InlineData(0x054c, 0xfa8, 5, 0xff04, 2)]
    public async Task EveryExactIdentityAndCollectionFieldMustMatchBeforeOpening(int vid, int pid, int iface, int page, int usage)
    { var a = Info(vid, pid, page: page, usage: usage, iface: iface); var t = new KeyboardTransactionsTransport([Enum(0x054c, a)]); Assert.Empty(await Provider(t).PollAsync()); Assert.Empty(t.Caps.Calls); t.Complete(); }
    [Fact]
    public async Task ThreeSecondSharedBudgetDefersFourthReceiverAndCursorMakesItFirstNextPoll()
    {
        var receivers = Enumerable.Range(0, 4).Select(n => H9II(n.ToString())).OrderBy(H9IIKey, StringComparer.Ordinal).ToArray(); var s = new List<HidReplayStep> { Enum(0x054c, receivers) }; foreach (var a in receivers.Take(3)) H9IISilent(s, a); s.Add(Enum(0x054c, receivers)); H9IIQuery(s, receivers[3], 77); foreach (var a in receivers.Take(3)) s.Add(Open(a) with { Failure = new IOException("busy") }); var t = new KeyboardTransactionsTransport(s); foreach (var a in receivers) t.Caps.Set(a, 64, 64); var p = Provider(t); Assert.Empty(await p.PollAsync()); Assert.Equal(3000, t.Clock.Milliseconds); Assert.Equal(3, p.SnapshotState().Cursor); var r = Assert.Single(await p.PollAsync()); Assert.Equal(77, r.Level); Assert.Equal(H9IIKey(receivers[3]), r.Key); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterReadOrCloseRestoresRoundRobinCursor(bool close)
    {
        var receivers = new[] { H9II("a"), H9II("b") }.OrderBy(H9IIKey, StringComparer.Ordinal).ToArray(); var s = new List<HidReplayStep> { Enum(0x054c, receivers) }; H9IIQuery(s, receivers[0]); var t = new KeyboardTransactionsTransport(s); foreach (var a in receivers) t.Caps.Set(a, 64, 64); using var c = new CancellationTokenSource(); int reads = 0; if (close) t.AfterClose = c.Cancel; else t.AfterRead = () => { if (++reads == 2) c.Cancel(); }; var p = Provider(t); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Equal(0, p.SnapshotState().Cursor); t.Complete();
    }
    [Fact]
    public async Task UnexpectedCloseFailureEscapesAndRollsBackAlreadyAdvancedCursor()
    {
        var receivers=new[]{H9II("a"),H9II("b")}.OrderBy(H9IIKey,StringComparer.Ordinal).ToArray();var s=new List<HidReplayStep>{Enum(0x054c,receivers)};H9IIQuery(s,receivers[0]);s[^1]=s[^1] with{Failure=new ApplicationException("unexpected close failure")};var t=new KeyboardTransactionsTransport(s);foreach(var a in receivers)t.Caps.Set(a,64,64);var p=Provider(t);await Assert.ThrowsAsync<ApplicationException>(()=>p.PollAsync());Assert.Equal(0,p.SnapshotState().Cursor);t.Complete();
    }
}
