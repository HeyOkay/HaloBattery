using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/darmoshark_telink.py (#616, #682, #684): Darmoshark N3 / M3 / M3S on the Telink
// 248a family. The receiver (248a:ff30 1K RF Dongle, 248a:ff31 RF-2K-Link) and the wired
// bodies (248a:ff10 N3, ff12 M3, ff18 M3S) expose the vendor collection 008C:0001 with one
// numbered feature report 0x51 ("dms" protocol of Darmoshark's own configuration tools):
// send feature 0x51 with a command byte, then read feature 0x51 back until it echoes the
// command. 0x03 (bond) lists the receiver's paired slots from byte 3, five bytes each
// (vid LE, pid LE, 1 = connected); 0x06 (status) answers
//   51 06 01 00 VV VV PP PP .. .. [10] [11] [12]
//   [10] bits 0-2 link, bit 3 mouse linked; [11] percentage; [12] 1 charging, 2 full.
// Sources: ayasaki-exs/darmoshark-battery docs/PROTOCOL.md (Telink section) and
// qu1ncky/BatteryTray src/providers/devices/mice_platforms.rs (dms_status, darmoshark),
// citing Barba2k2/darmoshark-m3-configurator and swarlex/SwarlexBattery.
// Read-only: both commands are queries; nothing is written to the mouse's settings.
public sealed class DarmosharkTelinkProvider : IDeviceProvider
{
    public const ushort VendorId = 0x248a;
    public static IReadOnlySet<ushort> ReceiverPids { get; } = new HashSet<ushort> { 0xff30, 0xff31 };
    public static IReadOnlyDictionary<ushort, string> WiredPids { get; } = new Dictionary<ushort, string> { [0xff10] = "N3", [0xff12] = "M3", [0xff18] = "M3S" };
    public const ushort UsagePage = 0x008c, Usage = 0x0001;
    public const byte Report = 0x51, CommandBond = 0x03, CommandStatus = 0x06;
    // Report 51 with its ID. The collection declares a much longer feature report
    // (1001 bytes on Windows), which is not the length to ask for.
    public const int Length = 21, ReadAttempts = 15;
    public const double ReadGapSeconds = 0.03;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<HidDeviceInfo, int?> declaredFeatureLength;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "darmoshark_telink";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="declaredFeatureLength">The enumeration's feature_report_byte_length. hidapi 0.15 on
    /// Windows leaves it out of the enumeration, so by default it is unknown, as in Python.</param>
    public DarmosharkTelinkProvider(IHidTransport transport, IClock? clock = null, Func<HidDeviceInfo, int?>? declaredFeatureLength = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock();
        sessions = AuroraHidBackend.Sessions(transport); this.declaredFeatureLength = declaredFeatureLength ?? (_ => null);
    }
    public sealed record Status(int Vendor, int Product, int Mode, bool Linked, int Level, int Power);

    public static bool IsReceiver(HidDeviceInfo d) => ReceiverPids.Contains(d.ProductId);
    /// <summary>Every 008C:0001 collection that can carry report 51, wired bodies first. A dongle can
    /// stay plugged in while the mouse is used on its cable (its slot is then unlinked), so every
    /// collection is tried.</summary>
    public static IReadOnlyList<HidDeviceInfo> CollectionsOf(IEnumerable<HidDeviceInfo> infos, Func<HidDeviceInfo, int?>? declaredFeatureLength = null)
    {
        var found = new List<HidDeviceInfo>();
        foreach (var d in infos)
        {
            if (!ReceiverPids.Contains(d.ProductId) && !WiredPids.ContainsKey(d.ProductId)) continue;
            if (d.UsagePage != UsagePage || d.Usage != Usage) continue;
            if (declaredFeatureLength?.Invoke(d) is int declared && declared > 0 && declared < Length) continue;   // cannot hold the report
            found.Add(d);
        }
        // Python sorts by (wired first, interface_number or 99); interface 0 counts as 99 there.
        return found.OrderBy(d => WiredPids.ContainsKey(d.ProductId) ? 0 : 1).ThenBy(d => d.InterfaceNumber == 0 ? 99 : d.InterfaceNumber).ToArray();
    }
    /// <summary>(vendor, product, connected) from a bond reply, five bytes a slot from byte 3.</summary>
    public static IReadOnlyList<(int Vendor, int Product, int Connected)> ParseSlots(ReadOnlySpan<byte> reply)
    {
        var output = new List<(int, int, int)>();
        for (int i = 3; i < reply.Length - 4; i += 5)
        {
            int vendor = reply[i] | reply[i + 1] << 8, product = reply[i + 2] | reply[i + 3] << 8;
            if (vendor != 0 || product != 0) output.Add((vendor, product, reply[i + 4]));
        }
        return output;
    }
    /// <summary>The status fields, or null for any other report.</summary>
    public static Status? ParseStatus(ReadOnlySpan<byte> r)
    {
        if (r.Length < 13 || r[0] != Report || r[1] != CommandStatus || r[2] != 0x01) return null;
        return new(r[4] | r[5] << 8, r[6] | r[7] << 8, r[10] & 0x07, (r[10] & 0x08) != 0, r[11], r[12]);
    }
    public static byte[] Request(byte command) { var frame = new byte[Length]; frame[0] = Report; frame[1] = command; return frame; }
    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await Poll(cancellationToken).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    /// <summary>Send one command and read until the reply echoes it. Exceptions from a read at a
    /// size Windows refuses propagate to the caller, as in Python.</summary>
    private async Task<byte[]?> Ask(IHyperXSession dev, int size, byte command, CancellationToken token)
    {
        if (dev.SendFeatureReport(Request(command)) < 0) { diagnostics.Add($"  command {command:x2}: feature write refused"); return null; }
        for (int i = 0; i < ReadAttempts; i++)
        {
            token.ThrowIfCancellationRequested();
            await clock.DelayAsync(TimeSpan.FromSeconds(ReadGapSeconds), token).ConfigureAwait(false);
            var reply = dev.GetFeatureReport(Report, size);
            if (reply.Length > 1 && reply[0] == Report && reply[1] == command)
            {
                diagnostics.Add($"  command {command:x2}: {Hex(reply, 14)}");
                return reply;
            }
        }
        diagnostics.Add($"  command {command:x2}: no echo");
        return null;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or InvalidOperationException;

    private async Task<DeviceStatus?> Read(HidDeviceInfo d, CancellationToken token)
    {
        var sizes = new List<int> { Length };
        if (declaredFeatureLength(d) is int declared && declared > Length) sizes.Add(declared);   // Windows sometimes insists on the declared size
        IHyperXSession dev;
        try { dev = sessions.Open(d.Path); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            foreach (int size in sizes)
            {
                byte[]? reply;
                try { reply = await Ask(dev, size, CommandStatus, token).ConfigureAwait(false); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  report {Report:x2} in {size} bytes: {e.Message}"); continue; }
                if (reply is not null && ParseStatus(reply) is { } parsed) return StatusOf(parsed, IsReceiver(d));
            }
            return null;
        }
        finally { try { dev.Dispose(); } catch { } }
    }
    private async Task<bool> Bonded(HidDeviceInfo d, CancellationToken token)
    {
        IHyperXSession dev;
        try { dev = sessions.Open(d.Path); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return false; }
        byte[]? reply;
        try { reply = await Ask(dev, Length, CommandBond, token).ConfigureAwait(false); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  bond read: " + e.Message); return false; }
        finally { try { dev.Dispose(); } catch { } }
        if (reply is null) return false;
        var slots = ParseSlots(reply);
        diagnostics.Add("  slots: " + string.Join(", ", slots.Select(s => $"{s.Vendor:x4}:{s.Product:x4}={s.Connected}")));
        return slots.Any(s => s.Vendor == VendorId && WiredPids.ContainsKey((ushort)s.Product) && s.Connected == 1);
    }
    private DeviceStatus? StatusOf(Status s, bool receiver)
    {
        if (!WiredPids.TryGetValue((ushort)s.Product, out string? model) || s.Vendor != VendorId)
        { diagnostics.Add($"  reply for {s.Vendor:x4}:{s.Product:x4}: not a known model"); return null; }
        if (s.Level > 100 || s.Power > 2) { diagnostics.Add($"  implausible level {s.Level} power {s.Power}"); return null; }
        if (receiver && !s.Linked) { diagnostics.Add($"  {model}: linked bit clear, no current reading"); return null; }
        bool charging = s.Power == 1, full = s.Power == 2;
        // Python also sets full=True for power 2; DeviceStatus has no Full field on this branch,
        // so "full" stays the charging flag it implies (charging=charging or full).
        return new($"darmoshark_telink:{s.Product:x4}", $"Darmoshark {model}", s.Level, charging || full, true, Name, Kind: "mouse");
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        var readings = new Dictionary<string, DeviceStatus>(StringComparer.Ordinal);
        foreach (var d in CollectionsOf(infos, declaredFeatureLength))
        {
            token.ThrowIfCancellationRequested();
            int? declared = declaredFeatureLength(d);
            diagnostics.Add($"[darmoshark] pid={d.ProductId:x4} iface={d.InterfaceNumber} feat={(declared is int value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "None")}");
            if (IsReceiver(d) && !await Bonded(d, token).ConfigureAwait(false)) { diagnostics.Add("  no mouse paired to this receiver"); continue; }
            if (await Read(d, token).ConfigureAwait(false) is not { } status) continue;
            if (readings.ContainsKey(status.Key)) { diagnostics.Add($"  {status.Name}: already read on the other transport"); continue; }
            readings[status.Key] = status;
        }
        return readings.Values.ToArray();
    }
}
