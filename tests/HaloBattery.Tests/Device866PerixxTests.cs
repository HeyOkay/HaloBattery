using System.Collections.Concurrent;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #866: Perixx PERIBOARD-835 II on its 2.4 GHz receiver 04F2:2219 ("Perixx PB-735"). The layout is the reporter's
// Diagnostics (receiver if0 0001:0006 x2, if1 0001:0002 / FF00:0001 / 000C:0001 / 0001:0080 / FF01:0001, if2
// FF05:0001; the keyboard's own Bluetooth id 04F2:2217 next to it). The reports are the reporter's USB capture
// (issue comment 8095078927): 07 37 (55 %) four times within ~20 ms after switching the keyboard on, later 07 36
// (54 %) once, on interface 1 FF01:0001. The reader only listens; these tests drive a real background read thread
// through a fake device whose reads block until a report is pushed or the read times out.
public sealed class Device866PerixxTests : IDisposable
{
    private const ushort Chicony = 0x04F2, Receiver = 0x2219, Bluetooth = 0x2217, Cable = 0x2218;
    private const string Push = "2219-if1-ff01-0001";
    private const double Start = 1798365600;   // 2026-12-27T10:00:00Z
    private readonly string folder = Path.Combine(Path.GetTempPath(), "halo-866-" + Guid.NewGuid().ToString("N"));
    private readonly ReceiverClock clock = new() { Now = Start };
    private double mono = 100;
    private readonly List<PerixxProvider> providers = [];

    public Device866PerixxTests() => Directory.CreateDirectory(folder);
    public void Dispose()
    {
        foreach (var provider in providers) provider.Dispose();
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Saved => Path.Combine(folder, "perixx-last-level.json");

    private static HidDeviceInfo Entry(string path, ushort pid, ushort page, ushort usage, int iface, string? product = "Perixx PB-735") =>
        new(System.Text.Encoding.ASCII.GetBytes(path), Chicony, pid, null, 0, "Chicony", product, page, usage, iface);

    private static HidDeviceInfo[] ReporterLayout() =>
    [
        Entry("2217-ff07-0210", Bluetooth, 0xFF07, 0x0210, -1, "PB-835"),
        Entry("2217-ff0b-0101", Bluetooth, 0xFF0B, 0x0101, -1, "PB-835"),
        Entry("2219-if0-0001-0006-a", Receiver, 0x0001, 0x0006, 0),
        Entry("2219-if0-0001-0006-b", Receiver, 0x0001, 0x0006, 0),
        Entry("2219-if1-0001-0002", Receiver, 0x0001, 0x0002, 1),
        Entry("2219-if1-ff00-0001", Receiver, 0xFF00, 0x0001, 1),
        Entry("2219-if1-000c-0001", Receiver, 0x000C, 0x0001, 1),
        Entry("2219-if1-0001-0080", Receiver, 0x0001, 0x0080, 1),
        Entry(Push, Receiver, 0xFF01, 0x0001, 1),
        Entry("2219-if2-ff05-0001", Receiver, 0xFF05, 0x0001, 2),
    ];

    private PerixxProvider Create(LiveTransport hid, bool persist = true, TimeSpan? watchInterval = null)
    {
        var provider = new PerixxProvider(hid, clock, persist ? folder : null, () => mono, watchInterval);
        providers.Add(provider);
        return provider;
    }

    private static async Task Until(Func<bool> condition, double seconds = 3)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
    }

    private static int Lines(PerixxProvider provider, string text) => provider.Diagnostics.Count(line => line == text);

    private static async Task PushAndWait(PerixxProvider provider, LiveDevice device, byte[] report, string line)
    {
        int before = Lines(provider, line);
        device.Push(report);
        await Until(() => Lines(provider, line) > before);
    }

    private static (string Key, string Name, int? Level, bool Online, bool ChargingKnown, string Kind, string Via, string Approx) Shape(DeviceStatus s) =>
        (s.Key, s.Name, s.Level, s.Online, s.ChargingKnown, s.Kind, s.Via, s.Approx);

    private static (int? Level, bool Online) Live(DeviceStatus s) => (s.Level, s.Online);

    // --- the report and the collection ---

