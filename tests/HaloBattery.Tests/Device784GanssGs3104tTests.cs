using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>GANSS GS3104T-PRO on its 2.4 GHz receiver (#784). The receiver reuses Apple's id
/// 05AC:024F (shared with AULA F108 Pro and Lofree Flow receivers), so the reader is gated on the
/// product string. The frames are the reporter's USB capture of GANSS's own software in
/// ferloom/Wireless-Device-Battery-Monitor issue 968: a 32-byte output report AA 10 18 00..,
/// answered 55 10 18 .. with the level at byte 25 (0x4D = 77 %) and 00 at byte 26.</summary>
public sealed class Device784GanssGs3104tTests
{
    private const ushort AppleVid = 0x05AC, ReceiverPid = 0x024F;
    private const string Product = "GS3104T-PRO 2.4G";

    // Captured reply (interrupt IN, 32 bytes, no report id).
    private static readonly byte[] Captured =
    [
        0x55, 0x10, 0x18, 0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x0C, 0xAC, 0x05, 0x4F, 0x02,
        0x08, 0x01, 0xFF, 0xFF, 0x06, 0x00, 0x01, 0x00, 0x02, 0x4D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
    ];

    private static HidDeviceInfo Entry(int iface, ushort page, ushort usage, string product = Product, ushort vid = AppleVid, ushort pid = ReceiverPid) =>
        ScriptedHidTransport.Info($"path-{vid:x4}-{pid:x4}-{iface}-{page:x4}-{usage:x4}", vid, pid, page, usage, iface, product);

    /// <summary>The reporter's full collection list for 05AC:024F (#784 Diagnostics).</summary>
    private static HidDeviceInfo[] ReporterLayout(string product = Product) =>
    [
        Entry(0, 0x0001, 0x0006, product), Entry(1, 0x0001, 0x0002, product),
        Entry(2, 0x000C, 0x0001, product), Entry(2, 0x0001, 0x0080, product), Entry(2, 0x0001, 0x0006, product),
        Entry(2, 0x0001, 0x000E, product), Entry(2, 0xFFFF, 0x0001, product),
        Entry(3, 0xFF60, 0x0061, product), Entry(4, 0xFF59, 0x0061, product)
    ];

    private static GenericHidProtocolProvider Provider(IHidTransport hid, IClock clock) => new("gs3104t", hid, clock);

    private static byte[] WithCharge(byte charge) { var r = Captured.ToArray(); r[26] = charge; return r; }

    [Fact]
    public async Task ReadsTheCapturedReplyOnTheFf60CollectionOnly()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(ReporterLayout()) { Clock = clock };
        var device = new ScriptedHidDevice(Captured);
        hid.Next.Enqueue(device);

        var status = Assert.Single(await Provider(hid, clock).PollAsync());

        Assert.Equal(["path-05ac-024f-3-ff60-0061"], hid.Opened);
        var write = Assert.Single(device.Writes);
        // Report id 0, then the 32-byte request of the capture: AA 10 18 and zeros.
        Assert.Equal(33, write.Length);
        Assert.Equal(new byte[] { 0x00, 0xAA, 0x10, 0x18 }, write[..4]);
        Assert.All(write[4..], b => Assert.Equal(0, b));
        Assert.Empty(device.Features);
        Assert.Equal((77, false, true, "keyboard", "GS3104T-PRO 2.4G"),
            (status.Level, status.Charging, status.Online, status.Kind, status.Name));
        Assert.Equal("gs3104t:024f", status.Key);
    }

    [Fact]
    public async Task AReplyWithALeadingReportIdIsReadTheSame()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(ReporterLayout()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([0x00, .. Captured]));
        Assert.Equal(77, Assert.Single(await Provider(hid, clock).PollAsync()).Level);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void ChargeByteFollowsTheSonixDeviceInfoRule(byte charge, bool charging)
    {
        var provider = Provider(new ScriptedHidTransport(), new ReceiverClock());
        var reading = provider.Parse("reply", WithCharge(charge));
        Assert.Equal(77, reading?.Level);
        Assert.Equal(charging, reading?.Charging);
    }

    [Theory]
    [InlineData(25, 0)]     // keyboard off or out of range: no level
    [InlineData(25, 101)]   // out of range
    [InlineData(0, 0xAA)]   // not a 55 reply
    [InlineData(1, 0x11)]   // other command
    public void RefusesFramesThatAreNotALevel(int offset, byte value)
    {
        var provider = Provider(new ScriptedHidTransport(), new ReceiverClock());
        var frame = Captured.ToArray(); frame[offset] = value;
        Assert.Null(provider.Parse("reply", frame));
        Assert.Null(provider.Parse("reply", Captured[..26]));
    }

    [Theory]
    [InlineData("F108Pro Dongle")]          // AULA F108 Pro on the same id and collection
    [InlineData("2.4G Wireless Receiver")]  // Lofree Flow / Compx receivers
    [InlineData("GS3075T 2.4G")]            // the sibling keyboard has its own reader
    [InlineData("")]
    public async Task OtherKeyboardsOnTheSharedReceiverIdAreNeverOpened(string product)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(ReporterLayout(product)) { Clock = clock };
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task MatchesTheProductMarkerCaseInsensitivelyAfterTrimming()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(ReporterLayout("  ganss gs3104t-pro 2.4G  ")) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice(Captured));
        var status = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal("ganss gs3104t-pro 2.4G", status.Name);
    }

    [Fact]
    public async Task TheSameProductOnAnotherIdOrCollectionIsNotOpened()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(
            Entry(3, 0xFF60, 0x0061, vid: 0x0C45, pid: 0xFEFE),   // Sonix's own receiver id
            Entry(3, 0xFF60, 0x0061, pid: 0x0250),                // neighbouring Apple pid
            Entry(4, 0xFF59, 0x0061),                             // the other vendor collection
            Entry(3, 0xFF60, 0x0001))                             // wrong usage
        { Clock = clock };
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    /// <summary>Every other reader on 05AC:024F with its own receiver plugged in next to a GS3104T-PRO
    /// receiver: AULA F108 Pro ("F108Pro Dongle" on FF60:0061, the GS3104T's own collection) and Lofree
    /// Flow ("2.4G Wireless Receiver" on FF02:0002) listed before it, so the GS3104T reader meets their
    /// collections first, and MCHOSE K87/K99 (FF02:0002 + FF04:0002 on interface 1) after it, so the
    /// MCHOSE reader meets the GS3104T's interface-1 collection first. The GS3104T reader asks only the
    /// GS3104T vendor collection, and none of the other readers opens any GS3104T collection, even with
    /// report sizes that fit their frames.</summary>
    [Fact]
    public async Task OnlyTheGs3104tReaderAsksTheGs3104tReceiverNextToTheOtherAppleIdReceivers()
    {
        static HidDeviceInfo Other(string path, int iface, ushort page, ushort usage, string product) =>
            ScriptedHidTransport.Info(path, AppleVid, ReceiverPid, page, usage, iface, product);
        HidDeviceInfo[] layout =
        [
            Other("aula-ff60", 3, 0xFF60, 0x0061, "F108Pro Dongle"),
            Other("lofree-ff02", 1, 0xFF02, 0x0002, "2.4G Wireless Receiver"),
            .. ReporterLayout(),
            Other("mchose-kbd", 0, 0x0001, 0x0006, "MCHOSE K87"), Other("mchose-feature", 1, 0xFF04, 0x0002, "MCHOSE K87"),
            Other("mchose-by", 1, 0xFF02, 0x0002, "MCHOSE K87")
        ];
        var gs3104t = ReporterLayout().Select(d => System.Text.Encoding.ASCII.GetString(d.Path)).ToHashSet();
        // Each reader's own frame size on every GS3104T collection; the other receivers keep their real sizes.
        IGenericHidReportCaps Fits(int size) => new SizeCaps(path => gs3104t.Contains(path) ? size
            : path switch { "aula-ff60" => 33, "lofree-ff02" => 17, "mchose-by" => 20, _ => 0 });
        var clock = new ReceiverClock();

        var hid = new ScriptedHidTransport(layout) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice(Captured));
        var status = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal("gs3104t:024f", status.Key);
        Assert.Equal(77, status.Level);
        Assert.Equal(["path-05ac-024f-3-ff60-0061"], hid.Opened);

        var mchose = new ScriptedHidTransport(layout) { Clock = clock };
        await new MchoseKbAppleProvider(mchose, clock, Fits(20)).PollAsync();
        Assert.Equal(["mchose-by"], mchose.Opened);

        var aula = new ScriptedHidTransport(layout) { Clock = clock };
        await new AulaF108Provider(aula, clock, Fits(33)).PollAsync();
        Assert.Equal(["aula-ff60"], aula.Opened);

        var lofree = new ScriptedHidTransport(layout) { Clock = clock };
        await new LofreeProvider(lofree, clock, Fits(17)).PollAsync();
        Assert.Equal(["lofree-ff02"], lofree.Opened);
    }

    private sealed class SizeCaps(Func<string, int> size) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) { int n = size(System.Text.Encoding.ASCII.GetString(path)); return new(n, n, 0); }
    }

    [Fact]
    public async Task SilenceShowsNothingAndSendsTheRequestOnce()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(ReporterLayout()) { Clock = clock };
        var device = new ScriptedHidDevice();
        hid.Next.Enqueue(device);
        Assert.Empty(await Provider(hid, clock).PollAsync());
        Assert.Single(device.Writes);
    }

    [Fact]
    public void IsRegisteredAsItsOwnFamilyNextToTheGs3075t()
    {
        var names = ProviderRegistry.AdmittedNames.ToList();
        Assert.Equal(names.IndexOf("gs3075t") + 1, names.IndexOf("gs3104t"));
        Assert.Equal([0x05AC], GenericHidDefinitions.Get("gs3104t").VendorIds);
        Assert.Equal([0x0C45], GenericHidDefinitions.Get("gs3075t").VendorIds);
    }
}
