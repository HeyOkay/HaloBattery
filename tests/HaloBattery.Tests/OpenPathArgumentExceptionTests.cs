using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// HidApiNative.OpenPath throws ArgumentException for a path it cannot use (PR #1 review).
// An open that fails that way is an unusable device, like an IOException or Win32Exception:
// the reader reports nothing for it and the poll goes on instead of faulting.
public sealed class OpenPathArgumentExceptionTests
{
    private static BhPortTransport Failing(params Core.Transport.HidDeviceInfo[] infos) =>
        new(infos) { OpenFailure = new ArgumentException("invalid device path") };

    [Fact]
    public async Task AtkMercuryOpenRejectedAsInvalidPathReadsNothing()
    {
        var t = Failing();
        Assert.Null(await new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic).ReadMercuryAsync("x&mi_00&col02"u8.ToArray()));
        Assert.Single(t.Opened);
    }

    [Fact]
    public async Task DarkrimOpenRejectedAsInvalidPathShowsNothing()
    {
        var t = Failing(Info(DarkrimProvider.VendorId, DarkrimProvider.ProductId, "d", DarkrimProvider.UsagePage, DarkrimProvider.Usage, DarkrimProvider.Interface));
        var provider = new DarkrimProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  open: invalid device path", provider.Diagnostics);
    }

    [Fact]
    public async Task KeychronOpenRejectedAsInvalidPathAtEverySite()
    {
        var t = Failing(
            Info(0x3434, KeychronProvider.FourK, "4k", 0xff0a, 0x0001, 2),
            Info(0x3434, 0xd030, "mouse", 0x008c, 0x0001, 1),
            Info(0x3434, 0x0a50, "k5", 0xff60, 0x0061, 1));
        var provider = new KeychronProvider(t, t.Clock, nativeWriteErrorsAsNegative: false, monotonicSeconds: t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  [4K] open: invalid device path", provider.Diagnostics);
        Assert.Contains("  [1K] open: invalid device path", provider.Diagnostics);
        Assert.Contains("  [keyboard] open: invalid device path", provider.Diagnostics);
        Assert.Null(await provider.QueryAsync(Info(0x3434, 0xd030, "mouse", 0x008c, 0x0001, 1)));
        Assert.Contains("  open: invalid device path", provider.Diagnostics);
    }

    [Fact]
    public async Task BatteryHubReadersTreatAnInvalidPathAsAnUnusableDevice()
    {
        var crociris = Failing(Info(CrocirisProvider.VendorId, CrocirisProvider.ProductId, "c", 0xff0a, 0x0001));
        var evga = Failing(Info(EvgaProvider.VendorId, EvgaProvider.Cable, "e", 0xffff, 0x0000, 2));
        var niceboy = Failing(Info(NiceboyProvider.VendorId, NiceboyProvider.ProductId, "n", 0x0001, 0x0000, 0));
        var piao = Failing(Info(PiaoProvider.VendorId, 0x1015, "p", 0xff00, 0x0001));
        var scyrox = Failing(Info(ScyroxProvider.VendorId, ScyroxProvider.ProductId, "s", 0xff00, 0x0002));
        var semico = Failing(Info(SemicoProvider.VendorId, SemicoProvider.Dongle, "k", 0xff02, 0x0002, 0));
        foreach (var (transport, provider) in new (BhPortTransport, Core.Abstractions.IDeviceProvider)[]
        {
            (crociris, new CrocirisProvider(crociris, crociris.Clock, nativeWriteErrorsAsNegative: false)),
            (evga, new EvgaProvider(evga, evga.Clock, nativeWriteErrorsAsNegative: false)),
            (niceboy, new NiceboyProvider(niceboy, niceboy.Clock, nativeWriteErrorsAsNegative: false)),
            (piao, new PiaoProvider(piao, piao.Clock, nativeWriteErrorsAsNegative: false)),
            (scyrox, new ScyroxProvider(scyrox, scyrox.Clock, nativeWriteErrorsAsNegative: false)),
            (semico, new SemicoProvider(semico, semico.Clock, nativeWriteErrorsAsNegative: false)),
        })
        {
            Assert.Empty(await provider.PollAsync());
            Assert.NotEmpty(transport.Opened);
            Assert.Contains("  open: invalid device path", provider.Diagnostics);
        }
    }

    [Fact]
    public async Task RapooAndNuphyWh80TreatAnInvalidPathAsAnUnusableDevice()
    {
        var rapoo = Failing(Info(0x24ae, 0x1413, "r", 0xff00, 0x0002, 1));
        var rapooProvider = new RapooProvider(rapoo, rapoo.Clock);
        Assert.Empty(await rapooProvider.PollAsync());
        Assert.Contains("    open: invalid device path", rapooProvider.Diagnostics);

        var nuphy = Failing(Info(NuphyProvider.VendorId, NuphyProvider.Wh80ProductId, "w", 0x0001, 0x0000, 1));
        using var nuphyProvider = new NuphyProvider(nuphy, nuphy.Clock, nuphy.Clock.Monotonic, nativeWriteErrorsAsNegative: false);
        Assert.Empty(await nuphyProvider.PollAsync());
        Assert.Contains("[NuPhy] WH80 open: invalid device path", nuphyProvider.Diagnostics);
    }

    [Fact]
    public async Task NuphyHalo96ReaderEndsCleanlyOnAnInvalidPath()
    {
        var t = Failing();
        var reader = new NuphyHalo96Reader(t, "h"u8.ToArray(), t.Clock.Monotonic);
        await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));   // faulted before the fix
        Assert.False(reader.Alive);
        Assert.Equal(["  open: invalid device path"], reader.Diagnostics());
    }
}
