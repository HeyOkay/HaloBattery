using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// #730: Sony INZONE Mouse-A on its dongle 054C:0FAF (the reporter's layout) or its cable 054C:0FAE,
// read with the two gets of HAK5t0n/inzone-mac (MIT, af57dd0) on the vendor collection FF90:FF00.
public sealed class SonyInzoneMouseTests
{
    // A mouse that answers each get like the INZONE firmware: A0 <index> 00 01 <value>, after any
    // reports queued before it.
    private sealed class Mouse : IHidDevice
    {
        public int? Grade { get; set; } = 2;
        public int? Charge { get; set; } = 0;
        public Queue<byte[]> Before { get; } = new();
        public List<byte[]> Sent { get; } = [];
        private readonly Queue<byte[]> pending = new();
        public int Write(ReadOnlySpan<byte> report)
        {
            Sent.Add(report.ToArray());
            while (Before.TryDequeue(out var early)) pending.Enqueue(early);
            int? value = report[2] == 0x04 ? Grade : report[2] == 0x09 ? Charge : null;
            if (value is int v) pending.Enqueue(Report(0xa0, report[2], (byte)v));
            return report.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds) => pending.TryDequeue(out var r) ? r : [];
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no feature reports");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("no feature reports");
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() { }
    }

    private static byte[] Report(byte command, byte index, byte value) { var r = new byte[64]; r[0] = command; r[1] = index; r[3] = 1; r[4] = value; return r; }

    private sealed class Transport : IHidTransport
    {
        public BhPortClock Clock { get; } = new();
        public List<HidDeviceInfo> Infos { get; } = [];
        public Dictionary<string, Mouse> Devices { get; } = [];
        public List<string> Opened { get; } = [];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Infos.Where(d => d.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.Latin1.GetString(path); Opened.Add(key);
            return Devices.TryGetValue(key, out var d) ? d : throw new IOException("gone");
        }
        public void Add(ushort pid, string prefix, Mouse? vendor)
        {
            // The reporter's layouts (#730 diagnostics): the dongle's vendor collection is FF90:FF00,
            // the cable's FF00:0001, both on interface 2.
            var own = pid == 0x0fae ? (Page: (ushort)0xff00, Usage: (ushort)0x0001) : (Page: (ushort)0xff90, Usage: (ushort)0xff00);
            foreach (var (iface, page, usage) in new (int, ushort, ushort)[] { (0, 0x0001, 0x0002), (1, 0x0001, 0x0006), (2, own.Page, own.Usage), (3, 0x000c, 0x0001) })
            {
                string path = $"{prefix}-if{iface}";
                Infos.Add(new HidDeviceInfo(Encoding.Latin1.GetBytes(path), 0x054c, pid, "", 0, "Sony", "INZONE Mouse-A", page, usage, iface));
                if (iface == 2 && vendor is not null) Devices[path] = vendor;
            }
        }
    }

    private static SonyInzoneMouseProvider Provider(Transport t) => new(t, t.Clock);

