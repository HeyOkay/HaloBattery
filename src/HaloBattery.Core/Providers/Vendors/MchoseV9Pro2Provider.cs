using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>MCHOSE V9 Pro 2 on its 2.4 GHz dongle 3837:6011 (usage FF07:0222, 63-byte payloads
/// behind report id 55). A read-only request asks for the battery:
///     write  55 AA 01 00 01 00 01 0B 00 ...
///     read   55 AA 01 &lt;flags&gt; &lt;len&gt; 00 01 0B &lt;body...&gt; &lt;checksum&gt;
/// After the report id: start AA, version 01, flags (bit 0 = XOR checksum), length, message
/// type 00 01 (reply) or 00 04 (notification, sub-command 22), then the sub-command. The body
/// starts with a presence byte (0 = headset off or asleep), then charging &lt;&lt; 7 | percent.
/// Separate from MchoseV9Provider (C-Media 291D:385D), which never claims VID 3837; only
/// 3837:6011 is claimed here (the R9 shares the protocol but is untested).
/// Source: providers/mchose_v9pro2.py and tests/test_bh_batch5.py (Python #582, 995a106e),
/// from BatteryHub 1.1.1 src/drivers/mchose_headset.cpp (GPL-3.0-or-later; protocol reference
/// only); the frame check is providers/mchose.py audio_checksum_ok (MchoseProvider.AudioChecksumOk).</summary>
public sealed class MchoseV9Pro2Provider : IDeviceProvider
{
    public const ushort Vid = 0x3837, Pid = 0x6011;
    public const byte ReportId = 0x55, Start = 0xaa, Version = 0x01, SubRead = 0x0b, SubNotify = 0x22;
    public const int ReportLength = 64, TimeoutMilliseconds = 1000;
    public const string Key = "mchose:v9pro2", DeviceName = "MCHOSE V9 Pro 2";
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps? caps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public MchoseV9Pro2Provider(IHidTransport transport, IGenericHidReportCaps? caps = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.caps = caps;
    }

    public string Name => "mchose_v9pro2";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static byte[] MakeRequest()
    {
        var request = new byte[ReportLength];
        new byte[] { ReportId, Start, Version, 0x00, 0x01, 0x00, 0x01, SubRead, 0x00 }.CopyTo(request, 0);
        return request;
    }

    /// <summary>(false, 0, false) when the headset is off, (true, percent, charging) for a
    /// level, or null.</summary>
    public static (bool On, int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> report)
    {
        if (report.Length < 9 || report[0] != ReportId) return null;
        var f = report[1..];
        if (f[0] != Start || f[1] != Version || f[4] != 0x00) return null;
        bool reply = f[5] == 0x01 && f[6] == SubRead;
        bool notify = f[5] == 0x04 && f[6] == SubNotify;
        if (!reply && !notify) return null;
        // length counts the sub-command and body; the checksum byte follows them
        // (the same AA frame check providers/mchose.py uses for M HUB's audio path)
        if (f[3] < 3 || !MchoseProvider.AudioChecksumOk(f)) return null;
        var body = f[7..];
        if (body[0] == 0) return (false, 0, false);
        int level = body[1] & 0x7f;
        if (level > 100) return null;
        return (true, level, (body[1] & 0x80) != 0);
    }

    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private static int? Known(int? length) => length is > 0 ? length : null;

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || d.UsagePage != 0xff07 || d.Usage != 0x0222) continue;
            var lengths = caps?.Get(d.Path);
            if ((Known(lengths?.Input) ?? ReportLength) < ReportLength || (Known(lengths?.Output) ?? ReportLength) < ReportLength) continue;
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
            var d = Pick(infos);
            if (d is null) return [];
            diagnostics.Add($"[MCHOSE V9 Pro 2] pid={Pid:x4} iface={d.InterfaceNumber}");
            var parsed = Query(d.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (parsed is null) return [];
            var (on, level, charging) = parsed.Value;
            if (!on) return [new(Key, DeviceName, null, false, false, "mchose", Kind: "headset", ChargingKnown: true)];
            return [new(Key, DeviceName, level, charging, true, "mchose", Kind: "headset")];
        }
        finally { gate.Release(); }
    }

    private (bool On, int Level, bool Charging)? Query(byte[] path, CancellationToken token)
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
                    if (dev.Read(ReportLength, 20).Length == 0) break;
                }
            }
            catch (Exception error) when (IsIo(error)) { }
            int written;
            try { token.ThrowIfCancellationRequested(); written = dev.Write(MakeRequest()); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write: " + error.Message); return null; }
            if (written < 0) { diagnostics.Add($"  write refused ({written})"); return null; }
            for (int remaining = TimeoutMilliseconds; remaining > 0; remaining -= 200)
            {
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.Read(ReportLength, Math.Min(remaining, 200)); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  read: " + error.Message); return null; }
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + ProviderFormatting.Hexdump(reply, 12));
                if (ParseReply(reply) is { } parsed) return parsed;
            }
            diagnostics.Add("  no battery reply"); return null;
        }
        finally { try { dev.Dispose(); } catch (Exception) { } }
    }
}