    [Fact]
    public void Report07CarriesTheLevelInByte1From0To100()
    {
        Assert.Equal(55, PerixxProvider.ParseLevel([0x07, 0x37]));
        Assert.Equal(54, PerixxProvider.ParseLevel([0x07, 0x36]));
        Assert.Equal(55, PerixxProvider.ParseLevel([0x07, 0x37, 0x00, 0x00]));
        Assert.Equal(0, PerixxProvider.ParseLevel([0x07, 0x00]));
        Assert.Equal(100, PerixxProvider.ParseLevel([0x07, 0x64]));
        Assert.Null(PerixxProvider.ParseLevel([0x07, 0x65]));
        Assert.Null(PerixxProvider.ParseLevel([0x07, 0xFF]));
        Assert.Null(PerixxProvider.ParseLevel([0x07]));
        Assert.Null(PerixxProvider.ParseLevel([0x08, 0x37]));
        Assert.Null(PerixxProvider.ParseLevel([0x00, 0x37]));
        Assert.Null(PerixxProvider.ParseLevel([]));
    }

    [Fact]
    public void OnlyThePerixxReceiversInterface1Ff01Collection0001IsTheListeningCollection()
    {
        var right = Entry(Push, Receiver, 0xFF01, 0x0001, 1);
        Assert.True(PerixxProvider.IsPushCollection(right));
        Assert.True(PerixxProvider.IsPushCollection(right with { Product = "PERIXX PB-735" }));
        Assert.False(PerixxProvider.IsPushCollection(right with { VendorId = 0x1234 }));
        Assert.False(PerixxProvider.IsPushCollection(right with { ProductId = Cable }));
        Assert.False(PerixxProvider.IsPushCollection(right with { InterfaceNumber = 2 }));
        Assert.False(PerixxProvider.IsPushCollection(right with { UsagePage = 0xFF00 }));
        Assert.False(PerixxProvider.IsPushCollection(right with { Usage = 0x0002 }));
        Assert.False(PerixxProvider.IsPushCollection(right with { Product = "Chicony 2.4G Receiver" }));
        Assert.False(PerixxProvider.IsPushCollection(right with { Product = null }));
    }

    // --- passive: what is opened and that nothing is ever sent ---

