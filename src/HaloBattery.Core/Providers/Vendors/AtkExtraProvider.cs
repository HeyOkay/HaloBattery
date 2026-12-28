using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/atk_extra.py + tests/test_atk_extra.py (Python #575). ATK devices with their own
// transports, separate from the Compx/Pulsar mice:
//  * 8K Nano dongle (373b:1178, FF10:0001): feature 00 82 (GetConfigData); input reply 0x82,
//    byte 9 = link state (0 = no mouse), byte 8 = level bits 0..6 + charging bit 7.
//  * Mercury I / M1 (373b:107c, FF22:0001 &mi_00&col02): feature mailbox aa 01 hello, then
//    two 32-bit reads (0100fe94 pointer must be 0100fe5c, then 0100fe78 capacity). No charging.
//  * Z87 (373b:1012, FF1C:0092, product "ATK Z87 Dongle"): 04 seqLE 1a; reply byte 8 =
//    percent, byte 9 = 0/1/2 (1 or 2 = charging).
//  * A98 Pro receiver (373b:1152, interface 3 FF60:0061): 33-byte report 00 02 96 24, reply
//    02 96 24 <percent> <0 = on battery>. An echoed request reads as level 0 and is refused.
//    An idle keyboard answered after up to 0.96 s on hardware, so the read waits longer than its sources do.
//    Sources: the ATK HUB USB capture and replay by an A98 Pro owner in
//    ferloom/Wireless-Device-Battery-Monitor issue #581 (request, reply, level), and
//    MoFeng2223/BrimDeck src/BrimDeck.Core/Brands/AtkOfficial.cs @5b2deaef (HfdRequest /
//    HfdBattery, Apache-2.0, facts only), which adds the charging byte. No code is copied.
// Protocol and evidence of the first three: BatteryHub 1.1.1 src/drivers/atk_bitmouse.cpp, atk_mercury.cpp and
// atk_keyboard.cpp (GPL-3.0-or-later; protocol reference only); Mercury from Joule PR #79.
public sealed class AtkExtraProvider : IDeviceProvider
{
    public const ushort VendorId = 0x373b, NanoProductId = 0x1178, MercuryProductId = 0x107c, Z87ProductId = 0x1012, A98ProProductId = 0x1152;
    public const double NanoDeadlineSeconds = 0.7, MercurySettleSeconds = 0.3, Z87DeadlineSeconds = 1.0, A98ProDeadlineSeconds = 2.0, A98ProAsleepKeepSeconds = 1800;
    public const uint MercuryPointer = 0x0100fe94, MercuryExpected = 0x0100fe5c, MercuryCapacity = 0x0100fe78;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private int z87Sequence;
    private (int Level, double When, byte[] Path)? a98ProLast;
    public string Name => "atk_extra";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AtkExtraProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null, bool? nativeWriteErrorsAsNegative = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock();
        monotonic = monotonicSeconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static ReadOnlySpan<byte> Payload(ReadOnlySpan<byte> report) =>
        report.Length > 1 && report[0] == 0x00 ? report[1..] : report;

    public static (int Level, bool Charging)? ParseNano(ReadOnlySpan<byte> report)
    {
        report = Payload(report);
        if (report.Length < 11 || report[0] != 0x82) return null;
        if (report[9] == 0) return null;   // no mouse linked: off or asleep
        int raw = report[8], level = raw & 0x7f;
        if (level is < 1 or > 100) return null;
        return (level, (raw & 0x80) != 0);
    }

    public static (int Level, bool Charging)? ParseZ87(ReadOnlySpan<byte> report, int sequence)
    {
        report = Payload(report);
        if (report.Length < 10) return null;
        if (report[0] != 0x04 || report[1] != (sequence & 0xff) || report[2] != (sequence >> 8)) return null;
        if (report[3] == 0xff) return null;   // sleeping keyboard
        if (report[3] != 0x1a || report[5] != 0 || report[6] != 0 || report[8] > 100) return null;
        if (report[9] > 2) return null;
        return (report[8], report[9] is 1 or 2);
    }

    public static (int Level, bool Charging)? ParseA98Pro(ReadOnlySpan<byte> report)
    {
        report = Payload(report);
        if (report.Length < 5 || report[0] != 0x02 || report[1] != 0x96 || report[2] != 0x24) return null;
        return report[3] is >= 1 and <= 100 ? (report[3], report[4] != 0) : null;
    }

    public static byte[] MakeA98ProRequest() { var r = new byte[33]; r[1] = 0x02; r[2] = 0x96; r[3] = 0x24; return r; }

    /// <summary>A Mercury firmware hello, used only to prove the mailbox answered.</summary>
    public static bool ParseMercury(ReadOnlySpan<byte> reply)
    {
        if (reply.Length < 6 || reply[0] != 0xaa || reply[1] != 0x01) return false;
        var version = reply[2..6];
        return version.SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0x07]) || version.SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0x01, 0x03]);
    }

    public static byte[] MakeMercuryHello() { var r = new byte[64]; r[0] = 0xaa; r[1] = 0x01; return r; }

    public static byte[] MakeMercuryMemoryRequest(uint address)
    {
        var r = new byte[64]; r[0] = 0xaa; r[1] = 0x03; r[3] = 0x01; r[4] = 0x04;
        r[5] = (byte)(address >> 24); r[6] = (byte)(address >> 16); r[7] = (byte)(address >> 8); r[8] = (byte)address;
        return r;
    }

    public static byte[] MakeZ87Request(int sequence)
    {
        var r = new byte[1 + 64]; r[1] = 0x04; r[2] = (byte)(sequence & 0xff); r[3] = (byte)(sequence >> 8); r[4] = 0x1a;
        return r;   // Python: bytes([0x00]) + 64-byte request
    }

    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static readonly int[] FeatureLengths = [64, 65];

    private async Task<byte[]?> Feature(IHidDevice dev, byte[] request, CancellationToken token, byte reportId = 0xaa)
    {
        try { dev.SendFeatureReport(request); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { }
        catch (Exception e) when (IsIo(e)) { return null; }
        token.ThrowIfCancellationRequested();
        await clock.DelayAsync(TimeSpan.FromSeconds(MercurySettleSeconds), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        foreach (int length in FeatureLengths)
        {
            byte[] reply;
            try { reply = dev.GetFeatureReport(reportId, length); }
            catch (Exception e) when (IsIo(e)) { continue; }
            token.ThrowIfCancellationRequested();
            if (reply.Length != 0) return reply;
        }
        return null;
    }

    private async Task<uint?> MemoryValue(IHidDevice dev, uint address, CancellationToken token)
    {
        var reply = await Feature(dev, MakeMercuryMemoryRequest(address), token).ConfigureAwait(false);
        if (reply is null || reply.Length < 7) return null;
        if (reply[0] != 0xaa || reply[1] != 0x03 || reply[2] != 0x04) return null;
        return (uint)(reply[3] | (reply[4] << 8) | (reply[5] << 16) | (reply[6] << 24));
    }

    public async Task<int?> ReadMercuryAsync(byte[] path, CancellationToken token = default)
    {
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { return null; }
        try
        {
            var hello = await Feature(dev, MakeMercuryHello(), token).ConfigureAwait(false);
            if (hello is null || !ParseMercury(hello)) return null;
            if (await MemoryValue(dev, MercuryPointer, token).ConfigureAwait(false) != MercuryExpected) return null;
            var level = await MemoryValue(dev, MercuryCapacity, token).ConfigureAwait(false);
            return level is uint value && value <= 100 ? (int)value : null;
        }
        finally { try { dev.Dispose(); } catch { } }
    }

    private DeviceStatus? Nano(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var d = infos.FirstOrDefault(x => x.ProductId == NanoProductId && x.UsagePage == 0xff10 && x.Usage == 0x0001);
        if (d is null) return null;
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested();
            try { dev.SendFeatureReport([0x00, 0x82, 0, 0, 0, 0, 0, 0, 0]); }
            catch (IOException) when (nativeWriteErrorsAsNegative) { }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("[ATK Nano] feature send: " + e.Message); return null; }
            double deadline = monotonic() + NanoDeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(64, 100); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("[ATK Nano] reply: " + VendorHid.Hex(reply, 14));
                if (ParseNano(reply) is { } parsed)
                    return new("atk:nano8k:1178", "ATK 8K Nano mouse", parsed.Level, parsed.Charging, true, Name, Kind: "mouse");
            }
            diagnostics.Add("[ATK Nano] no config reply");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("[ATK Nano] query: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }

    public static bool IsMercuryCollection(HidDeviceInfo d) =>
        d.ProductId == MercuryProductId && d.UsagePage == 0xff22 && d.Usage == 0x0001 &&
        Encoding.Latin1.GetString(d.Path).ToLowerInvariant().Contains("&mi_00&col02", StringComparison.Ordinal);

    private async Task<DeviceStatus?> Mercury(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var d = infos.FirstOrDefault(IsMercuryCollection);
        if (d is null) return null;
        if (await ReadMercuryAsync(d.Path, token).ConfigureAwait(false) is not int level)
        {
            diagnostics.Add("[ATK Mercury] mailbox did not answer");
            return null;
        }
        return new("atk:mercury:107c", "ATK Mercury I / M1", level, false, true, Name, Kind: "headset", ChargingKnown: false);
    }

    private DeviceStatus? Z87(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var d = infos.FirstOrDefault(x => x.ProductId == Z87ProductId && x.UsagePage == 0xff1c && x.Usage == 0x0092 &&
            KeyboardReceiverIdentity.Strip(x.Product ?? "") == "ATK Z87 Dongle");
        if (d is null) return null;
        z87Sequence = z87Sequence % 0xffff + 1;
        int seq = z87Sequence;
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (dev.Read(64, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested();
            try { dev.Write(MakeZ87Request(seq)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            double deadline = monotonic() + Z87DeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(64, 100); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("[ATK Z87] reply: " + VendorHid.Hex(reply, 12));
                if (ParseZ87(reply, seq) is { } parsed)
                    return new("atk:z87:1012", "ATK Z87", parsed.Level, parsed.Charging, true, Name, Kind: "keyboard");
            }
            diagnostics.Add("[ATK Z87] no battery reply");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("[ATK Z87] query: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }

    private (int Level, bool Charging)? ReadA98Pro(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try { dev.Write(MakeA98ProRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            double deadline = monotonic() + A98ProDeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(33, 100); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("[ATK A98 Pro] reply: " + VendorHid.Hex(reply, 8));
                if (ParseA98Pro(reply) is { } parsed) return parsed;
            }
            diagnostics.Add("[ATK A98 Pro] no battery reply");
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("[ATK A98 Pro] query: " + e.Message); }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
        return null;
    }

    // A silent receiver keeps the last level greyed as asleep, but only for the receiver it was read from.
    // Diagnostics name both outcomes (#918 review), like the Cherry MX-LP and Aula Hero readers.
    private DeviceStatus? A98Pro(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var d = infos.FirstOrDefault(x => x.ProductId == A98ProProductId && x.InterfaceNumber == 3 && x.UsagePage == 0xff60 && x.Usage == 0x0061);
        if (a98ProLast is { } held && (d is null || !held.Path.AsSpan().SequenceEqual(d.Path)))
        {
            a98ProLast = null; diagnostics.Add("[ATK A98 Pro] the receiver of the held level is gone or moved: dropped");
        }
        if (d is null) return null;
        const string key = "atk:a98pro:1152", name = "ATK A98 Pro", via = "2.4 GHz receiver";
        if (ReadA98Pro(d.Path, token) is { } fresh)
        {
            a98ProLast = (fresh.Level, monotonic(), d.Path.ToArray());
            return new(key, name, fresh.Level, fresh.Charging, true, Name, Kind: "keyboard", Via: via);
        }
        if (a98ProLast is { } last)
        {
            double age = monotonic() - last.When;
            if (age <= A98ProAsleepKeepSeconds)
            {
                diagnostics.Add($"[ATK A98 Pro] held {last.Level}% greyed as asleep (read {(long)Math.Round(age)} s ago)");
                return new(key, name, last.Level, false, false, Name, Kind: "keyboard", Via: via, WakeOnInput: true, ChargingKnown: false, Asleep: true);
            }
            diagnostics.Add($"[ATK A98 Pro] held {last.Level}% is {(long)Math.Round(age)} s old, over the 30-minute hold: dropped");
        }
        a98ProLast = null;
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            var output = new List<DeviceStatus>();
            if (Nano(infos, cancellationToken) is { } nano) output.Add(nano);
            if (await Mercury(infos, cancellationToken).ConfigureAwait(false) is { } mercury) output.Add(mercury);
            if (Z87(infos, cancellationToken) is { } z87) output.Add(z87);
            if (A98Pro(infos, cancellationToken) is { } a98Pro) output.Add(a98Pro);
            cancellationToken.ThrowIfCancellationRequested();
            return output;
        }
        finally { gate.Release(); }
    }
}
