using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>VGN OMNISOUND (ZHOUTING) headset on its 2.4 GHz dongle 372E:10BB (control collection
/// 000C:0001, 32-byte input, 64-byte output and 16-byte feature reports, report id 55).
/// A read-only output report asks for the battery:
///     write  55 65 01 ...
///     read   55 65 &lt;percent&gt;   (numbered reply)
///               65 &lt;percent&gt;   (unnumbered reply)
/// The wired variant and Siren V2 share the frame shape but are untested, so only the
/// wireless OMNISOUND is claimed. VGN's app forces charging off for this dongle and no
/// charging bit is known, so charging is unknown.
/// Source: providers/vgn.py and tests/test_bh_batch5.py (Python #582, 995a106e), from
/// BatteryHub 1.1.1 src/drivers/vgn.cpp (GPL-3.0-or-later; protocol reference only).
/// Also the VGN Dragonfly Turbo mice on their 2.4 GHz receivers (VID 391D, VGN HUB's "kc2"
/// family), from BatteryHub 1.1.4 src/drivers/ajazz_aula_receivers.cpp PollVgnTurbo @ 1f964ae1
/// (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0; clean-room port, protocol reference only;
/// untested on hardware there): vendor collection FFC1:0001 with 64-byte numbered reports,
///     write  B3 06 00 ...            (device info, read only)
///     read   B4 06 .. [20]           bits 0-6 = battery %, 0 = asleep; no charging state.
/// The Turbo query is written only when the opened collection's input and output reports are
/// known to be 64 bytes (the handle's own lengths, else Windows' read-only metadata); unknown
/// or other sizes send nothing.
/// A vendor class rather than a declarative definition: Python ignores a failing pre-write
/// drain, while the definition engine's drain aborts the exchange.</summary>
public sealed class VgnProvider : IDeviceProvider
{
    public const ushort Vid = 0x372e, Pid = 0x10bb;
    public const byte ReportId = 0x55, Command = 0x65;
    public const int ReportLength = 64, ReadLength = 32;
    public const string Key = "vgn:10bb", DeviceName = "VGN OMNISOUND";
    public const ushort TurboVid = 0x391d;
    public const byte TurboRequestId = 0xb3, TurboReplyId = 0xb4, TurboCommand = 0x06;
    public const double TurboReplySeconds = .6, TurboAsleepKeepSeconds = 300;
    public static IReadOnlyList<(ushort Pid, string Name)> TurboModels { get; } =
    [
        (0x1a20, "VGN Dragonfly 3 Turbo"), (0x1a21, "VGN Dragonfly 3 Turbo+"),
        (0x1a22, "VGN Dragonfly F1 V5 Turbo"), (0x1a23, "VGN Dragonfly F1 V5 Turbo+"),
        (0x1a35, "VGN Dragonfly 3 MINI Turbo"), (0x1a36, "VGN Dragonfly 3 MINI Turbo+"),
        (0x1a3b, "VGN Dragonfly F1 V5 Air Turbo"), (0x1a3c, "VGN Dragonfly F1 V5 Air Turbo+"),
        (0x1a3e, "VGN Dragonfly 3 RT+"),
    ];
    private readonly Dictionary<ushort, (int Level, double When)> turboLast = [];
    private readonly Func<double> monotonic;
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps? caps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="caps">Read-only report lengths. Defaults to Windows' collection metadata on the
    /// native (or shared cached) transport, as the other vendor readers do. OMNISOUND accepts
    /// unknown lengths as in Python; the Turbo path needs them known.</param>
    public VgnProvider(IHidTransport transport, IGenericHidReportCaps? caps = null, IClock? clock = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.caps = caps ?? (transport is HidApiNative or HidEnumerationCache ? new GenericWindowsReportCaps() : null);
        monotonic = ProviderMonotonic.Resolve(null, clock);
    }

    /// <summary>The report-length source in use (the registry wiring is pinned by tests).</summary>
    internal IGenericHidReportCaps? ReportCaps => caps;

    public static byte[] MakeTurboRequest() { var r = new byte[ReportLength]; r[0] = TurboRequestId; r[1] = TurboCommand; return r; }

    /// <summary>The Dragonfly Turbo info reply's battery: 1-100, 0 = the mouse is asleep, null =
    /// not this reply or out of range.</summary>
    public static int? ParseTurboReply(ReadOnlySpan<byte> report)
    {
        if (report.Length < 21 || report[0] != TurboReplyId || report[1] != TurboCommand) return null;
        int level = report[20] & 0x7f; return level <= 100 ? level : null;
    }

    public string Name => "vgn";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        request[0] = ReportId; request[1] = Command; request[2] = 0x01;
        return request;
    }

    public static int? ParseReply(ReadOnlySpan<byte> report)
    {
        int level;
        if (report.Length >= 3 && report[0] == ReportId && report[1] == Command) level = report[2];
        else if (report.Length >= 2 && report[0] == Command) level = report[1];
        else return null;
        return level <= 100 ? level : null;
    }

    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private static int? Known(int? length) => length is > 0 ? length : null;

    /// <summary>Windows' metadata for a collection, or null when there is no source or it fails.</summary>
    private HidReportLengths? Lengths(HidDeviceInfo d)
    {
        if (caps is null) return null;
        try { return caps.Get(d.Path); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  report sizes: " + error.Message); return null; }
    }

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || d.UsagePage != 0x000c || d.Usage != 0x0001) continue;
            var lengths = Lengths(d);
            if ((Known(lengths?.Input) ?? ReadLength) < 3 || (Known(lengths?.Output) ?? ReportLength) < ReportLength - 1) continue;
            return d;
        }
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(Vid); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var result = new List<DeviceStatus>();
            var d = Pick(infos);
            if (d is not null)
            {
                diagnostics.Add($"[VGN OMNISOUND] pid={Pid:x4} iface={d.InterfaceNumber}");
                var level = Query(d.Path, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (level is not null) result.Add(new(Key, DeviceName, level, false, true, "vgn", Kind: "headset", ChargingKnown: false));
            }
            var before = new Dictionary<ushort, (int Level, double When)>(turboLast);
            try { PollTurbo(result, cancellationToken); }
            catch (OperationCanceledException) { turboLast.Clear(); foreach (var item in before) turboLast[item.Key] = item.Value; throw; }
            return result;
        }
        finally { gate.Release(); }
    }

    private void PollTurbo(List<DeviceStatus> result, CancellationToken token)
    {
        IReadOnlyList<HidDeviceInfo> infos;
        try { token.ThrowIfCancellationRequested(); infos = transport.Enumerate(TurboVid); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate 391d: " + error.Message); return; }
        foreach (var (pid, name) in TurboModels)
        {
            var mine = infos.Where(x => x.VendorId == TurboVid && x.ProductId == pid).ToArray();
            if (mine.Length == 0) { turboLast.Remove(pid); continue; }
            HidDeviceInfo? d = null; HidReportLengths? metadata = null;
            foreach (var x in mine)
            {
                if (x.UsagePage != 0xffc1 || x.Usage != 0x0001) continue;
                token.ThrowIfCancellationRequested(); var lengths = Lengths(x);
                // Known other sizes rule the collection out before it is opened; unknown waits for the handle.
                if (Known(lengths?.Input) is int i && i != ReportLength || Known(lengths?.Output) is int o && o != ReportLength) continue;
                d = x; metadata = lengths; break;
            }
            if (d is null) { diagnostics.Add($"[VGN Turbo] pid={pid:x4}: no 64-byte ffc1:0001 collection; nothing opened"); continue; }
            diagnostics.Add($"[VGN Turbo] pid={pid:x4} '{name}' iface={d.InterfaceNumber}");
            int? level = QueryTurbo(d.Path, metadata, token); token.ThrowIfCancellationRequested();
            string key = $"vgn:{pid:x4}";
            if (level is > 0) { turboLast[pid] = (level.Value, monotonic()); result.Add(new(key, name, level, false, true, "vgn", Kind: "mouse", ChargingKnown: false)); continue; }
            if (level == 0) diagnostics.Add("  the mouse is asleep");
            // Asleep or silent: the last reading stays greyed for a bounded time, then it is dropped.
            if (turboLast.TryGetValue(pid, out var last) && monotonic() - last.When < TurboAsleepKeepSeconds)
                result.Add(new(key, name, last.Level, false, false, "vgn", Kind: "mouse", ChargingKnown: false, WakeOnInput: true, Asleep: true));
        }
    }

    private int? QueryTurbo(byte[] path, HidReportLengths? metadata, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            // The live sizes must be known and exactly 64 bytes each way before anything is written:
            // the opened handle's own lengths first, else Windows' metadata for the path. Never assumed.
            HidReportLengths? live;
            try { token.ThrowIfCancellationRequested(); live = dev.GetReportLengths() ?? metadata; }
            catch (Exception error) when (IsIo(error)) { live = metadata; }
            if (live is not { Input: ReportLength, Output: ReportLength })
            {
                diagnostics.Add(live is null ? "  report sizes unknown; nothing sent" : $"  report sizes in={live.Input} out={live.Output}, not 64; nothing sent");
                return null;
            }
            int written;
            try { token.ThrowIfCancellationRequested(); written = dev.Write(MakeTurboRequest()); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
            if (written < 0) { diagnostics.Add($"  write refused ({written})"); return null; }
            double deadline = monotonic() + TurboReplySeconds;
            while (true)
            {
                int left = (int)Math.Round((deadline - monotonic()) * 1000); if (left <= 0) break;
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.Read(ReportLength, Math.Min(100, left)); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  read: " + error.Message); return null; }
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + ProviderFormatting.Hexdump(reply, 6));
                if (ParseTurboReply(reply) is int level) return level;
            }
            diagnostics.Add("  no info reply"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }

    private int? Query(byte[] path, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (dev.Read(ReadLength, 20).Length == 0) break;
                }
            }
            catch (Exception error) when (IsIo(error)) { }
            int written;
            try { token.ThrowIfCancellationRequested(); written = dev.Write(MakeRequest()); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
            if (written < 0) { diagnostics.Add($"  write refused ({written})"); return null; }
            for (int i = 0; i < 6; i++)
            {
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.Read(ReadLength, 120); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  read: " + error.Message); return null; }
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + ProviderFormatting.Hexdump(reply, 6));
                if (ParseReply(reply) is int level) return level;
            }
            diagnostics.Add("  no battery reply"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
