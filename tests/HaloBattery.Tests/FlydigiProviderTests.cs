using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

/// <summary>FlydigiProvider (#614, Python 9a641d40/f5aff040) beyond the golden replay of
/// test_flydigi_standalone: registration, identity, loader and cancellation edges.</summary>
public sealed class FlydigiProviderTests
{
    private static readonly byte[] Info = Convert.FromHexString("035aa50100008201000000000300000041710000000000000000000000000000");

    private sealed class Pad(params byte[][] frames) : IHidDevice
    {
        private readonly Queue<byte[]> queue = new(frames);
        public int Writes;
        public int Write(ReadOnlySpan<byte> report) { Writes++; return 33; }
        public byte[] Read(int length, int timeoutMilliseconds) => Writes < 2 ? [] : queue.TryDequeue(out var frame) ? frame : [];
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }

    private sealed class Hid(params HidDeviceInfo[] infos) : IHidTransport
    {
        public Func<IHidDevice> Device = () => new Pad(Info);
        public int Opened, Enumerations;
        public Exception? EnumerateFailure;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Enumerations++;
            return EnumerateFailure is { } failure ? throw failure : vendorId == 0x37D7 ? infos : [];
        }
        public IHidDevice OpenPath(byte[] path) { Opened++; return Device(); }
    }

    private static HidDeviceInfo Collection(string path = "\\\\?\\hid#vid_37d7&pid_2401&mi_01#receiver-a#guid") =>
        new(System.Text.Encoding.ASCII.GetBytes(path), 0x37D7, 0x2401, null, 0, null, null, 0xFFA0, 1, -1);

    [Fact]
    public void RegistryAdmitsOneFlydigiProviderRightAfterXInput()
    {
        var providers = ProviderRegistry.Create(hid: Substitute.For<IHidTransport>(), controllers: Substitute.For<IControllerSnapshotSource>());
        var names = providers.Select(provider => provider.Name).ToList();
        Assert.Single(names, name => name == "flydigi");
        Assert.Equal(names.IndexOf("xinput") + 1, names.IndexOf("flydigi"));
        Assert.Equal(names, ProviderRegistry.AdmittedNames);
        Assert.DoesNotContain(providers, provider => provider.Name == "flydigi" && provider is not FlydigiProvider);
    }

    [Fact]
    public void FamilyIsListedAndLabelledInEveryLocale()
    {
        Assert.True(SettingsParityCatalog.IsFamily("flydigi"));
        var localizer = new Localizer();
        foreach (var language in localizer.Languages.Values)
            Assert.False(string.IsNullOrWhiteSpace(language.Messages["provider.flydigi"]?.GetValue<string>()), language.Code);
    }

    [Fact]
    public void EndpointHashLowersAsciiOnlyAndKeysAreSixteenHexCharacters()
    {
        string lower = FlydigiProvider.Endpoint("\\\\?\\hid#vid_37d7&pid_2401#a"u8);
        Assert.Equal(lower, FlydigiProvider.Endpoint("\\\\?\\HID#VID_37D7&PID_2401#A"u8));
        Assert.NotEqual(lower, FlydigiProvider.Endpoint("\\\\?\\hid#vid_37d7&pid_2401#b"u8));
        Assert.NotEqual(FlydigiProvider.Endpoint([0xC4]), FlydigiProvider.Endpoint([0xE4]));   // not ASCII: kept as is
        Assert.Matches("^[0-9a-f]{64}$", lower);
    }

    [Fact]
    public async Task EnumerationFailureIsNoDeviceAndNeverLoadsXInput()
    {
        int loads = 0;
        var hid = new Hid(Collection()) { EnumerateFailure = new IOException("gone") };
        var provider = new FlydigiProvider(hid, xinputLoader: () => { loads++; return null; }, monotonicSeconds: () => 1);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(0, loads);
        Assert.Empty(provider.Diagnostics);
    }

    [Fact]
    public async Task AbsentDllIsLoadedOnceAndReadingCarriesThePythonFields()
    {
        int loads = 0;
        var hid = new Hid(Collection());
        var provider = new FlydigiProvider(hid, xinputLoader: () => { loads++; return null; }, monotonicSeconds: () => 1);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Single(await provider.PollAsync());
        Assert.Equal(1, loads);
        Assert.Equal(("FlyDigi Vader 5 Pro", (int?)60, false, true, true, "flydigi", "gamepad", ""), (status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online, status.Source, status.Kind, status.Approx));
        Assert.Equal("flydigi:" + FlydigiProvider.Endpoint(Collection().Path)[..16], status.Key);
        Assert.Equal(status.Key, Assert.Single(provider.LegacyKeyAliases).Value);
    }

    [Fact]
    public async Task UnreadableFrameIsRefusedAndRetriedOnlyAfterFifteenSeconds()
    {
        double now = 50;
        var hid = new Hid(Collection()) { Device = () => new Pad(new byte[32]) };
        var provider = new FlydigiProvider(hid, xinputLoader: () => null, monotonicSeconds: () => now);
        Assert.Empty(await provider.PollAsync());
        now += 14.9;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(1, hid.Opened);
        Assert.Contains(provider.Diagnostics, line => line.StartsWith("[Flydigi] retry deferred for 0.1s (", StringComparison.Ordinal));
        now += 0.1;
        hid.Device = () => new Pad(Info);
        Assert.Equal(60, Assert.Single(await provider.PollAsync()).Level);
    }

    [Fact]
    public async Task CancellationIsHonouredBeforeAnyEndpointIsOpened()
    {
        var hid = new Hid(Collection());
        var provider = new FlydigiProvider(hid, xinputLoader: () => null, monotonicSeconds: () => 1);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancelled.Token));
        Assert.Equal(0, hid.Opened);
    }

    [Fact]
    public void DiagnosticsAndAliasesAreCopies()
    {
        var provider = new FlydigiProvider(new Hid(), xinputLoader: () => null);
        Assert.Empty(provider.Diagnostics);
        Assert.Empty(provider.LegacyKeyAliases);
        Assert.NotSame(provider.LegacyKeyAliases, provider.LegacyKeyAliases);
    }
}