    [Fact]
    public async Task OnTheReportersLayoutOnlyInterface1Ff01IsOpenedAndNothingIsEverSent()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        for (int poll = 0; poll < 12; poll++)
        {
            await provider.PollAsync();
            if (poll == 3) await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
            if (poll == 8) await PushAndWait(provider, hid.Handle(Push), [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        }
        Assert.Equal(new[] { Push }, hid.Opened.ToArray());
        var device = hid.Handle(Push);
        Assert.Equal((0, 0, 0), (device.Writes, device.FeatureSends, device.FeatureGets));
        Assert.True(device.Reads > 0);
        Assert.Contains("[perixx] listening on interface 1 FF01:0001 (read only, nothing is sent)", provider.Diagnostics);
        Assert.Equal(("perixx:2219", "Perixx PERIBOARD keyboard", (int?)54, true, false, "keyboard", "2.4 GHz receiver", ""),
            Shape(Assert.Single(await provider.PollAsync())));
    }

    [Theory]
    [InlineData("usage", 0x2219, 0xFF01, 0x0002, 1, "Perixx PB-735")]
    [InlineData("page", 0x2219, 0xFF00, 0x0001, 1, "Perixx PB-735")]
    [InlineData("interface", 0x2219, 0xFF01, 0x0001, 2, "Perixx PB-735")]
    [InlineData("product", 0x2219, 0xFF01, 0x0001, 1, "Chicony 2.4G Receiver")]
    [InlineData("cable id", 0x2218, 0xFF01, 0x0001, 1, "Perixx PB-835")]
    [InlineData("another receiver id", 0x2220, 0xFF01, 0x0001, 1, "Perixx PB-735")]
    public async Task ANearMissListedFirstIsNeverOpened(string why, int pid, int page, int usage, int iface, string product)
    {
        var hid = new LiveTransport([Entry("near-miss", (ushort)pid, (ushort)page, (ushort)usage, iface, product), .. ReporterLayout()]);
        var provider = Create(hid);
        await provider.PollAsync();
        await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        Assert.True(new[] { Push }.SequenceEqual(hid.Opened), why);
    }

    [Fact]
    public async Task OtherReceiversOnChiconysVendorIdAreNeverOpened()
    {
        var hid = new LiveTransport(
        [
            Entry("2218-if1-ff01-0001", Cable, 0xFF01, 0x0001, 1, "Perixx PB-835"),
            Entry("1234-if1-ff01-0001", 0x1234, 0xFF01, 0x0001, 1, "Chicony Receiver"),
            Entry("2219-if2-ff01-0001", Receiver, 0xFF01, 0x0001, 2),
        ]);
        var provider = Create(hid);
        for (int poll = 0; poll < 3; poll++) Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AReceiverWithoutTheListeningCollectionSaysSoAndOpensNothing()
    {
        var hid = new LiveTransport(ReporterLayout().Where(d => d.UsagePage != 0xFF01).ToArray());
        var provider = Create(hid);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
        Assert.Contains("[perixx] receiver 04F2:2219 found, but no Perixx interface 1 FF01:0001 collection; nothing opened", provider.Diagnostics);
    }

    // --- what a push does ---

    [Fact]
    public async Task FourPushesOf55ShowFiftyFiveAndALater54ReplacesIt()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        Assert.Empty(await provider.PollAsync());
        var device = hid.Handle(Push);
        for (int i = 0; i < 4; i++) device.Push([0x07, 0x37]);
        await Until(() => Lines(provider, "[perixx] push 07 37 -> 55%") == 4);
        Assert.Equal(4, Lines(provider, "[perixx] push 07 37 -> 55%"));
        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal(("perixx:2219", "Perixx PERIBOARD keyboard", (int?)55, true, false, "keyboard", "2.4 GHz receiver", ""), Shape(live));
        Assert.False(live.Charging);

        await PushAndWait(provider, device, [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        Assert.Equal(54, Assert.Single(await provider.PollAsync()).Level);
    }

    [Fact]
    public async Task OutOfRangeShortAndOtherReportsAreIgnoredAndTheFirstFewAreLogged()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        var device = hid.Handle(Push);
        await PushAndWait(provider, device, [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        device.Push([0x07, 0x65]);
        device.Push([0x07]);
        device.Push([0x03, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09]);
        device.Push([0x07, 0x65]);   // the same frame again: logged once
        device.Push([0x01, 0x00]);
        device.Push([0x02, 0x00]);   // a fifth distinct frame: not logged any more
        await PushAndWait(provider, device, [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)54, true), (status.Level, status.Online));
        Assert.Equal(1, Lines(provider, "[perixx] ignored report 07 65 (2 bytes)"));
        Assert.Contains("[perixx] ignored report 07 (1 byte)", provider.Diagnostics);
        Assert.Contains("[perixx] ignored report 03 01 02 03 04 05 06 07 (10 bytes)", provider.Diagnostics);
        Assert.Contains("[perixx] ignored report 01 00 (2 bytes)", provider.Diagnostics);
        Assert.DoesNotContain("[perixx] ignored report 02 00 (2 bytes)", provider.Diagnostics);
    }

    [Fact]
    public async Task OnlyIgnoredReportsLeaveNoIcon()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid, persist: false);
        await provider.PollAsync();
        var device = hid.Handle(Push);
        device.Push([0x07, 0x65]); device.Push([0x07]);
        await PushAndWait(provider, device, [0x08, 0x37], "[perixx] ignored report 08 37 (2 bytes)");
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task APushBetweenTwoPollsIsShownAtTheNextPoll()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        Assert.Empty(await provider.PollAsync());
        var device = hid.Handle(Push);
        // Several read timeouts go by with no poll: the handle stays open and is read the whole time.
        await Until(() => device.Reads >= 4);
        await Task.Delay(400);
        await PushAndWait(provider, device, [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(((int?)55, true), Live(Assert.Single(await provider.PollAsync())));
        Assert.Single(hid.Opened);
    }

    // --- before any push, and the saved level ---

    [Fact]
    public async Task BeforeAnyPushWithNoSavedLevelThereIsNoIcon()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[perixx] saved level: none", provider.Diagnostics);
        Assert.Contains("[perixx] no report yet and no saved level: no icon until the keyboard reports (switch it off and on)", provider.Diagnostics);
        Assert.False(File.Exists(Saved));
    }

    [Fact]
    public async Task ASavedLevelIsShownGreyedUntilAPushMakesItLive()
    {
        File.WriteAllText(Saved, "{\"level\":48,\"utc\":\"2026-12-26T14:15:03Z\"}");
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        var greyed = Assert.Single(await provider.PollAsync());
        Assert.Equal(("perixx:2219", "Perixx PERIBOARD keyboard", (int?)48, false, false, "keyboard", "2.4 GHz receiver", ""), Shape(greyed));
        Assert.Contains("[perixx] saved level 48% from 2026-12-26T14:15:03Z", provider.Diagnostics);
        Assert.Contains("[perixx] no report yet; showing the saved 48% greyed until the keyboard reports (switch it off and on)", provider.Diagnostics);

        await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)55, true), (live.Level, live.Online));
    }

    [Fact]
    public async Task APushIsSavedOnceRepeatsOfTheSameLevelAreNotWrittenAndAChangeIs()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        var device = hid.Handle(Push);
        for (int i = 0; i < 4; i++) device.Push([0x07, 0x37]);
        await Until(() => Lines(provider, "[perixx] push 07 37 -> 55%") == 4);
        await provider.PollAsync();
        Assert.Equal("{\"level\":55,\"utc\":\"2026-12-27T10:00:00Z\"}", File.ReadAllText(Saved));
        Assert.Equal(1, provider.Diagnostics.Count(l => l.StartsWith("[perixx] saved level 55% at ", StringComparison.Ordinal)));

        clock.Now += 600;
        await PushAndWait(provider, device, [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        await provider.PollAsync();
        Assert.Equal("{\"level\":55,\"utc\":\"2026-12-27T10:00:00Z\"}", File.ReadAllText(Saved));
        Assert.Equal(1, provider.Diagnostics.Count(l => l.StartsWith("[perixx] saved level 55% at ", StringComparison.Ordinal)));

        clock.Now += 600;
        await PushAndWait(provider, device, [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        await provider.PollAsync();
        Assert.Equal("{\"level\":54,\"utc\":\"2026-12-27T10:20:00Z\"}", File.ReadAllText(Saved));
        Assert.Contains("[perixx] saved level 54% at 2026-12-27T10:20:00Z", provider.Diagnostics);
        Assert.False(File.Exists(Saved + ".tmp"));
    }

    [Fact]
    public async Task APushOfTheLevelAlreadySavedFromAnEarlierRunIsNotWrittenAgain()
    {
        File.WriteAllText(Saved, "{\"level\":55,\"utc\":\"2026-12-26T14:15:03Z\"}");
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(((int?)55, true), Live(Assert.Single(await provider.PollAsync())));
        Assert.Equal("{\"level\":55,\"utc\":\"2026-12-26T14:15:03Z\"}", File.ReadAllText(Saved));
    }

    [Fact]
    public async Task ARestartShowsTheLastLevelGreyedFromTheSameFolder()
    {
        var hid = new LiveTransport(ReporterLayout());
        var first = Create(hid);
        await first.PollAsync();
        await PushAndWait(first, hid.Handle(Push), [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        await first.PollAsync();
        first.Dispose();

        clock.Now += 3600;
        var restarted = new LiveTransport(ReporterLayout());
        var second = Create(restarted);
        var greyed = Assert.Single(await second.PollAsync());
        Assert.Equal(("perixx:2219", "Perixx PERIBOARD keyboard", (int?)54, false, false, "keyboard", "2.4 GHz receiver", ""), Shape(greyed));
        Assert.Contains("[perixx] saved level 54% from 2026-12-27T10:00:00Z", second.Diagnostics);
    }

    [Fact]
    public async Task TheSavedFileIsReadOncePerStart()
    {
        File.WriteAllText(Saved, "{\"level\":48,\"utc\":\"2026-12-26T14:15:03Z\"}");
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        Assert.Equal(48, Assert.Single(await provider.PollAsync()).Level);
        File.WriteAllText(Saved, "{\"level\":12,\"utc\":\"2026-12-26T15:00:00Z\"}");
        Assert.Equal(48, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(1, provider.Diagnostics.Count(l => l.StartsWith("[perixx] saved level ", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"level\":101,\"utc\":\"2026-12-26T14:15:03Z\"}")]
    [InlineData("{\"level\":-1,\"utc\":\"2026-12-26T14:15:03Z\"}")]
    [InlineData("{\"level\":\"55\",\"utc\":\"2026-12-26T14:15:03Z\"}")]
    [InlineData("{\"level\":55.5,\"utc\":\"2026-12-26T14:15:03Z\"}")]
    [InlineData("{\"level\":55}")]
    [InlineData("{\"level\":55,\"utc\":\"yesterday\"}")]
    [InlineData("[55]")]
    [InlineData("")]
    public async Task ACorruptSavedFileGivesNoLevelAndNoCrash(string content)
    {
        File.WriteAllText(Saved, content);
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains(provider.Diagnostics, l => l.StartsWith("[perixx] saved level: unreadable", StringComparison.Ordinal));
        await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal("{\"level\":55,\"utc\":\"2026-12-27T10:00:00Z\"}", File.ReadAllText(Saved));
    }

    [Fact]
    public async Task AnOversizedSavedFileIsNotRead()
    {
        File.WriteAllText(Saved, "{\"level\":55,\"utc\":\"2026-12-26T14:15:03Z\"" + new string(' ', 5000) + "}");
        var provider = Create(new LiveTransport(ReporterLayout()));
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[perixx] saved level: unreadable (too large)", provider.Diagnostics);
    }

    [Fact]
    public async Task TheSaveGoesThroughATemporaryFileSoAFailedWriteLeavesTheOldOne()
    {
        File.WriteAllText(Saved, "{\"level\":48,\"utc\":\"2026-12-26T14:15:03Z\"}");
        Directory.CreateDirectory(Saved + ".tmp");   // the temporary file can't be created
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(((int?)55, true), Live(Assert.Single(await provider.PollAsync())));
        Assert.Equal("{\"level\":48,\"utc\":\"2026-12-26T14:15:03Z\"}", File.ReadAllText(Saved));
        Assert.Contains(provider.Diagnostics, l => l.StartsWith("[perixx] saving the level failed: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutADataFolderTheLevelIsKeptInMemoryOnly()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid, persist: false);
        await provider.PollAsync();
        await PushAndWait(provider, hid.Handle(Push), [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        Assert.Contains("[perixx] saved level: not kept (no data folder)", provider.Diagnostics);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }

    // --- unplug, replug, errors, turning off ---

    [Fact]
    public async Task UnplugClosesTheListenerAndDropsTheIconAndReplugReopensIt()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        var first = hid.Handle(Push);
        await PushAndWait(provider, first, [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);

        hid.SetDevices([]);
        Assert.Empty(await provider.PollAsync());
        await Until(() => first.Closed);
        Assert.True(first.Closed);
        Assert.Contains("[perixx] listener closed (receiver unplugged)", provider.Diagnostics);
        Assert.Equal("{\"level\":55,\"utc\":\"2026-12-27T10:00:00Z\"}", File.ReadAllText(Saved));

        hid.SetDevices(ReporterLayout());
        var back = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)55, false), (back.Level, back.Online));
        Assert.Equal(new[] { Push, Push }, hid.Opened.ToArray());
        Assert.Contains("[perixx] listening again on interface 1 FF01:0001 (read only, nothing is sent)", provider.Diagnostics);
        var second = hid.Handle(Push);
        Assert.NotSame(first, second);
        await PushAndWait(provider, second, [0x07, 0x36], "[perixx] push 07 36 -> 54%");
        Assert.Equal(((int?)54, true), Live(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task AReadErrorClosesTheHandleAndItIsReopenedAfterAPauseWithoutSpinning()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        var first = hid.Handle(Push);
        await PushAndWait(provider, first, [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        first.Fail("The device is not connected.");
        await Until(() => first.Closed);
        await Until(() => provider.Diagnostics.Contains("[perixx] read error: The device is not connected.; listener closed"));
        Assert.Contains("[perixx] read error: The device is not connected.; listener closed", provider.Diagnostics);

        // The level stays while the receiver is listed; no reopen until 5 s have passed, however often it is polled.
        for (int poll = 0; poll < 20; poll++) Assert.Equal(((int?)55, true), Live(Assert.Single(await provider.PollAsync())));
        Assert.Single(hid.Opened);
        Assert.Contains("[perixx] listener stopped; reopening in 5 s", provider.Diagnostics);
        mono += 4.9;
        await provider.PollAsync();
        Assert.Single(hid.Opened);
        mono += 0.2;
        await provider.PollAsync();
        Assert.Equal(2, hid.Opened.Count);
        Assert.Contains("[perixx] listening again on interface 1 FF01:0001 (read only, nothing is sent)", provider.Diagnostics);
    }

    [Fact]
    public async Task AFailedOpenIsRetriedAfterAGrowingPause()
    {
        var hid = new LiveTransport(ReporterLayout());
        hid.FailOpen.Add(Push);
        var provider = Create(hid);
        for (int poll = 0; poll < 10; poll++) await provider.PollAsync();
        Assert.Single(hid.Opened);
        Assert.Contains("[perixx] open interface 1 FF01:0001: access denied; retrying in 5 s", provider.Diagnostics);
        mono += 5;
        await provider.PollAsync();
        Assert.Equal(2, hid.Opened.Count);
        Assert.Contains("[perixx] open interface 1 FF01:0001: access denied; retrying in 10 s", provider.Diagnostics);
        mono += 9;
        await provider.PollAsync();
        Assert.Equal(2, hid.Opened.Count);
        hid.FailOpen.Clear();
        mono += 1;
        await provider.PollAsync();
        Assert.Equal(3, hid.Opened.Count);
        Assert.Contains("[perixx] listening on interface 1 FF01:0001 (read only, nothing is sent)", provider.Diagnostics);
    }

    [Fact]
    public async Task TurningTheReaderOffClosesTheHandleAndForgetsTheLiveLevel()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        var device = hid.Handle(Push);
        await PushAndWait(provider, device, [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        Assert.True(provider.ForgetsReadings);

        provider.ForgetReadings();
        await Until(() => device.Closed);
        Assert.True(device.Closed);
        Assert.Contains("[perixx] listener closed (the reader was turned off or the PC is going to sleep)", provider.Diagnostics);
        // Back on: the saved level, greyed, until the keyboard reports again.
        var greyed = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)55, false), (greyed.Level, greyed.Online));
        Assert.Equal(2, hid.Opened.Count);
    }

    [Fact]
    public async Task DisposeClosesTheHandle()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid);
        await provider.PollAsync();
        var device = hid.Handle(Push);
        provider.Dispose();
        Assert.True(device.Closed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => provider.PollAsync());
    }

    [Fact]
    public async Task TheWatchPublishesAPushAtOnceAndClosesTheHandleWhenItsLeaseEnds()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid, watchInterval: TimeSpan.FromMinutes(1));
        var updates = new ConcurrentQueue<BackgroundDeviceUpdate>();
        using var lease = new CancellationTokenSource();
        var watch = provider.WatchAsync(updates.Enqueue, lease.Token);
        await Until(() => updates.Count == 1);
        Assert.Empty(Assert.Single(updates).Statuses);
        var device = hid.Handle(Push);

        device.Push([0x07, 0x37]);
        await Until(() => updates.Count >= 2);
        var update = updates.Last();
        Assert.Equal(55, Assert.Single(update.Statuses).Level);
        Assert.Equal(new[] { "perixx:2219" }, update.FreshKeys.ToArray());

        lease.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(device.Closed);
        Assert.Contains("[perixx] listener closed (the reader stopped listening)", provider.Diagnostics);
    }

    [Fact]
    public async Task TurningTheTypeOffInSettingsClosesTheHandleThroughTheCoordinator()
    {
        var hid = new LiveTransport(ReporterLayout());
        var provider = Create(hid, watchInterval: TimeSpan.FromMinutes(1));
        using var polling = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))]);
        await polling.PollOnceAsync();
        await Until(() => hid.Opened.Count == 1);
        var device = hid.Handle(Push);
        await PushAndWait(provider, device, [0x07, 0x37], "[perixx] push 07 37 -> 55%");
        await Until(() => polling.Snapshot.Statuses.Any(d => d.Key == "perixx:2219" && d.Level == 55));

        polling.SetProviderEnabled("perixx", false);
        await Until(() => device.Closed);
        Assert.True(device.Closed);
    }

    // --- production wiring ---

    [Fact]
    public void TheRegistryAdmitsThePassiveReaderWithTheDataFolderAndTouchesNoFileOnConstruction()
    {
        var hid = new LiveTransport(ReporterLayout());
        var withFolder = Assert.Single(ProviderRegistry.Create(new() { DataDirectory = folder }, hid).OfType<PerixxProvider>());
        Assert.Equal("perixx", withFolder.Name);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public void TheRegistrysReaderKeepsItsFileInTheDataFolderOrInMemoryWithoutOne()
    {
        var hid = new LiveTransport(ReporterLayout());
        var withFolder = Assert.Single(ProviderRegistry.Create(new() { DataDirectory = folder }, hid).OfType<PerixxProvider>());
        Assert.Equal(Path.Combine(folder, "perixx-last-level.json"), withFolder.SavedPath);
        Assert.Null(Assert.Single(ProviderRegistry.Create(hid: hid).OfType<PerixxProvider>()).SavedPath);
    }

    [Fact]
    public void TheUpdaterNeverTreatsTheSavedFileAsProgramFiles()
    {
        // An in-app update replaces only its own payload names and leaves unknown top-level files alone, so the
        // saved level in a portable folder survives an update.
        Assert.False(HaloBattery.Core.Updates.WindowsUpdateInstaller.IsProgramPayloadPath("perixx-last-level.json"));
        Assert.False(HaloBattery.Core.Updates.WindowsUpdateInstaller.IsProgramPayloadPath("perixx-last-level.json.tmp"));
    }

    // --- fakes ---

    /// <summary>A device whose reads block until a report is pushed or the read times out, as hidapi's do.</summary>
    internal sealed class LiveDevice : IHidDevice
    {
        private readonly BlockingCollection<object> queue = new();
        private int writes, featureSends, featureGets, reads, closed;
        public int Writes => Volatile.Read(ref writes);
        public int FeatureSends => Volatile.Read(ref featureSends);
        public int FeatureGets => Volatile.Read(ref featureGets);
        public int Reads => Volatile.Read(ref reads);
        public bool Closed => Volatile.Read(ref closed) != 0;
        public void Push(byte[] report) => queue.Add(report);
        public void Fail(string message) => queue.Add(new IOException(message));
        public int Write(ReadOnlySpan<byte> report) { Interlocked.Increment(ref writes); return report.Length; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { Interlocked.Increment(ref featureSends); return report.Length; }
        public byte[] GetFeatureReport(byte reportId, int length) { Interlocked.Increment(ref featureGets); return []; }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Interlocked.Increment(ref reads);
            if (Closed) throw new IOException("read on a closed handle");
            if (!queue.TryTake(out var item, timeoutMilliseconds)) return [];
            return item is Exception error ? throw error : (byte[])item;
        }
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Interlocked.Exchange(ref closed, 1);
    }

    internal sealed class LiveTransport(HidDeviceInfo[] devices) : IHidTransport
    {
        private readonly object gate = new();
        private HidDeviceInfo[] devices = devices;
        private readonly Dictionary<string, LiveDevice> last = new(StringComparer.Ordinal);
        public readonly ConcurrentQueue<string> Opened = new();
        public readonly HashSet<string> FailOpen = new(StringComparer.Ordinal);
        public void SetDevices(HidDeviceInfo[] value) { lock (gate) devices = value; }
        public LiveDevice Handle(string path) { lock (gate) return last[path]; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            lock (gate) return devices.Where(d => (vendorId == 0 || d.VendorId == vendorId) && (productId == 0 || d.ProductId == productId)).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string text = System.Text.Encoding.ASCII.GetString(path);
            Opened.Enqueue(text);
            lock (gate)
            {
                if (FailOpen.Contains(text)) throw new IOException("access denied");
                return last[text] = new LiveDevice();
            }
        }
    }
}
