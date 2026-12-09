using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/darkrim.py + tests/test_darkrim.py (Python #575). DARKRIM SHADOW headset on its
// 3654:6901 receiver: 64-byte unnumbered vendor mailbox on interface 3, usage FF02:0002.
// Frame: FE seq cmdLE type index count lengthLE payload CRC16 (CRC-16/CCITT-FALSE, big-endian).
// Only the battery GET (cmd 0x0010, request type 0x01, payload 01 00) is ever sent.
// Protocol and hardware evidence: BatteryHub 1.1.1 docs/darkrim.md (GPL-3.0-or-later;
// protocol reference only), from a hardware-tested 3654:6901 receiver.
public sealed class DarkrimProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3654, ProductId = 0x6901, UsagePage = 0xff02, Usage = 0x0002;
    public const int Interface = 3, ReportLength = 64, CmdBattery = 0x0010, TypeRequest = 0x01, TypeResponse = 0x02;
    public const double DeadlineSeconds = 0.8;
    public const int FlushTimeoutMs = 30, ReadTimeoutMs = 100;
    public const string Key = "darkrim:6901", ModelName = "DARKRIM SHADOW";
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int sequence;
    public string Name => "darkrim";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public DarkrimProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null, bool? nativeWriteErrorsAsNegative = null)
    {
        this.transport = transport;
        monotonic = monotonicSeconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    /// <summary>CRC-16/CCITT-FALSE, the variant the receiver uses.</summary>
    public static int Crc16(ReadOnlySpan<byte> data)
    {
        int crc = 0xffff;
        foreach (byte value in data)
        {
            crc ^= value << 8;
            for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) & 0xffff : (crc << 1) & 0xffff;
        }
        return crc;
    }

    /// <summary>The 64-byte wire report: report id 0, then the 13-byte GET frame.</summary>
    public static byte[] MakeRequest(int sequence, int info = 0x01)
    {
        byte[] frame = [0xfe, (byte)(sequence & 0x0f), CmdBattery & 0xff, CmdBattery >> 8, TypeRequest, 0x00, 0x01, 0x02, 0x00, (byte)info, 0x00];
        int check = Crc16(frame);
        var wire = new byte[1 + ReportLength];
        frame.CopyTo(wire, 1);
        wire[1 + frame.Length] = (byte)(check >> 8);
        wire[2 + frame.Length] = (byte)(check & 0xff);
        // Python: bytes([0x00]) + body + bytes(REPORT_LEN - len(body)) = 1 + 64 bytes.
        return wire;
    }

    /// <summary>(percent, charging) from a response to this sequence, or null.</summary>
    public static (int Level, bool Charging)? ParseReply(ReadOnlySpan<byte> response, int sequence)
    {
        if (response.IsEmpty) return null;
        var b = response;
        if (b.Length == ReportLength + 1 && b[0] == 0x00) b = b[1..];
        if (b.Length < 14) return null;
        if (b[0] != 0xfe || b[1] != (sequence & 0x0f) || b[2] != (CmdBattery & 0xff) || b[3] != 0) return null;
        if (b[4] != TypeResponse || b[5] != 0x00 || b[6] is not (0x00 or 0x01)) return null;
        int length = b[7] | (b[8] << 8);
        if (length < 3 || 9 + length + 2 > b.Length) return null;
        var payload = b.Slice(9, length);
        int stored = (b[9 + length] << 8) | b[9 + length + 1];
        if (Crc16(b[..(9 + length)]) != stored) return null;
        if (payload.Length != 3 || payload[0] != 0x01 || payload[1] != 0x01) return null;
        int raw = payload[2], level = raw & 0x7f;
        if (level > 100) return null;
        return (level, (raw & 0x80) != 0);
    }

    public static HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos) =>
        infos.FirstOrDefault(d => d.InterfaceNumber == Interface && d.UsagePage == UsagePage && d.Usage == Usage);

    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;

    private int NextSequence() { sequence = sequence % 15 + 1; return sequence; }

    private (int Level, bool Charging)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (e is IOException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
        int seq = NextSequence();
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (dev.Read(ReportLength, FlushTimeoutMs).Length == 0) break; }
            token.ThrowIfCancellationRequested();
            try { dev.Write(MakeRequest(seq)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            double deadline = monotonic() + DeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); byte[] r;
                try { r = dev.Read(ReportLength, ReadTimeoutMs); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("  read: " + e.Message); return null; }
                token.ThrowIfCancellationRequested();
                if (r.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(r, 16));
                if (ParseReply(r, seq) is { } parsed) return parsed;
            }
            diagnostics.Add("  no matching battery response");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { try { dev.Dispose(); } catch { } }
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { cancellationToken.ThrowIfCancellationRequested(); var result = Poll(cancellationToken); cancellationToken.ThrowIfCancellationRequested(); return result; }
        finally { gate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var mine = infos.Where(d => d.ProductId == ProductId).ToArray();
        if (mine.Length == 0) return [];
        if (Pick(mine) is not { } d)
        {
            diagnostics.Add($"[DARKRIM] no interface {Interface} FF02:0002 collection among {mine.Length}; not queried");
            return [];
        }
        diagnostics.Add($"[DARKRIM] iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
        if (Query(d.Path, token) is not { } parsed) return [];
        return [new(Key, ModelName, parsed.Level, parsed.Charging, true, Name, Kind: "headset")];
    }
}
