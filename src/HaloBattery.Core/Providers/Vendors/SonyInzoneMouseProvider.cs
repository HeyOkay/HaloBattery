using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// #730: Sony INZONE Mouse-A (MSE-G500) on its 2.4 GHz dongle 054C:0FAF, or on its USB-C cable
// 054C:0FAE. Protocol from HAK5t0n/inzone-mac (MIT, af57dd0, docs/PROTOCOL.md,
// Sources/InzoneKit/Protocol.swift, Sources/InzoneMac/InzoneMouse.swift), worked out from Sony's
// INZONE Hub apps and tested on the mouse. The vendor collection is FF90:FF00 on the dongle and
// FF00:0001 on the cable (interface 2 on both; inzone-mac's CLI asks for page FF90 on 0FAF and FF00
// on 0FAE, and #730's cable Diagnostics list FF00:0001). Both have 64-byte input and output reports
// without a report ID:
//   [0] command (A0 get, 99 notification from the mouse)  [1] index  [2] packet  [3] length  [4..] data
//   GET 04 currentBatteryInfo -> data[0]: 0 low, 1 moderate, 2 good, 3 high (no percentage)
//   (shown as low / medium / good / high: the step names are the catalogs' "level.<name>" keys, and a
//   name without a key made every non-English tooltip throw, which emptied the widget in #730)
//   GET 09 chargeStatus       -> data[0]: 1 charging
//   notifications 99 03 (battery) and 99 02 (charge state) carry the same values.
// Only these two gets are sent. The dongle stays silent while the mouse is off, asleep or on its
// cable (the link drops when the cable goes in), so the cable is preferred when both are there.
// On both connections the charge get is used as answered: 1 charging, 0 not charging, and no answer
// leaves charging unknown. The cable only names the connection (USB); being plugged in is not taken
// as charging, since a mouse left on the cable after it stops charging would say "charging" forever.
public sealed class SonyInzoneMouseProvider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    public const ushort VendorId = 0x054c, WiredPid = 0x0fae, DonglePid = 0x0faf;
    public const ushort DonglePage = 0xff90, DongleUsage = 0xff00, CablePage = 0xff00, CableUsage = 0x0001;
    public const string Key = "sony:0faf", DisplayName = "Sony INZONE Mouse-A";
    public const byte Get = 0xa0, Notification = 0x99, BatteryInfo = 0x04, ChargeStatus = 0x09, NotifyCharge = 0x02, NotifyBattery = 0x03;
    public const int ReportSize = 64;
    public const double AnswerTimeout = 1.0, KeepAsleep = 300;
    // Sony's four steps, shown as "about" a level, like other coarse readings (Logitech, XInput).
    private static readonly (int Percent, string Grade)[] Grades = [(15, "low"), (40, "medium"), (65, "good"), (90, "high")];
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Grade, bool Charging, bool ChargingKnown, double When)? last;
    public string Name => "sony_inzone";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static (int Percent, string Grade)? Grade(int raw) => raw is >= 0 and <= 3 ? Grades[raw] : null;

    /// <summary>The 65-byte write: report ID 0, then A0 index 00 00.</summary>
    public static byte[] Request(byte index) { var r = new byte[ReportSize + 1]; r[1] = Get; r[2] = index; return r; }

    /// <summary>What a report says: the battery step or the charge state, from a get answer or a
    /// notification. A read may or may not start with the zero report ID.</summary>
    public static (int? Grade, bool? Charging)? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length == ReportSize + 1 && data[0] == 0) data = data[1..];
        if (data.Length < 5 || data[3] < 1) return null;
        byte value = data[4];
        return (data[0], data[1]) switch
        {
            (Get, BatteryInfo) or (Notification, NotifyBattery) => value <= 3 ? (value, null) : null,
            (Get, ChargeStatus) or (Notification, NotifyCharge) => value <= 1 ? (null, value == 1) : null,
            _ => null,
        };
    }

    // Sends one get and waits for its answer; a notification with the same value counts too.
    private (int? Grade, bool? Charging)? Ask(IHidDevice device, byte index, CancellationToken token)
    {
        int sent;
        try { sent = device.Write(Request(index)); }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add($"    get {index:x2}: write failed ({e.Message})"); return null; }
        if (sent < 0) { diagnostics.Add($"    get {index:x2}: write refused"); return null; }
        double deadline = clock.UnixSeconds + AnswerTimeout;
        for (int frames = 0; frames < 16 && clock.UnixSeconds < deadline; frames++)
        {
            token.ThrowIfCancellationRequested();
            byte[] data;
            try { data = device.Read(ReportSize + 1, 100); }
            catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add($"    get {index:x2}: read failed ({e.Message})"); return null; }
            if (data.Length == 0) continue;
            if (Parse(data) is { } got && (index == BatteryInfo ? got.Grade is not null : got.Charging is not null))
            {
                diagnostics.Add($"    get {index:x2}: " + VendorHid.Hex(data, 8));
                return got;
            }
            diagnostics.Add($"    get {index:x2}: other report skipped: " + VendorHid.Hex(data, 8));
        }
        diagnostics.Add($"    get {index:x2}: no answer");
        return null;
    }

    private (int Grade, bool Charging, bool ChargingKnown)? Read(HidDeviceInfo info, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            device = transport.OpenPath(info.Path); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 16 && device.Read(ReportSize + 1, 1).Length > 0; i++) { }   // drop stale notifications
            if (Ask(device, BatteryInfo, token) is not { Grade: int grade }) return null;
            var charge = Ask(device, ChargeStatus, token);
            return charge is { Charging: bool charging } ? (grade, charging, true) : (grade, false, false);
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception e) when (VendorHid.IsIo(e)) { } }
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false); var before = last;
        try { return Poll(cancellationToken); }
        catch { last = before; throw; }
        finally { gate.Release(); }
    }

    private static DeviceStatus Status(int grade, bool charging, bool chargingKnown, bool online, string via)
    {
        var (percent, name) = Grades[grade];
        bool shownCharging = online && charging;
        return new(Key, DisplayName, percent, shownCharging, online, "sony_inzone", $"about {percent}% ({name})" + (shownCharging ? ", charging" : ""), "mouse", via,
            ChargingKnown: online && chargingKnown, Asleep: !online, UiMessage: "state.approx_grade",
            UiParams: new Dictionary<string, object?> { ["level"] = percent, ["grade"] = name, ["charging"] = shownCharging });
    }

    // Each id's own vendor collection (#730): the dongle's FF90:FF00, the cable's FF00:0001.
    public static bool IsVendorCollection(HidDeviceInfo d) =>
        d.ProductId == DonglePid ? d.UsagePage == DonglePage && d.Usage == DongleUsage
        : d.ProductId == WiredPid && d.UsagePage == CablePage && d.Usage == CableUsage;

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        var vendor = infos.Where(IsVendorCollection).OrderBy(d => d.ProductId == WiredPid ? 0 : 1).ToArray();
        if (!infos.Any(d => d.ProductId is WiredPid or DonglePid)) { last = null; return []; }
        if (vendor.Length == 0) { diagnostics.Add("[Sony INZONE Mouse-A] no vendor collection (dongle FF90:FF00, cable FF00:0001): nothing sent"); return []; }
        foreach (var info in vendor)
        {
            bool wired = info.ProductId == WiredPid;
            diagnostics.Add($"[Sony INZONE Mouse-A] pid={info.ProductId:x4} iface={info.InterfaceNumber} ({(wired ? "cable" : "dongle")})");
            if (Read(info, token) is { } got)
            {
                last = (got.Grade, got.Charging, got.ChargingKnown, clock.UnixSeconds);
                return [Status(got.Grade, got.Charging, got.ChargingKnown, true, wired ? "USB" : "2.4 GHz receiver")];
            }
        }
        token.ThrowIfCancellationRequested();
        if (last is { } old && clock.UnixSeconds - old.When < KeepAsleep)
        {
            diagnostics.Add("  no answer (mouse off or asleep): keeping the last reading as asleep");
            return [Status(old.Grade, false, false, false, "2.4 GHz receiver")];
        }
        return [];
    }
}
