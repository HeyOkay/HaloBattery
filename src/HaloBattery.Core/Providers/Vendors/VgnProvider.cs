using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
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
/// A vendor class rather than a declarative definition: Python ignores a failing pre-write
/// drain, while the definition engine's drain aborts the exchange.</summary>
public sealed class VgnProvider : IDeviceProvider
{
    public const ushort Vid = 0x372e, Pid = 0x10bb;
    public const byte ReportId = 0x55, Command = 0x65;
    public const int ReportLength = 64, ReadLength = 32;
    public const string Key = "vgn:10bb", DeviceName = "VGN OMNISOUND";
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps? caps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];

    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public VgnProvider(IHidTransport transport, IGenericHidReportCaps? caps = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.caps = caps;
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

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || d.UsagePage != 0x000c || d.Usage != 0x0001) continue;
            var lengths = caps?.Get(d.Path);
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
            var d = Pick(infos);
            if (d is null) return [];
            diagnostics.Add($"[VGN OMNISOUND] pid={Pid:x4} iface={d.InterfaceNumber}");
            var level = Query(d.Path, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (level is null) return [];
            return [new(Key, DeviceName, level, false, true, "vgn", Kind: "headset", ChargingKnown: false)];
        }
        finally { gate.Release(); }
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