    [Theory]
    [InlineData(0, 15, "low")]
    [InlineData(1, 40, "medium")]
    [InlineData(2, 65, "good")]
    [InlineData(3, 90, "high")]
    public async Task TheDongleIsAskedForBatteryThenChargeOnItsVendorCollectionOnly(int grade, int percent, string name)
    {
        var t = new Transport(); var mouse = new Mouse { Grade = grade }; t.Add(0x0faf, "dongle", mouse);
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("sony:0faf", "Sony INZONE Mouse-A", (int?)percent, false, true, true, "mouse"),
            (got.Key, got.Name, got.Level, got.Charging, got.ChargingKnown, got.Online, got.Kind));
        Assert.True(got.IsCoarseReading);
        Assert.Equal($"about {percent}% ({name})", got.Approx);
        Assert.Equal(["dongle-if2"], t.Opened);
        Assert.Equal(2, mouse.Sent.Count);
        Assert.Equal(Convert.FromHexString("00A0040000"), mouse.Sent[0][..5]);
        Assert.Equal(Convert.FromHexString("00A0090000"), mouse.Sent[1][..5]);
        Assert.All(mouse.Sent, s => Assert.Equal(65, s.Length));
    }

    [Fact]
    public async Task ChargingComesFromTheChargeGet()
    {
        var t = new Transport(); t.Add(0x0faf, "dongle", new Mouse { Grade = 1, Charge = 1 });
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal((true, true), (got.Charging, got.ChargingKnown));
        Assert.Equal("about 40% (medium), charging", got.Approx);
        Assert.Equal(true, got.UiParams["charging"]);
    }

    // #730: in a non-English Halo the "moderate" and "high" steps had no "level.<name>" key, so the
    // tooltip threw and the widget showed "No devices found" (zh-TW) next to a working reading.
    public static TheoryData<string, int, int> EveryLanguageAndStep()
    {
        var data = new TheoryData<string, int, int>();
        foreach (var language in new[] { "de", "en", "es", "fr", "ja", "kk", "pl", "pt", "ru", "uk", "zh-CN", "zh-TW" })
            for (int grade = 0; grade < 4; grade++) for (int charge = 0; charge < 2; charge++) data.Add(language, grade, charge);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryLanguageAndStep))]
    public async Task EveryStepHasATooltipInEveryLanguage(string language, int grade, int charge)
    {
        var t = new Transport(); t.Add(0x0faf, "dongle", new Mouse { Grade = grade, Charge = charge });
        var got = Assert.Single(await Provider(t).PollAsync());
        var localizer = new HaloBattery.Core.Localization.Localizer();
        string text = HaloBattery.Core.Localization.Localizer.Tooltip(localizer.Describe(got, got.Name, "", language));
        string step = localizer.Translate("level." + got.UiParams["grade"], language);
        Assert.Contains(step, text, StringComparison.Ordinal);
        if (charge == 1) Assert.Contains(localizer.Translate("state.charging", language, parameters: new Dictionary<string, object?> { ["state"] = "" }).Trim(' ', ',', '，', '、'), text, StringComparison.Ordinal);
    }

    [Fact]
    public void AStepNameWithoutACatalogKeyKeepsItsWordInsteadOfThrowing()
    {
        var status = new HaloBattery.Core.Abstractions.DeviceStatus("x", "Mouse", 40, Approx: "about 40% (moderate)", UiMessage: "state.approx_grade",
            UiParams: new Dictionary<string, object?> { ["level"] = 40, ["grade"] = "moderate" });
        Assert.Contains("moderate", new HaloBattery.Core.Localization.Localizer().Describe(status, "Mouse", "", "zh-TW"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoChargeAnswerLeavesChargingUnknown()
    {
        var t = new Transport(); t.Add(0x0faf, "dongle", new Mouse { Charge = null });
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal((65, false, false), (got.Level ?? -1, got.Charging, got.ChargingKnown));
    }

    [Fact]
    public async Task OtherReportsBeforeTheAnswerAreSkippedAndNotificationsCount()
    {
        var mouse = new Mouse { Grade = null };
        mouse.Before.Enqueue(Report(0x99, 0x00, 2));        // profile notification
        mouse.Before.Enqueue(Report(0xa0, 0x05, 3));        // an answer to something else
        mouse.Before.Enqueue(Report(0x99, 0x03, 0));        // battery notification: low
        var t = new Transport(); t.Add(0x0faf, "dongle", mouse);
        var provider = Provider(t);
        var got = Assert.Single(await provider.PollAsync());
        Assert.Equal(15, got.Level);
        Assert.Equal(2, string.Join("\n", provider.Diagnostics).Split("other report skipped").Length - 1);
    }

    [Theory]
    [InlineData(4)] [InlineData(0xff)]
    public void AStepOutsideZeroToThreeIsNotAReading(byte raw) => Assert.Null(SonyInzoneMouseProvider.Parse(Report(0xa0, 0x04, raw)));

    [Fact]
    public void AReadWithTheZeroReportIdIsParsedToo() =>
        Assert.Equal(3, SonyInzoneMouseProvider.Parse([0, .. Report(0xa0, 0x04, 3)])!.Value.Grade);

    [Fact]
    public async Task TheCableIsPreferredAndItsNotChargingReplyIsShownAsNotCharging()
    {
        // PR #827 review: a mouse left on the cable after it stops charging answers A0 09 with 0. Being
        // plugged in must not override that, or it would say "charging" indefinitely.
        var t = new Transport(); var dongle = new Mouse { Grade = null }; var cable = new Mouse { Grade = 3, Charge = 0 };
        t.Add(0x0faf, "dongle", dongle); t.Add(0x0fae, "cable", cable);
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("sony:0faf", (int?)90, false, true, true, "USB"), (got.Key, got.Level, got.Charging, got.ChargingKnown, got.Online, got.Via));
        Assert.Equal("about 90% (high)", got.Approx);
        Assert.Equal(false, got.UiParams["charging"]);
        Assert.Equal(["cable-if2"], t.Opened);
    }

    [Fact]
    public async Task TheCableWithoutAChargeReplyLeavesChargingUnknown()
    {
        // PR #827 review: no A0 09 answer on the cable is not a charge state; it stays unknown.
        var t = new Transport(); var cable = new Mouse { Grade = 3, Charge = null }; t.Add(0x0fae, "cable", cable);
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("sony:0faf", (int?)90, false, false, true, "USB"), (got.Key, got.Level, got.Charging, got.ChargingKnown, got.Online, got.Via));
        Assert.Equal("about 90% (high)", got.Approx);
        Assert.Equal(false, got.UiParams["charging"]);
    }

    [Fact]
    public async Task TheReportersCableReadingShowsCharging()
    {
        // #730 test build 3/4 on the cable: A0 04 step 3 and A0 09 charging 1; the widget showed
        // "about 90% (high), charging".
        var t = new Transport(); var dongle = new Mouse { Grade = null }; var cable = new Mouse { Grade = 3, Charge = 1 };
        t.Add(0x0faf, "dongle", dongle); t.Add(0x0fae, "cable", cable);
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("sony:0faf", (int?)90, true, true, true, "USB"), (got.Key, got.Level, got.Charging, got.ChargingKnown, got.Online, got.Via));
        Assert.Equal("about 90% (high), charging", got.Approx);
        Assert.Equal(true, got.UiParams["charging"]);
        Assert.Equal(["cable-if2"], t.Opened);
    }

    [Fact]
    public async Task ASilentDongleKeepsTheLastReadingAsAsleepForFiveMinutes()
    {
        var t = new Transport(); var mouse = new Mouse { Grade = 2, Charge = 1 }; t.Add(0x0faf, "dongle", mouse);
        var provider = Provider(t);
        Assert.Single(await provider.PollAsync());
        mouse.Grade = null; mouse.Charge = null;
        var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal((65, false, true, false, false), (asleep.Level ?? -1, asleep.Online, asleep.Asleep, asleep.Charging, asleep.ChargingKnown));
        t.Clock.Now += 301;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task WithoutTheVendorCollectionNothingIsSent()
    {
        var t = new Transport(); t.Add(0x0faf, "dongle", null);
        t.Infos.RemoveAll(d => d.UsagePage == 0xff90);
        Assert.Empty(await Provider(t).PollAsync());
        Assert.Empty(t.Opened);
    }

    [Fact]
    public async Task TheCableAloneIsReadOnItsFF00Collection()
    {
        // #730 test build 1: with only the cable plugged in (054C:0FAE, vendor collection FF00:0001 on
        // interface 2, no FF90:FF00), nothing was sent and the widget said "Can't find device".
        var t = new Transport(); var cable = new Mouse { Grade = 0, Charge = 1 }; t.Add(0x0fae, "cable", cable);
        var got = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("sony:0faf", (int?)15, true, true, true, "USB"), (got.Key, got.Level, got.Charging, got.ChargingKnown, got.Online, got.Via));
        Assert.Equal(["cable-if2"], t.Opened);
    }

    [Theory]
    [InlineData(0x0faf, 0xff00, 0x0001)]
    [InlineData(0x0fae, 0xff90, 0xff00)]
    public void EachIdOnlyMatchesItsOwnVendorCollection(int pid, int page, int usage) =>
        Assert.False(SonyInzoneMouseProvider.IsVendorCollection(new HidDeviceInfo([1], 0x054c, (ushort)pid, "", 0, "Sony", "INZONE Mouse-A", (ushort)page, (ushort)usage, 2)));
}
