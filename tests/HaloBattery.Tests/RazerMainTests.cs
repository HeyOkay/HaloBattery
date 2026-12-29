using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.Golden.RazerMainAdapters;

namespace HaloBattery.Tests;

public sealed class RazerMainTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData("00 00")]
    [InlineData("ff ff")]
    public async Task BarracudaRejectsOfflineAndInvalidVoltage(string voltage)
    {
        var fixture = new Fixture { Features = new([OldFrame($"ff 0f 05 fe 12 04 1f 08 05 03 05 01 {voltage} 32")]),
            Entries = [Entry(0x0536, "link", "Hid Interface", 3, 0xffc0, 1), Entry(0x0536, "rx", "Hid Interface", 3, 0xff00, 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(1, fixture.Opens);
        Assert.Empty(fixture.Writes);
    }
    [Theory]
    [InlineData("01 0e 40", 27)]
    [InlineData("01 0e 30", 25)]
    [InlineData("01 0e 20", 22)]
    [InlineData("01 0e 18", 21)]
    [InlineData("01 0e 10", 20)]
    [InlineData("01 0c f8", 0)]
    [InlineData("06 0f f0", 100)]
    public async Task BarracudaReceiverReadsOnlyTheVerifiedFeatureCollection(string sample, int expected)
    {
        var fixture = new Fixture { Features = new([OldFrame($"ff 0f 05 fe 12 04 1f 08 05 03 05 {sample} 32")]),
            Entries = [Entry(0x0536, "link", "Hid Interface", 3, 0xffc0, 1), Entry(0x0536, "rx", "Hid Interface", 3, 0xff00, 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var battery = Assert.Single(await provider.PollAsync());
        Assert.Equal(expected, battery.Level);
        Assert.True(battery.IsCoarseReading);
        Assert.False(battery.Charging);
        Assert.Equal("headset", battery.Kind);
        Assert.Empty(fixture.Writes);
        Assert.Equal(1, fixture.Opens);
    }
    // State 09 is charging. The cell voltage reads higher on the charger (3900 mV would be 70%), so the reader
    // shows charging with no level, like the 0528 path (#882 review). This replaced the PR's "09 0f 3c" = 70 case.
    [Theory]
    [InlineData("09 0f 3c")]
    [InlineData("09 0e 40")]
    public async Task BarracudaChargingShowsNoVoltageEstimate(string sample)
    {
        var fixture = new Fixture { Features = new([OldFrame($"ff 0f 05 fe 12 04 1f 08 05 03 05 {sample} 32")]),
            Entries = [Entry(0x0536, "link", "Hid Interface", 3, 0xffc0, 1), Entry(0x0536, "rx", "Hid Interface", 3, 0xff00, 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var battery = Assert.Single(await provider.PollAsync());
        Assert.Equal(("razer:0536:000000000000", (int?)null, true, true, true), (battery.Key, battery.Level, battery.Charging, battery.ChargingKnown, battery.Online));
        Assert.False(battery.IsCoarseReading);
        Assert.Equal("state.charging_level_unknown", battery.UiMessage);
        Assert.Equal("headset", battery.Kind);
        Assert.Contains(provider.Diagnostics, line => line.Contains("[0536] level hidden: voltage reads high while charging", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("voltage estimate=", StringComparison.Ordinal));
    }
    [Fact]
    public async Task BarracudaEstimateIsTranslatedInOtherLanguages()
    {
        var fixture = new Fixture { Features = new([OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e 40 32")]),
            Entries = [Entry(0x0536, "link", "Hid Interface", 3, 0xffc0, 1), Entry(0x0536, "rx", "Hid Interface", 3, 0xff00, 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var battery = Assert.Single(await provider.PollAsync());
        Assert.Equal("state.approx", battery.UiMessage);
        Assert.Equal(27, Assert.Contains("level", battery.UiParams));
        var text = new HaloBattery.Core.Localization.Localizer();
        Assert.Equal("about 27%", text.DeviceState(battery));
        Assert.Equal("etwa 27%", text.DeviceState(battery, language: "de"));
        Assert.Equal("environ 27 %", text.DeviceState(battery, language: "fr"));
    }
    // The 0536 receiver is read only with the observed pair on interface 3: FFC0:0001 next to exactly one
    // FF00:0001 (#882 review). A valid reply is queued, so an open would succeed and read a level, and the
    // OpenPath steps also count an attempt that fails.
    internal static HidDeviceInfo[] BarracudaGateMiss(string layout)
    {
        HidDeviceInfo link = Entry(0x0536, "link", "Hid Interface", 3, 0xffc0, 1), rx = Entry(0x0536, "rx", "Hid Interface", 3, 0xff00, 1);
        return layout switch
        {
            "companion missing" => [rx],
            "companion on another interface" => [Entry(0x0536, "link", "Hid Interface", 2, 0xffc0, 1), rx],
            "two candidates" => [link, rx, Entry(0x0536, "rx2", "Hid Interface", 3, 0xff00, 1)],
            "candidate on another interface" => [link, Entry(0x0536, "rx", "Hid Interface", 2, 0xff00, 1)],
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, null),
        };
    }
    [Theory]
    [InlineData("companion missing")]
    [InlineData("companion on another interface")]
    [InlineData("two candidates")]
    [InlineData("candidate on another interface")]
    public async Task BarracudaReceiverGateMissOpensNoCollection(string layout)
    {
        var fixture = new Fixture { Features = new([OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e 40 32")]), Entries = BarracudaGateMiss(layout) };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.DoesNotContain(fixture.Steps, step => step.Operation == HidReplayOperation.OpenPath);
        Assert.Equal(0, fixture.Opens);
        Assert.Empty(fixture.Writes);
    }
    // Each 0536 gate miss and the 0535 cable skip say why in Diagnostics, like the other skips (#882 review).
    [Theory]
    [InlineData("companion missing", "  skipped: no FFC0:0001 collection on interface 3")]
    [InlineData("companion on another interface", "  skipped: no FFC0:0001 collection on interface 3")]
    [InlineData("two candidates", "  skipped: 2 FF00:0001 collections on interface 3, expected 1")]
    [InlineData("candidate on another interface", "  skipped: 0 FF00:0001 collections on interface 3, expected 1")]
    public async Task BarracudaReceiverGateMissSaysWhyInDiagnostics(string layout, string line)
    {
        var fixture = new Fixture { Entries = BarracudaGateMiss(layout) };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(["[Razer] Hid Interface pid=0536, interfaces: " + fixture.Entries.Length, line], provider.Diagnostics);
    }
    [Fact]
    public async Task BarracudaCableSkipSaysWhyInDiagnostics()
    {
        var fixture = new Fixture { Entries = [Entry(0x0535, "usb", "Razer Barracuda X", 3, 0xff00, 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(["[Razer] Razer Barracuda X pid=0535, interfaces: 1", "  skipped: USB charging cable; battery is read from receiver 0536"], provider.Diagnostics);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllMainObservationsReplayWithNoUnlistedPendingOrExpectedDrivenState(bool reverse)
    {
        // Per-provider record counts come from GoldenIndex, grouped counts from GoldenExpectations.
        var result = await GoldenCoverageHarness.ReplayFamiliesAsync(reverse, output, "RazerMain");
        string[] providers = ["blackshark", "blackshark2020", "blackshark_v3", "razer"];
        Assert.Equal(providers.Select(GoldenIndex.Count), providers.Select(provider => result.Records.Count(record => record.Provider == provider)));
    }
    [Fact]
    public void ConstructorsAndDiagnosticsDoNoIo()
    {
        var transport = new MockHidTransport([]); using var provider = new RazerProvider(transport);
        Assert.Equal("razer", provider.Name); Assert.Empty(provider.Diagnostics);
        _ = new BlacksharkProtocol(transport, new Clock()); _ = new Blackshark2020Protocol(transport);
        transport.AssertComplete();
    }
    [Theory]
    [InlineData(0, 0)]
    [InlineData(128, 50)]
    [InlineData(181, 71)]
    [InlineData(255, 100)]
    public async Task GenericPollReadsTwoExactFeaturesWithPythonRounding(int raw, int expected)
    {
        var fixture = new Fixture { Entries = [Entry(0x00a8)] }; fixture.Mice["if0"] = new(0x1f, (byte)raw, 1);
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(expected, status.Level); Assert.True(status.Charging); Assert.True(status.Online);
        Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes);
        Assert.All(fixture.Mice["if0"].Requests, frame => { Assert.Equal(90, frame.Length); Assert.Equal(0x1f, frame[1]); Assert.Equal(7, frame[6]); Assert.Equal(frame[5] ^ frame[6] ^ frame[7], frame[88]); });
        Assert.Equal(new byte[] { 0x80, 0x84 }, fixture.Mice["if0"].Requests.Select(frame => frame[7]));
    }
    // qu1ncky/BatteryTray razer_peripheral.rs @0d0cb99: ids the table didn't have. The product string carries no
    // wireless word, so only the table admits them; the table's transaction id is the first one sent, and a
    // keyboard is asked on its own interface before the other collection.
    [Theory]
    [InlineData(0x0095, "Razer Orochi V2", 0x1f, 0, "")]
    [InlineData(0x00e0, "Razer Orochi V2", 0x1f, 0, "")]
    [InlineData(0x00da, "Razer Cobra HyperSpeed", 0x1f, 0, "")]
    [InlineData(0x00db, "Razer Cobra HyperSpeed", 0x1f, 0, "")]
    [InlineData(0x00e7, "Razer Naga V3 Pro", 0x1f, 0, "")]
    [InlineData(0x00e8, "Razer Naga V3 Pro", 0x1f, 3, "")]
    [InlineData(0x00ea, "Razer Basilisk V4 HyperSpeed", 0x1f, 3, "")]
    [InlineData(0x00eb, "Razer Basilisk V4 HyperSpeed", 0x1f, 3, "")]
    [InlineData(0x00ef, "Razer DeathAdder V4 Pro", 0x1f, 0, "")]
    [InlineData(0x00f0, "Razer DeathAdder V4 Pro", 0x1f, 0, "")]
    [InlineData(0x02c2, "Razer Pro Type Ergo", 0x9f, 2, "keyboard")]
    [InlineData(0x02c4, "Razer Pro Type Ergo", 0x1f, 3, "keyboard")]
    [InlineData(0x02cd, "Razer Joro", 0x1f, 3, "keyboard")]
    [InlineData(0x02d2, "Razer BlackWidow V4 Low-profile TKL HyperSpeed", 0x9f, 2, "keyboard")]
    [InlineData(0x02d4, "Razer BlackWidow V4 Low-profile TKL HyperSpeed", 0x1f, 3, "keyboard")]
    public async Task BatteryTrayIdsAreReadWithTheirTableTransactionIdAndInterface(int pid, string name, int tid, int iface, string kind)
    {
        var other = Entry((ushort)pid, "other", "Razer USB device", iface == 0 ? 1 : 0, 0xff00, 1);
        var own = Entry((ushort)pid, "own", "Razer USB device", iface, 1, 2);
        var fixture = new Fixture { Entries = kind.Length > 0 ? [other, own] : [own] };
        fixture.Mice["own"] = new((byte)tid, 0x80, 1); fixture.Mice["other"] = new((byte)tid, 0x80, 1);
        using var provider = new RazerProvider(fixture, fixture.Clock); var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((name, 50, true, kind, $"razer:{pid:x4}:000000000000"), (status.Name, status.Level.GetValueOrDefault(), status.Charging, status.Kind, status.Key));
        Assert.Equal(new[] { (byte)tid, (byte)tid }, fixture.Mice["own"].Requests.Select(frame => frame[1])); Assert.Empty(fixture.Mice["other"].Requests);
    }
    [Fact]
    public async Task TimeoutOnUnprovenPreferredTidStillWalksFallbacks()
    {
        var fixture = new Fixture { Entries = [Entry(0x00a8)] }; fixture.Mice["if0"] = new(0x9f, 0x80) { TimeoutTid = 0x1f };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Equal(50, (await provider.PollAsync()).Single().Level);
        Assert.Equal(new byte[] { 0x1f, 0x3f, 0xff, 0x9f, 0x9f }, fixture.Mice["if0"].Requests.Select(frame => frame[1]));
    }
    [Fact]
    public async Task ProvenCollectionSurvivesOpenFailureAndWrongTimeoutSibling()
    {
        var fixture = new Fixture { Entries = [Entry(0x027b, "kbd", "Razer Pro Type Ultra", 3, 0x59), Entry(0x027b, "sib", "Razer Pro Type Ultra", 5, 0xff00)] };
        fixture.Mice["kbd"] = new(0x1f, 0x80); fixture.Mice["sib"] = new() { Asleep = true };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.True((await provider.PollAsync()).Single().Online);
        fixture.Mice.Remove("kbd"); var asleep = (await provider.PollAsync()).Single(); Assert.False(asleep.Online); Assert.Equal(50, asleep.Level);
        fixture.Mice["kbd"] = new(0x1f, 0x80); Assert.True((await provider.PollAsync()).Single().Online);
        Assert.Equal(fixture.Opens, fixture.Closes);
    }
    [Fact]
    public async Task UnprovenOpenFailureUsesFiveMinuteDeadCacheButProvenPathDoesNot()
    {
        var fixture = new Fixture { Entries = [Entry(0x00a8)] }; using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); int steps = fixture.Steps.Count(step => step.Operation == HidReplayOperation.OpenPath);
        fixture.Mice["if0"] = new(); Assert.Empty(await provider.PollAsync()); Assert.Equal(steps, fixture.Steps.Count(step => step.Operation == HidReplayOperation.OpenPath));
        fixture.Clock.Now += 300; Assert.Single(await provider.PollAsync());
    }
    [Fact]
    public async Task KeyboardInterfaceRanksBeforeOtherCollectionsAndRetainsKindWhileAsleep()
    {
        var fixture = new Fixture { Entries = [Entry(0x0296, "wrong", iface: 0), Entry(0x0296, "right", iface: 2)] };
        fixture.Mice["wrong"] = new(0x9f); fixture.Mice["right"] = new(0x9f);
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Equal("keyboard", (await provider.PollAsync()).Single().Kind); Assert.Empty(fixture.Mice["wrong"].Requests);
        fixture.Mice["right"].Asleep = true; var asleep = (await provider.PollAsync()).Single(); Assert.False(asleep.Online); Assert.Equal("keyboard", asleep.Kind);
        fixture.Clock.Now += 300; Assert.Empty(await provider.PollAsync());
    }
    [Fact]
    public async Task EmptySerialVirtualCollectionsMergeOnlyWithSingleNamedDevice()
    {
        var virtualInfo = Entry(0x00a8, "virtual", product: "", iface: -1, serial: "");
        var fixture = new Fixture { Entries = [virtualInfo, Entry(0x00a8, "real", serial: "one")] };
        fixture.Mice["virtual"] = new(); fixture.Mice["real"] = new();
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Equal("razer:00a8:one", (await provider.PollAsync()).Single().Key); Assert.Empty(fixture.Mice["virtual"].Requests);
        fixture.Entries = [virtualInfo, Entry(0x00a8, "real", serial: "one"), Entry(0x00a8, "second", serial: "two")]; fixture.Mice["second"] = new();
        Assert.Equal(3, (await provider.PollAsync()).Count);
    }
    [Fact]
    public async Task CableSuppressesOnlyGreyedDifferentPidOfKnownSameModel()
    {
        var rx = Entry(0x007b, "rx"); var cable = Entry(0x007a, "usb");
        var fixture = new Fixture { Entries = [rx] }; fixture.Mice["rx"] = new(0xff); fixture.Mice["usb"] = new(0xff, charging: 1);
        using var provider = new RazerProvider(fixture, fixture.Clock);
        await provider.PollAsync(); fixture.Entries = [rx, cable]; fixture.Mice["rx"].Asleep = true;
        Assert.Equal("razer:007a:000000000000", (await provider.PollAsync()).Single().Key);
        fixture.Mice["rx"].Asleep = false; Assert.Equal(2, (await provider.PollAsync()).Count);
        fixture.Mice["rx"].Asleep = true; fixture.Mice["usb"].Asleep = true; Assert.Equal(2, (await provider.PollAsync()).Count);
    }
    [Theory]
    [InlineData(0x0550)]
    [InlineData(0x0535)]
    [InlineData(0x0536)]
    [InlineData(0x0552)]
    [InlineData(0x053a)]
    [InlineData(0x052e)]
    [InlineData(0x0565)]
    [InlineData(0x056e)]
    [InlineData(0x057c)]
    [InlineData(0x057d)]
    public async Task OtherProtocolsAndHeldPidNeverOpenAnyCollection(int pid)
    {
        // The fixture fails OpenPath while no reply is queued, and Opens counts only opens that succeed, so the case
        // passed even with a skip removed (#882 review: 0535). Queue a valid reply and check the OpenPath steps too.
        var fixture = new Fixture { Features = new([OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e 40 32")]),
            Entries = [Entry((ushort)pid, product: "Razer Blackshark Wireless", page: 0xff00, usage: 1, vendor: 0x1532)] };
        using var provider = new RazerProvider(fixture, fixture.Clock); Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.Opens); Assert.Empty(fixture.Writes);
        Assert.DoesNotContain(fixture.Steps, step => step.Operation == HidReplayOperation.OpenPath);
    }
    [Fact]
    public async Task EnumerationFailureDoesNotAccessHidAndRetainsDiagnostics()
    {
        var fixture = new Fixture { FailEnumeration = true }; using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); Assert.Contains(provider.Diagnostics, line => line.Contains("enumerate", StringComparison.Ordinal)); Assert.Equal(0, fixture.Opens);
    }
    [Fact]
    public async Task OpenFailuresDoNotLeakAndNextPaOrV3PollCanRecover()
    {
        var fixture = new Fixture { Pa = true, FailOpen = true };
        Assert.Equal("fail", (await new BlacksharkProtocol(fixture, fixture.Clock).ReadBatteryAsync([1], [])).State);
        fixture.Features.Enqueue(OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e c0 50"));
        Assert.Equal("fail", (await new Blackshark2020Protocol(fixture, fixture.Clock).ReadBatteryAsync([1], [])).State); Assert.Equal(0, fixture.Opens); Assert.Equal(0, fixture.Closes);
        fixture.Pa = false; fixture.V3 = true; fixture.Entries = V3Entries(); using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); fixture.FailOpen = false; Assert.Equal(97, (await provider.PollAsync()).Single().Level); Assert.Equal(1, fixture.Opens);
    }
    [Fact]
    public async Task Pa2023UsesOnlyAuthorizedVendorPageAndRealPaSession()
    {
        var fixture = new Fixture { Pa = true, Entries = [Entry(0x0555, "consumer", iface: 3, page: 12, usage: 1, vendor: 0x1532), Entry(0x0555, "pa", iface: 3, page: 0xff00, usage: 1, vendor: 0x1532)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(77, status.Level); Assert.True(status.Charging); Assert.Equal("razer:0555:000000000000", status.Key);
        Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes);
        Assert.All(fixture.Steps.Where(step => step.Operation == HidReplayOperation.OpenPath), step => Assert.Equal(Encoding.UTF8.GetBytes("pa"), step.Request));
        Assert.Equal(new byte[] { 0xe1, 0xe1, 0xe1, 0x21, 0xe1, 0xe1, 0xe1, 0x2a, 0xe1 }, fixture.Writes.Select(frame => frame[10]));
        Assert.Equal(new[] { 0, 1, 1, 0 }, fixture.Writes.Where(frame => frame[10] == 0xe1).TakeLast(4).Select(frame => (int)frame[11]));
    }
    [Fact]
    public async Task PaRejectsForeignVendorOrMismatchedPidWithoutIo()
    {
        var fixture = new Fixture { Pa = true }; using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Null(await provider.PollPaAsync(0x0555, "", [Entry(0x0555, page: 0xff00, vendor: 0x9999), Entry(0x0556, page: 0xff14, vendor: 0x1532)])); Assert.Equal(0, fixture.Opens);
    }
    [Theory]
    [InlineData(0, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    [InlineData(255, true)]
    public async Task PaRawBoundariesValidateBeforeQueryingCharging(int value, bool offline)
    {
        var fixture = new Fixture { Pa = true, PaBattery = (byte)value };
        var result = await new BlacksharkProtocol(fixture, fixture.Clock).ReadBatteryAsync([1], []);
        Assert.Equal(offline ? "offline" : "ok", result.State); Assert.Equal(offline ? null : (int?)value, result.Level);
        Assert.Equal(offline ? 0 : 1, fixture.Writes.Count(frame => frame[10] == 0x2a)); Assert.Equal(1, fixture.Closes);
    }
    [Fact]
    public async Task PaSilentBatteryHasExactlyThreeAttemptsAndOneQueryCleanup()
    {
        var fixture = new Fixture { Pa = true, PaBattery = null };
        Assert.Equal("offline", (await new BlacksharkProtocol(fixture, fixture.Clock).ReadBatteryAsync([1], [])).State);
        Assert.Equal(3, fixture.Writes.Count(frame => frame[10] == 0x21)); Assert.Single(fixture.Writes, frame => frame[10] == 0xe1 && frame[11] == 0); Assert.Equal(1, fixture.Closes);
        Assert.DoesNotContain(fixture.Writes, frame => frame[10] == 0x2a);
    }
    [Fact]
    public async Task PaReadErrorsRemainBoundedAndLeaveRemoteBeforeClose()
    {
        var fixture = new Fixture { Pa = true, FailRead = true };
        Assert.Equal("offline", (await new BlacksharkProtocol(fixture, fixture.Clock).ReadBatteryAsync([1], [])).State);
        Assert.Equal(3, fixture.Writes.Count(frame => frame[10] == 0x21)); Assert.Equal(1, fixture.Closes);
        Assert.Equal(BlacksharkProtocol.FrameRemote(false), fixture.Writes[^1]);
    }
    [Fact]
    public async Task GenericCancellationAfterSendDisposesItsCollection()
    {
        var fixture = new Fixture { Entries = [Entry(0x00a8)] }; fixture.Mice["if0"] = new(); using var cancellation = new CancellationTokenSource();
        fixture.Clock.OnDelay = _ => cancellation.Cancel(); using var provider = new RazerProvider(fixture, fixture.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancellation.Token)); Assert.Equal(fixture.Opens, fixture.Closes); Assert.Single(fixture.Mice["if0"].Requests);
    }
    [Fact]
    public async Task PaWakeRefusalsReopenOnceAndNeverInventRemoteOff()
    {
        var fixture = new Fixture { Pa = true, WriteResult = _ => -1 };
        var protocol = new BlacksharkProtocol(fixture, fixture.Clock);
        var result = await protocol.ReadBatteryAsync(Encoding.UTF8.GetBytes("pa"), []);
        Assert.Equal("nowake", result.State); Assert.Equal(2, fixture.Opens); Assert.Equal(2, fixture.Closes); Assert.Equal(8, fixture.Writes.Count);
        Assert.All(fixture.Writes, frame => Assert.Equal(BlacksharkProtocol.FrameRemote(true), frame));
        Assert.Equal(1003.3, fixture.Clock.Now, 6);
    }
    [Fact]
    public async Task PaAmbiguousWakeExceptionsAttemptOneSourceOffBeforeEachClose()
    {
        var fixture = new Fixture { Pa = true, WriteFailure = frame => frame[10] == 0xe1 && frame[11] == 1 ? new IOException("ambiguous write") : null };
        var result = await new BlacksharkProtocol(fixture, fixture.Clock).ReadBatteryAsync(Encoding.UTF8.GetBytes("pa"), []);
        Assert.Equal("nowake", result.State); Assert.Equal(2, fixture.Closes); Assert.Equal(8, fixture.Writes.Count(frame => frame[11] == 1)); Assert.Equal(2, fixture.Writes.Count(frame => frame[11] == 0));
        var closeIndexes = fixture.Steps.Select((step, index) => (step, index)).Where(item => item.step.Operation == HidReplayOperation.Close);
        Assert.All(closeIndexes, item => { var off = fixture.Steps[item.index - 1]; Assert.Equal(HidReplayOperation.Write, off.Operation); Assert.Equal(BlacksharkProtocol.FrameRemote(false), off.Request); });
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PaCancellationLeavesRemoteModeExactlyOnceAndCloses(bool duringQuery, bool offFails)
    {
        var fixture = new Fixture { Pa = true }; using var cancellation = new CancellationTokenSource();
        int waits = 0; fixture.Clock.OnDelay = _ => { if (++waits == (duringQuery ? 2 : 1)) cancellation.Cancel(); };
        if (offFails) fixture.WriteFailure = frame => frame[10] == 0xe1 && frame[11] == 0 ? new IOException("off rejected") : null;
        var protocol = new BlacksharkProtocol(fixture, fixture.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => protocol.ReadBatteryAsync(Encoding.UTF8.GetBytes("pa"), [], cancellation.Token));
        Assert.Equal(1, fixture.Closes); Assert.Single(fixture.Writes, frame => frame[10] == 0xe1 && frame[11] == 0);
        Assert.DoesNotContain(fixture.Writes, frame => frame[10] == 0x21);
    }
    [Fact]
    public void PaParserAcceptsBothReportIdLayoutsAndRequiresEchoAckAndPayload()
    {
        var frame = new byte[64]; frame[0] = 2; frame[12] = 0x21; frame[13] = 1; frame[14] = 0; frame[15] = 77;
        Assert.Equal(new byte[] { 77 }, BlacksharkProtocol.ParseReply(frame, 0x21)); Assert.Equal(new byte[] { 77 }, BlacksharkProtocol.ParseReply(frame.AsSpan(1), 0x21));
        Assert.Null(BlacksharkProtocol.ParseReply(frame.AsSpan(0, 15), 0x21)); Assert.Null(BlacksharkProtocol.ParseReply(frame, 0x2a)); frame[13] = 2; Assert.Null(BlacksharkProtocol.ParseReply(frame, 0x21));
    }
    [Fact]
    public async Task PaFeatureAndOutputChannelsStayDistinctAcross2020AndV3()
    {
        var fixture = new Fixture { Features = new([OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e c0 50")]), Entries = [Entry(0x0528, "receiver", page: 0xff00, usage: 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Equal(80, (await provider.PollAsync()).Single().Level); Assert.Empty(fixture.Writes);
        Assert.Equal(Blackshark2020Protocol.Request(), fixture.Steps.Single(step => step.Operation == HidReplayOperation.SendFeatureReport).Request);
        Assert.Equal(1, fixture.Closes);
    }
    [Fact]
    public async Task Every2020UnknownPowerStateKeepsFreshLevelAndUnknownCharging()
    {
        var fixture = new Fixture(); var protocol = new Blackshark2020Protocol(fixture, fixture.Clock);
        foreach (byte state in Enumerable.Range(0, 256).Select(value => (byte)value).Where(state => state is not (1 or 2 or 3 or 6 or 9)))
        foreach (byte raw in new byte[] { 0, 10, 80, 100, 101, 255 })
        {
            var frame = OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e c0 50"); frame[11] = state; frame[14] = raw; fixture.Features.Enqueue(frame);
            var result = await protocol.ReadBatteryAsync([1], []); Assert.Equal("ok", result.State); Assert.Equal(raw <= 100 ? (int?)raw : null, result.Level); Assert.Null(result.Charging);
        }
        Assert.Equal(1506, fixture.Opens); Assert.Equal(fixture.Opens, fixture.Closes);
    }
    [Fact]
    public async Task Captured2020LifecyclePreservesUnknownApproxAndNeverCachesStalePayload()
    {
        var fixture = new Fixture { Entries = [Entry(0x0528, "receiver", page: 0xff00, usage: 1)] };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        foreach (var (hex, level, charging) in new (string, int?, bool)[]
        {
            ("ff 0f 05 fe 12 04 1f 08 05 05 03 09 10 80 50", null, true),
            ("ff 0f 05 fe 12 04 1f 08 05 06 05 06 10 88 64", 100, false),
            ("ff 0f 05 fe 12 04 1f 08 05 03 05 01 10 38 64", 100, false)
        })
        {
            fixture.Features.Enqueue(OldFrame(hex)); var status = (await provider.PollAsync()).Single(); Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging);
            Assert.Equal(level is null ? "battery level unknown, charging" : "", status.Approx);
        }
        fixture.Features.Enqueue(OldFrame("ff 01 00 fe 12 04 1f 08 05 05 03 09 10 88 50")); Assert.Empty(await provider.PollAsync());
        var unknown = OldFrame("ff 0f 05 fe 12 04 1f 08 05 03 05 44 0e c0 50"); fixture.Features.Enqueue(unknown);
        var recovered = (await provider.PollAsync()).Single(); Assert.Equal(80, recovered.Level); Assert.Equal("80%, charging state unknown", recovered.Approx);
        Assert.False(recovered.ChargingKnown); // e83f41d7: charging_known is "the charging state came back".
        Assert.Equal(fixture.Opens, fixture.Closes);
    }
    [Fact]
    public async Task Invalid2020RepliesRetryWithinHalfSecondAndCloseOnErrorsOrCancel()
    {
        var fixture = new Fixture { Features = new([new byte[64]]) }; var protocol = new Blackshark2020Protocol(fixture, fixture.Clock);
        Assert.Equal("fail", (await protocol.ReadBatteryAsync([1], [])).State); Assert.Equal(5, fixture.Steps.Count(step => step.Operation == HidReplayOperation.GetFeatureReport)); Assert.Equal(1, fixture.Closes);
        fixture.FeatureFailure = _ => new IOException("disconnected"); Assert.Equal("fail", (await protocol.ReadBatteryAsync([1], [])).State); Assert.Equal(2, fixture.Closes);
        fixture.FeatureFailure = null; using var cancellation = new CancellationTokenSource(); fixture.Clock.OnDelay = _ => cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => protocol.ReadBatteryAsync([1], [], cancellation.Token)); Assert.Equal(3, fixture.Closes);
    }
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(63)]
    [InlineData(65)]
    public async Task NonExact2020FeatureWriteFailsBeforeAnyRead(int count)
    {
        var fixture = new Fixture { Features = new([new byte[64]]), FeatureResult = count };
        Assert.Equal("fail", (await new Blackshark2020Protocol(fixture, fixture.Clock).ReadBatteryAsync([1], [])).State);
        Assert.DoesNotContain(fixture.Steps, step => step.Operation == HidReplayOperation.GetFeatureReport); Assert.Equal(1, fixture.Closes);
    }
    [Fact]
    public async Task V3PersistentSessionNeverQueriesDuringFiftyFastPollsAndDisposes()
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries() }; var provider = new RazerProvider(fixture, fixture.Clock);
        Assert.Equal(97, (await provider.PollAsync()).Single().Level);
        for (int i = 0; i < 50; i++) { fixture.Clock.Now += 2; Assert.Equal(97, (await provider.PollAsync()).Single().Level); }
        Assert.Equal(1, fixture.Opens); Assert.Equal(0, fixture.Closes); Assert.Equal(1, fixture.Writes.Count(frame => frame[10] == 0x21));
        provider.Dispose(); provider.Dispose(); Assert.Equal(1, fixture.Closes);
    }
    [Fact]
    public async Task V3RefreshUsesOnlyTwoQueriesAndFreshPushPostponesDeadline()
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries() }; using var provider = new RazerProvider(fixture, fixture.Clock);
        await provider.PollAsync(); fixture.Clock.Now += 299; fixture.Inbox.Enqueue(V3Frame(0x21, 2, 96));
        Assert.Equal(96, (await provider.PollAsync()).Single().Level); fixture.Clock.Now += 299; Assert.Equal(96, (await provider.PollAsync()).Single().Level);
        Assert.Equal(4, fixture.Writes.Count); fixture.Clock.Now += 2; fixture.Writes.Clear();
        Assert.Equal(97, (await provider.PollAsync()).Single().Level); Assert.Equal(new byte[] { 0x2a, 0x21 }, fixture.Writes.Select(frame => frame[10])); Assert.All(fixture.Writes, frame => Assert.Equal(0x80, frame[9]));
    }
    [Fact]
    public async Task V3LinkUpInvalidatesOldStateSettlesAndWakesAgain()
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries() }; using var provider = new RazerProvider(fixture, fixture.Clock);
        await provider.PollAsync(); fixture.Inbox.Enqueue(V3Frame(0x2a, 2, 1)); Assert.True((await provider.PollAsync()).Single().Charging);
        fixture.Writes.Clear(); fixture.V3Battery = V3Frame(0x21, 1, 80); fixture.Inbox.Enqueue(Captured("02 02 60 00 00 00 06 00 00 00 20 02 02 01", 0x47));
        double before = fixture.Clock.Now; var status = (await provider.PollAsync()).Single(); Assert.Equal(80, status.Level); Assert.False(status.Charging);
        Assert.True(fixture.Clock.Now - before >= .6); Assert.Equal(new byte[] { 2, 0x2a, 0x2a, 0x21 }, fixture.Writes.Select(frame => frame[10]));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task V3SilentOrNotReadyHeadsetUsesThreeAttemptsThen300SecondQuietPeriod(bool notReady)
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries(), V3Battery = notReady ? V3Frame(0x21, 1, 255) : null };
        using var provider = new RazerProvider(fixture, fixture.Clock);
        for (int i = 0; i < 10; i++) { Assert.Empty(await provider.PollAsync()); fixture.Clock.Now += 2; }
        Assert.Equal(3, fixture.Writes.Count(frame => frame[10] == 0x21));
        fixture.V3Battery = V3Frame(0x21, 1, 100); fixture.Inbox.Enqueue(V3Frame(0x20, 2, 1)); Assert.Equal(100, (await provider.PollAsync()).Single().Level);
    }
    [Fact]
    public async Task V3RefreshFailureDropsDisplayedReadingAndRecoversAfterLinkPush()
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries() }; using var provider = new RazerProvider(fixture, fixture.Clock);
        await provider.PollAsync(); fixture.V3Battery = null; fixture.Clock.Now += 300; Assert.Empty(await provider.PollAsync());
        fixture.V3Battery = V3Frame(0x21, 1, 0); fixture.Inbox.Enqueue(V3Frame(0x20, 2, 1)); Assert.Equal(0, (await provider.PollAsync()).Single().Level);
    }
    [Fact]
    public async Task V3DeadReadUnplugAndPathChangeCloseExactPersistentHandle()
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries() }; using var provider = new RazerProvider(fixture, fixture.Clock);
        await provider.PollAsync(); fixture.FailRead = true; Assert.Empty(await provider.PollAsync()); Assert.Equal(1, fixture.Closes);
        fixture.FailRead = false; Assert.Single(await provider.PollAsync()); Assert.Equal(2, fixture.Opens);
        fixture.Entries = V3Entries().Select(info => info with { Path = [..info.Path, 0x32] }).ToArray(); Assert.Single(await provider.PollAsync()); Assert.Equal(2, fixture.Closes); Assert.Equal(3, fixture.Opens);
        fixture.Entries = []; Assert.Empty(await provider.PollAsync()); Assert.Equal(3, fixture.Closes);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task V3CancellationDuringReadOrAlreadyCancelledPollClosesRetainedHandle(bool bufferedPush)
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries() }; using var provider = new RazerProvider(fixture, fixture.Clock);
        await provider.PollAsync(); using var first = new CancellationTokenSource(); first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(first.Token)); Assert.Equal(1, fixture.Closes);
        await provider.PollAsync(); using var second = new CancellationTokenSource(); fixture.OnRead = () => second.Cancel(); if (bufferedPush) fixture.Inbox.Enqueue(V3Frame(0x21, 2, 90));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(second.Token)); Assert.Equal(2, fixture.Closes);
    }
    [Theory]
    [InlineData(0x0577, "Razer BlackShark V3 Pro", "razer:0577:")]
    [InlineData(0x0a55, "Razer BlackShark V3 Pro Xbox", "razer:0a55:")]
    [InlineData(0x0a4e, "Razer BlackShark V3 Pro Xbox", "razer:0a55:")]
    public async Task V3ProUsesSameExchangeAndMissingCollectionOpensNothing(ushort pid, string name, string key)
    {
        var fixture = new Fixture { V3 = true, Entries = V3Entries(pid) }; using var provider = new RazerProvider(fixture, fixture.Clock);
        var status = (await provider.PollAsync()).Single(); Assert.Equal(name, status.Name); Assert.Equal(key, status.Key);
        fixture.Entries = fixture.Entries.Where(info => info.UsagePage != 0xff14).ToArray(); Assert.Empty(await provider.PollAsync()); Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes);
        Assert.Contains("  no ff14:0001 collection among 3", provider.Diagnostics);
    }
    [Fact]
    public async Task V3ProXboxOnBothConnectionsIsOneHeadsetReadOnTheCable()
    {
        var receiver = V3Entries(0x0a55); var cable = V3Entries(0x0a4e).Select(info => info with { Path = [..info.Path, 0x32] }).ToArray();
        var fixture = new Fixture { V3 = true, Entries = receiver }; using var provider = new RazerProvider(fixture, fixture.Clock);
        string OpenedPath() => Encoding.UTF8.GetString(fixture.Steps.Last(step => step.Operation == HidReplayOperation.OpenPath).Request!);
        Assert.Equal("razer:0a55:", Assert.Single(await provider.PollAsync()).Key);
        fixture.Entries = [..receiver, ..cable]; Assert.Equal("razer:0a55:", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal(Encoding.UTF8.GetString(cable[3].Path), OpenedPath()); Assert.Equal(1, fixture.Closes);
        fixture.Entries = receiver; Assert.Equal("razer:0a55:", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal(Encoding.UTF8.GetString(receiver[3].Path), OpenedPath()); Assert.Equal(3, fixture.Opens);
    }
}
