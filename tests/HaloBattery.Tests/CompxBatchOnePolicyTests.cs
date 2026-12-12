using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.CompxBatchOneWire;

namespace HaloBattery.Tests;

public sealed class CompxBatchOnePolicyTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task EachProviderSkipsAllNativeIoAndCapsWhenItsVidIsAuthoritativelyAbsent(int kind)
    {
        var native = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var cache = new HidEnumerationCache(native, presence);
        IDeviceProvider provider = kind switch { 0 => new AresonProvider(cache, caps: caps), 1 => new FantechProvider(cache, caps: caps), _ => new AttackSharkR11Provider(cache, caps: caps) };
        Assert.Empty(await provider.PollAsync()); Assert.Empty(native.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(1, cache.AbsentSkips);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AdditiveFullCapsQueryDoesNotChangeCompletedOutputLengthCache(bool missing)
    {
        var a = Info(); var caps = new CompxBatchOneCaps(); caps.Set(a, input: 17, output: 17, feature: 0); var compx = new CompXProtocol(caps);
        Assert.Equal(17, compx.OutputLength(a.Path)); caps.Values[Convert.ToHexString(a.Path)] = missing ? null : new(6, 65, 17);
        Assert.Equal(missing ? null : new HidReportLengths(6, 65, 17), compx.QueryReportLengths(a.Path));
        Assert.Equal(17, compx.OutputLength(a.Path)); Assert.Single(compx.SnapshotCaps()); Assert.Equal(2, caps.Calls.Count);
    }
    [Fact]
    public async Task CancellingFantechTransactionCannotEraseAresonCapsAddedAfterItsSnapshot()
    {
        var f = Info(0xfa7b, "f"); var a = Info(0xfa07, "a"); var t = new CompxBatchOneTransport([Enum(0x25a7, f), Enum(0x25a7, a)]); t.Caps.Set(f, feature: 16); t.Caps.Set(a, feature: 16);
        var areson = new AresonProvider(t, t.Clock, t.Caps); var fantech = new FantechProvider(t, t.Clock, t.Caps); using var cancel = new CancellationTokenSource(); Task<IReadOnlyList<DeviceStatus>>? seeded = null;
        t.Caps.AfterGet = () => { t.Caps.AfterGet = null; seeded = areson.PollAsync(); Assert.True(seeded.IsCompletedSuccessfully); cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fantech.PollAsync(cancel.Token)); Assert.NotNull(seeded); Assert.Empty(await seeded);
        Assert.Empty(fantech.SnapshotCaps()); Assert.Equal(16, areson.SnapshotCaps()[Convert.ToHexString(a.Path)]?.Feature); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellingEitherFullCapsConsumerCannotEraseAnotherR11OutputCache(bool fantech)
    {
        var cmd = Info(fantech ? 0xfa7b : 0xfa07); var r = R11(); var t = new CompxBatchOneTransport([Enum(0x25a7, cmd)]); t.Caps.Set(cmd, feature: 16); t.Caps.Set(r, output: 17);
        var r11 = new AttackSharkR11Provider(t, t.Clock, t.Caps); using var cancel = new CancellationTokenSource();
        t.Caps.AfterGet = () => { t.Caps.AfterGet = null; Assert.Equal(r, r11.Pick([r])); cancel.Cancel(); };
        IDeviceProvider target = fantech ? new FantechProvider(t, t.Clock, t.Caps) : new AresonProvider(t, t.Clock, t.Caps);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => target.PollAsync(cancel.Token)); Assert.Equal(17, r11.SnapshotState().Caps[Convert.ToHexString(r.Path)]); t.Complete();
    }
}
