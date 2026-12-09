using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

// Port of tests/test_hid_battery.py (#570), the hid_battery part of tests/test_bh_batch6.py
// (#583, MAONO receiver) and tests/test_hidp.py (the standard-HID reader).
public sealed class HidBatteryTests
{
    private sealed class FakeHidp(Dictionary<string, StandardBattery> readings, bool available = true) : IStandardHidBatteryReader
    {
        public readonly List<(string Path, int VendorId)> Reads = [];
        public bool Available => available;
        public StandardBattery? Read(byte[] path, int vendorId = 0)
        {
            var key = System.Text.Encoding.ASCII.GetString(path);
            Reads.Add((key, vendorId));
            return readings.GetValueOrDefault(key);
        }
    }

    private sealed class FakeList(IEnumerable<HidDeviceInfo> devices) : IHidTransport
    {
        public readonly List<ushort> Enumerations = [];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Enumerations.Add(vendorId); return devices.ToArray(); }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("the fallback never opens a data handle");
    }

    private static HidDeviceInfo Device(string path = "p1", ushort page = 0x06, ushort usage = 0x20, ushort vid = 0x05AC, ushort pid = 0x0265, string? name = "Magic Mouse") =>
        new(System.Text.Encoding.ASCII.GetBytes(path), vid, pid, null, 0, null, name, page, usage, 0);

    private static StandardBattery Reading(int level = 87, bool charging = true, bool known = true) => new(level, charging, false, known);

    private static async Task<(IReadOnlyList<DeviceStatus> Found, FakeHidp Fake)> Poll(IEnumerable<HidDeviceInfo> devices, Dictionary<string, StandardBattery> readings, bool available = true)
    {
        var fake = new FakeHidp(readings, available);
        var found = await new HidBatteryProvider(new FakeList(devices), fake).PollAsync();
        return (found, fake);
    }

    [Fact]
    public async Task AStandardBatteryCollectionIsRead()
    {
        var (found, fake) = await Poll([Device()], new() { ["p1"] = Reading() });
        var status = Assert.Single(found);
        Assert.Equal("hid:05ac:0265", status.Key);
        Assert.Equal("Magic Mouse", status.Name);
        Assert.Equal(((int?)87, true, true), (status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal("hid_battery", status.Source);
        Assert.True(status.Online);
        Assert.Equal(new[] { ("p1", 0x05AC) }, fake.Reads);
    }

    [Fact]
    public async Task ANonBatteryCollectionIsNeverOpened()
    {
        // a keyboard's vendor collection, a digitizer and a UPS all stay untouched
        var (found, fake) = await Poll([Device(page: 0xFF42, usage: 0x01), Device(page: 0x0D, usage: 0x02), Device(page: 0x84, usage: 0x04)], new());
        Assert.Empty(found);
        Assert.Empty(fake.Reads);
    }

    [Fact]
    public async Task OneIconPerPhysicalDevice()
    {
        var (found, _) = await Poll([Device(page: 0x06, usage: 0x20), Device(page: 0x85, usage: 0x65)], new() { ["p1"] = Reading() });
        Assert.Equal(new[] { "hid:05ac:0265" }, found.Select(status => status.Key));
    }

    [Fact]
    public async Task ADeviceThatDoesNotAnswerIsSkipped()
    {
        var (found, _) = await Poll([Device()], new());
        Assert.Empty(found);
    }

    [Fact]
    public async Task NothingIsReadOffWindowsOrWithoutHidDll()
    {
        var (found, fake) = await Poll([Device()], new() { ["p1"] = Reading() }, available: false);
        Assert.Empty(found);
        Assert.Empty(fake.Reads);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task AMissingProductStringGetsAReadableName(string? name)
    {
        var (found, _) = await Poll([Device(name: name)], new() { ["p1"] = Reading() });
        Assert.Equal("Wireless device", found[0].Name);
    }

    [Fact]
    public async Task NoVendorIdOrPathIsSkippedAndAReaderErrorIsNoReading()
    {
        var throwing = Substitute.For<IStandardHidBatteryReader>();
        throwing.Available.Returns(true);
        throwing.Read(Arg.Any<byte[]>(), Arg.Any<int>()).Returns(_ => throw new IOException("gone"));
        var provider = new HidBatteryProvider(new FakeList([Device(vid: 0), Device(path: ""), Device()]), throwing);
        Assert.Empty(await provider.PollAsync());
        throwing.Received(1).Read(Arg.Any<byte[]>(), Arg.Any<int>());
    }

    [Fact]
    public void TheFallbackRunsLast()
    {
        var providers = ProviderRegistry.Create(hid: Substitute.For<IHidTransport>());
        Assert.Equal("hid_battery", providers[^1].Name);
        Assert.Equal("hid_battery", ProviderRegistry.AdmittedNames[^1]);
    }

    // tests/test_bh_batch6.py MaonoTest.test_standard_hid_fallback_skips_the_receiver
    [Fact]
    public async Task StandardHidFallbackSkipsTheMaonoReceiver()
    {
        var (page, usage) = StandardHidBattery.LevelUsages[0];
        var (found, fake) = await Poll([Device(path: "m", page: page, usage: usage, vid: 0x352F, pid: 0x040E, name: "PD200W")], new());
        Assert.Empty(found);
        Assert.Empty(fake.Reads);
    }

    private static DeviceStatus Status(string source, string name, string key) => new(key, name, 80, false, true, source);

    [Fact]
    public void AVendorReadingWinsOverTheFallback()
    {
        var results = new[] { Status("audeze", "Audeze Maxwell", "audeze:maxwell"), Status("hid_battery", "Audeze Maxwell", "hid:3329:0001") };
        var kept = DeviceDeduplicator.DropHidBatteryDuplicates(results, new HashSet<string>());
        Assert.Equal(new[] { "audeze" }, kept.Select(status => status.Source));
    }

    [Fact]
    public void TheFallbackStaysWhenNothingElseReadsTheDevice()
    {
        var kept = DeviceDeduplicator.DropHidBatteryDuplicates([Status("hid_battery", "Magic Mouse", "hid:05ac:0265")], new HashSet<string>());
        Assert.Single(kept);
    }

    [Fact]
    public void TheDropIsLoggedOnce()
    {
        var logged = new HashSet<string>();
        var info = new List<string>();
        var results = new[] { Status("razer", "Razer DeathAdder V4 Pro", "razer:00be"), Status("hid_battery", "Razer DeathAdder V4 Pro", "hid:1532:00be") };
        DeviceDeduplicator.DropHidBatteryDuplicates(results, logged, info.Add);
        DeviceDeduplicator.DropHidBatteryDuplicates(results, logged, info.Add);
        Assert.Single(info);
        Assert.Equal(new[] { "hid:1532:00be" }, logged);
    }

    [Fact]
    public void TheMergeAppliesTheFallbackRuleAfterBluetooth()
    {
        var results = new[] { Status("razer", "Razer DeathAdder V4 Pro", "razer:00be"), Status("hid_battery", "Razer DeathAdder V4 Pro", "hid:1532:00be"),
            Status("hid_battery", "Magic Mouse", "hid:05ac:0265") };
        Assert.Equal(new[] { "razer:00be", "hid:05ac:0265" }, DeviceDeduplicator.Merge(results).Select(status => status.Key));
    }

    // ---- tests/test_hidp.py ----

    [Fact]
    public void ValueCapsMatchesTheWindowsHeader()
    {
        // Windows' parser writes these structures; a wrong size would misalign every
        // entry after the first and turn the usage pages into garbage.
        Assert.Equal(72, Marshal.SizeOf<WindowsStandardHidBattery.NativeValueCaps>());
        Assert.Equal(0, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeValueCaps>("UsagePage"));
        Assert.Equal(2, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeValueCaps>("ReportID"));
        Assert.Equal(6, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeValueCaps>("LinkCollection"));
        Assert.Equal(40, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeValueCaps>("LogicalMin"));
        Assert.Equal(56, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeValueCaps>("UsageMin"));
        Assert.True(WindowsStandardHidBattery.LayoutOk);
    }

    [Fact]
    public void CapsMatchesTheWindowsHeader()
    {
        Assert.Equal(64, Marshal.SizeOf<WindowsStandardHidBattery.NativeCaps>());
        Assert.Equal(8, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeCaps>("FeatureReportByteLength"));
        Assert.Equal(60, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeCaps>("NumberFeatureValueCaps"));
    }

    [Fact]
    public void ButtonCapsMatchesTheWindowsHeader()
    {
        Assert.Equal(72, Marshal.SizeOf<WindowsStandardHidBattery.NativeButtonCaps>());
        Assert.Equal(16, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeButtonCaps>("ReportCount"));
        Assert.Equal(56, (int)Marshal.OffsetOf<WindowsStandardHidBattery.NativeButtonCaps>("UsageMin"));
    }

    [Theory]
    [InlineData(64, 0, 100, 0, 64)] // a zero-to-hundred value is the level
    [InlineData(128, 0, 255, 0, 50)] // a wider logical range is scaled
    [InlineData(1, 1, 5, 0, 0)] // the minimum matters
    [InlineData(87, 0, 255, 0x05AC, 87)] // Apple reports a percentage over a 255 range (HID_BATTERY_QUIRK_PERCENT)
    [InlineData(128, 0, 255, 0x05AC, 50)] // the Apple quirk does not apply above 100
    [InlineData(300, 0, 0, 0, null)] // nonsense is refused
    [InlineData(150, 0, 0, 0, null)]
    [InlineData(-1, -128, 127, 0, null)] // a negative raw value is never a level
    public void Scaling(int value, int min, int max, int vendor, int? expected) =>
        Assert.Equal(expected, StandardHidBattery.ScaleValue(value, min, max, vendor));

    [Theory]
    [InlineData(new[] { 0x44 }, true, false)] // charging
    [InlineData(new[] { 0x46 }, true, true)] // full is charging too
    [InlineData(new[] { 0xD0 }, true, false)] // AC present means charging
    [InlineData(new[] { 0xD0, 0x45 }, false, false)] // AC present while discharging is not charging
    [InlineData(new int[0], false, false)] // nothing is not charging
    public void ChargeFlags(int[] usages, bool charging, bool full) =>
        Assert.Equal((charging, full), StandardHidBattery.ChargeFlags(usages.ToHashSet()));

    [Fact]
    public void ANarrowSignedFieldIsSignExtendedInItsOwnWidth()
    {
        Assert.Equal(-1, StandardHidBattery.Signed(0xFF, 8, -128));
        Assert.Equal(127, StandardHidBattery.Signed(0x7F, 8, -128));
    }

    [Fact]
    public void AnUnsignedFieldIsLeftAlone() => Assert.Equal(255, StandardHidBattery.Signed(0xFF, 8, 0));

    [Fact]
    public void A32BitSignedField() => Assert.Equal(-1, StandardHidBattery.Signed(0xFFFFFFFF, 32, -1));

    // Enough of hid.dll for ReadReport: one 0-255 level usage in report 3.
    private class FakeHid(uint level = 128) : IHidpReportParser
    {
        public int Reads;
        public readonly List<byte> Fetched = [];
        public virtual int GetValueCaps(int reportType, int count, out HidpValueCap[] caps)
        {
            caps = [new(0x06, 3, 1, 0, 0, 255, 0x20)];
            return StandardHidBattery.HidpSuccess;
        }
        public virtual int GetButtonCaps(int reportType, int count, out HidpButtonCap[] caps) => throw new InvalidOperationException("no button caps declared");
        public int GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, byte[] report, out uint value)
        {
            value = level;
            return StandardHidBattery.HidpSuccess;
        }
        public virtual int GetUsages(int reportType, ushort usagePage, ushort linkCollection, byte[] report, int maximum, out ushort[] usages) => throw new InvalidOperationException();
        public virtual int MaxUsageListLength(int reportType, ushort usagePage) => 0;
        public virtual byte[]? Fetch(int reportType, byte reportId, int length)
        {
            Reads++;
            Fetched.Add(reportId);
            var report = new byte[length];
            report[0] = reportId;
            return report;
        }
    }

    [Fact]
    public void AStandardLevelIsReadAndScaled()
    {
        var fake = new FakeHid(128);
        var got = StandardHidBattery.ReadReport(fake, StandardHidBattery.HidpFeature, 8, 1, 0);
        Assert.NotNull(got);
        Assert.Equal(50, got.Level);
        Assert.False(got.Charging);
        Assert.False(got.Full);
        Assert.False(got.ChargingKnown);
        Assert.Equal(1, fake.Reads); // one feature report, no writes
    }

    private sealed class Refusing() : FakeHid
    {
        public override byte[]? Fetch(int reportType, byte reportId, int length) => null;
    }

    [Fact]
    public void AFailedFeatureReadIsDropped() =>
        Assert.Null(StandardHidBattery.ReadReport(new Refusing(), StandardHidBattery.HidpFeature, 8, 1, 0));

    private sealed class Other() : FakeHid
    {
        public override int GetValueCaps(int reportType, int count, out HidpValueCap[] caps)
        {
            caps = [new(0xFF42, 0, 0, 0, 0, 255, 1)];
            return StandardHidBattery.HidpSuccess;
        }
    }

    [Fact]
    public void NoMatchingUsageReadsNothing()
    {
        var fake = new Other();
        Assert.Null(StandardHidBattery.ReadReport(fake, StandardHidBattery.HidpFeature, 8, 1, 0));
        Assert.Equal(0, fake.Reads);
    }

    private const int IncompatibleReportId = unchecked((int)0xC0110010);

    // A battery whose level is in feature report 3 and its charge bits in report 4. Windows'
    // parser refuses to read a usage out of a report with a different ID
    // (HIDP_STATUS_INCOMPATIBLE_REPORT_ID), so the charge bits only show when report 4 is fetched.
    private sealed class SplitReportHid(int[] charge, byte chargeReport = 4, bool readable = true) : FakeHid(128)
    {
        public override int GetButtonCaps(int reportType, int count, out HidpButtonCap[] caps)
        {
            caps = [new(0x85, chargeReport, true, 0x44, 0x46)];
            return StandardHidBattery.HidpSuccess;
        }
        public override int MaxUsageListLength(int reportType, ushort usagePage) => 3;
        public override byte[]? Fetch(int reportType, byte reportId, int length)
        {
            Fetched.Add(reportId);
            if (!readable && reportId == chargeReport) return null;
            var report = new byte[length];
            report[0] = reportId;
            return report;
        }
        public override int GetUsages(int reportType, ushort usagePage, ushort linkCollection, byte[] report, int maximum, out ushort[] usages)
        {
            usages = [];
            if (report[0] != chargeReport) return IncompatibleReportId;
            usages = charge.Select(value => (ushort)value).ToArray();
            return StandardHidBattery.HidpSuccess;
        }
    }

    private static StandardBattery? ReadSplit(SplitReportHid fake) =>
        StandardHidBattery.ReadReport(fake, StandardHidBattery.HidpFeature, 8, 1, 0, buttonCount: 1);

    [Fact]
    public void ChargingInAnotherReportIsReadFromThatReport()
    {
        var fake = new SplitReportHid([0x44]);
        var got = ReadSplit(fake)!;
        Assert.Equal(50, got.Level);
        Assert.True(got.Charging);
        Assert.True(got.ChargingKnown);
        Assert.Equal(new byte[] { 3, 4 }, fake.Fetched); // level report, then the charge report
    }

    [Fact]
    public void NotChargingInAnotherReportIsKnown()
    {
        var got = ReadSplit(new SplitReportHid([0x45]))!;
        Assert.False(got.Charging);
        Assert.True(got.ChargingKnown);
    }

    [Fact]
    public void ChargeBitsInTheLevelReportAreNotFetchedTwice()
    {
        var fake = new SplitReportHid([0x46], chargeReport: 3);
        var got = ReadSplit(fake)!;
        Assert.True(got.Charging);
        Assert.True(got.Full);
        Assert.Equal(new byte[] { 3 }, fake.Fetched);
    }

    [Fact]
    public void AChargeReportThatDoesNotAnswerIsUnknownNotUnplugged()
    {
        var got = ReadSplit(new SplitReportHid([0x44], readable: false))!;
        Assert.Equal(50, got.Level);
        Assert.False(got.ChargingKnown);
    }
}
