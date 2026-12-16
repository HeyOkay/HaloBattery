using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// AULA HERO 68 Air on the "8K Wireless Receiver" 372E:106C. Clean-room port (protocol reference
// only, no code copied) of the HERO part of BatteryHub 1.1.4 src/drivers/aula.cpp at commit
// 1f964ae1 (GPL-3.0); BatteryHub took it from a USB capture of AULA Hub and lists the HERO 68 Air
// as tested on real hardware. Halo has not tested it.
//   collection  FF60:0061 (interface 2), reports of at least 20 bytes
//   frame       09 66 <c2> <c3> <c4> <14 payload bytes> <sum>: report id 09, magic 66; the low 7 bits
//               of byte 3 are the frame index 1..5, of byte 4 the type (0E data, 00 ack, 08 host
//               trailer, 07 keyboard trailer); the top bits of bytes 2, 3, 4 carry a 3-bit counter
//               that advances with every frame a side sends; byte 2's low bits are 05.
//   data        byte 19 = sum of bytes 1..18 (low byte)
//   trailer     host: byte 12 = FF - sum of the 56 message bytes, byte 13 = sum of bytes 1..12
//   ack         bytes 2..4 of the acknowledged frame with the type cleared, byte 5 = sum of bytes 1..4
// A message is four data frames (56 bytes) and a trailer; each frame is sent only after the other
// side acknowledged the previous one (resent after 150 ms), and the keyboard's frames are
// acknowledged the same way. Battery request message 09 87 00 00 01 00 ..; the keyboard replies
// 87 00 00 01 00 02 <level> <flags> (flags 10 = charging) and may push FE 05 <level> <flags> itself.
// The whole exchange has one 1 s deadline. Nothing else is sent; the request is read-only.
// The flags byte follows OpenMouse-Project/keyboard-protocol src/aula/index.ts and src/aula/transport.ts @53c81135
// (AGPL-3.0, facts only), which tested the 87 00 read on a HERO 68 XS over this receiver: any bit of the high
// nibble means charging, any bit of the low nibble means full (shown as charging and full).
// The same keyboard on its USB cable (372E:103E, same FF60:0061 collection on interface 2, per that source's
// docs/aula-support.md, hardware-tested there) takes the same V3 message unfragmented: one 64-byte report
// 09 87 00 00 01 00 00 .. <sum> whose last byte is FF - sum of bytes 0..62, answered by 09 87 00 00 01 00 02
// <level> <flags> .. <sum> (or a pushed 09 FE 05 <level> <flags>). The cable keeps its own icon and is asked
// next to the receiver, never instead of it.
// A silent keyboard keeps its last level greyed as asleep, tied to the receiver collection it was read
// from: a successful enumeration without that path (receiver gone or another one in its place) drops it.
public sealed class AulaHeroProvider : IDeviceProvider
{
    public const ushort VendorId = 0x372e, ProductId = 0x106c;
    public const int FrameLength = 20, DeadlineMs = 1000, ResendMs = 150;
    public const double AsleepKeepSeconds = 1800;
    public const string Key = "aula:372e:106c", DisplayName = "AULA HERO 68 Air";
    public const ushort CableProductId = 0x103e;
    public const int CableReportLength = 64;
    public const string CableKey = "aula:372e:103e", CableName = "AULA HERO 68 XS";
    public const byte ReportId = 0x09, Magic = 0x66, TypeData = 0x0e, TypeAck = 0x00, TypeHostTrailer = 0x08, TypeKeyboardTrailer = 0x07;

    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When, byte[] Path)? last;
    public string Name => "aula";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public AulaHeroProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte Sum(ReadOnlySpan<byte> bytes) { int s = 0; foreach (byte b in bytes) s += b; return (byte)s; }

    public static byte[] BatteryMessage() { var m = new byte[56]; m[0] = 0x09; m[1] = 0x87; m[4] = 0x01; return m; }

    public static byte[] Header(int counter, int index, byte type)
    {
        var f = new byte[FrameLength]; f[0] = ReportId; f[1] = Magic;
        f[2] = (byte)(0x05 | ((counter & 4) != 0 ? 0x80 : 0)); f[3] = (byte)(index | ((counter & 2) != 0 ? 0x80 : 0)); f[4] = (byte)(type | ((counter & 1) != 0 ? 0x80 : 0));
        return f;
    }

    public static byte[] DataFrame(int counter, int index, ReadOnlySpan<byte> message)
    {
        var f = Header(counter, index, TypeData);
        message.Slice((index - 1) * 14, 14).CopyTo(f.AsSpan(5));
        f[19] = Sum(f.AsSpan(1, 18));
        return f;
    }

    public static byte[] HostTrailer(int counter, ReadOnlySpan<byte> message)
    {
        var f = Header(counter, 5, TypeHostTrailer);
        f[12] = (byte)(0xff - Sum(message)); f[13] = Sum(f.AsSpan(1, 12));
        return f;
    }

    public static byte[] Ack(ReadOnlySpan<byte> frame)
    {
        var f = new byte[FrameLength]; f[0] = ReportId; f[1] = Magic; f[2] = frame[2]; f[3] = frame[3]; f[4] = (byte)(frame[4] & 0x80);
        f[5] = Sum(f.AsSpan(1, 4));
        return f;
    }

    public static (bool Charging, bool Full) PowerState(int flags)
    { bool full = (flags & 0x0f) != 0; return ((flags & 0xf0) != 0 || full, full); }

    public static byte[] CableRequest()
    {
        var r = new byte[CableReportLength]; r[0] = ReportId; r[1] = 0x87; r[4] = 0x01;
        r[^1] = (byte)(0xff - Sum(r.AsSpan(0, CableReportLength - 1)));
        return r;
    }

    public static bool CableChecksumOk(ReadOnlySpan<byte> r) =>
        r.Length >= CableReportLength && r[0] == ReportId && r[CableReportLength - 1] == (byte)(0xff - Sum(r[..(CableReportLength - 1)]));

    public static bool IsAckFor(ReadOnlySpan<byte> r, ReadOnlySpan<byte> sent) =>
        r.Length >= 6 && r[0] == ReportId && r[1] == Magic && (r[4] & 0x7f) == TypeAck && r[2] == sent[2] && r[3] == sent[3]
        && (r[4] & 0x80) == (sent[4] & 0x80) && r[5] == Sum(r.Slice(1, 4));

    private sealed class Link(AulaHeroProvider owner, IHidDevice device, double deadline, CancellationToken token)
    {
        public int Level = -1, Flags = -1;
        private bool inReply, replyDone;

        private int Remaining() => (int)Math.Max(0, Math.Ceiling((deadline - owner.monotonic()) * 1000));

        private void Write(byte[] frame) => BatteryHubHid.Write(device, frame, owner.nativeWriteErrorsAsNegative);

        public bool SendMessage(byte[] message)
        {
            int counter = 1;
            for (int index = 1; index <= 4; index++, counter = (counter + 1) & 7)
                if (!SendFrame(DataFrame(counter, index, message))) return false;
            return SendFrame(HostTrailer(counter, message));
        }

        private bool SendFrame(byte[] frame)
        {
            while (Remaining() > 0)
            {
                token.ThrowIfCancellationRequested();
                if (BatteryHubHid.Write(device, frame, owner.nativeWriteErrorsAsNegative) < 0) return false;
                double resendAt = owner.monotonic() + ResendMs / 1000.0;
                while (true)
                {
                    int wait = (int)Math.Min(Math.Ceiling((resendAt - owner.monotonic()) * 1000), Remaining());
                    if (wait <= 0) break;
                    if (ReadFrame(wait) is not { } r) break;
                    if (IsAckFor(r, frame)) return true;
                }
            }
            return false;
        }

        public bool WaitForBattery()
        {
            while (!(Level >= 0 && replyDone))
            {
                int wait = Remaining();
                if (wait <= 0 || ReadFrame(wait) is null) break;
            }
            return Level >= 0;
        }

        // One HERO frame within `wait` ms (acknowledging the keyboard's data and trailer frames), or null.
        private byte[]? ReadFrame(int wait)
        {
            double until = owner.monotonic() + wait / 1000.0;
            for (int reads = 0; reads < 64; reads++)
            {
                int left = (int)Math.Ceiling((until - owner.monotonic()) * 1000);
                if (left <= 0) return null;
                token.ThrowIfCancellationRequested(); var r = device.Read(FrameLength, left); token.ThrowIfCancellationRequested();
                if (r.Length == 0) return null;
                if (r.Length < FrameLength || r[0] != ReportId || r[1] != Magic) continue;
                int type = r[4] & 0x7f;
                if (type == TypeData)
                {
                    if (r[19] != Sum(r.AsSpan(1, 18))) continue;   // damaged: not acknowledged, the keyboard resends
                    Write(Ack(r));
                    if ((r[3] & 0x7f) == 1) Inspect(r);
                }
                else if (type == TypeKeyboardTrailer)
                {
                    Write(Ack(r));
                    if (inReply) replyDone = true;
                    inReply = false;
                }
                return r;
            }
            return null;
        }

        private void Inspect(byte[] r)
        {
            inReply = false;
            if (r[5] == 0x87 && r[11] is >= 1 and <= 100) { Level = r[11]; Flags = r[12]; inReply = true; }
            else if (r[5] == 0xfe && r[6] == 0x05 && r[7] is >= 1 and <= 100 && Level < 0) { Level = r[7]; Flags = r[8]; }
        }
    }

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        finally { gate.Release(); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);

    private (int Level, bool Charging, bool Full)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            var link = new Link(this, device, monotonic() + DeadlineMs / 1000.0, token);
            if (!link.SendMessage(BatteryMessage())) { diagnostics.Add("  request not acknowledged"); return null; }
            if (!link.WaitForBattery()) { diagnostics.Add("  no battery reply"); return null; }
            diagnostics.Add($"  battery -> {link.Level}% flags={link.Flags:x2}");
            var power = PowerState(Math.Max(0, link.Flags));
            return (link.Level, power.Charging, power.Full);
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    // One 64-byte request and reply on the cable within the same 1 s deadline; a pushed FE 05 counts only
    // when no reply arrives. A report whose checksum does not match is ignored.
    private (int Level, bool Charging, bool Full)? QueryCable(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  cable open: " + e.Message); return null; }
        try
        {
            if (BatteryHubHid.Write(device, CableRequest(), nativeWriteErrorsAsNegative) < 0) { diagnostics.Add("  cable request refused"); return null; }
            double deadline = monotonic() + DeadlineMs / 1000.0;
            (int Level, int Flags)? pushed = null;
            for (int reads = 0; reads < 64; reads++)
            {
                int left = (int)Math.Ceiling((deadline - monotonic()) * 1000);
                if (left <= 0) break;
                token.ThrowIfCancellationRequested(); var r = device.Read(CableReportLength, left); token.ThrowIfCancellationRequested();
                if (r.Length == 0) break;
                if (!CableChecksumOk(r)) continue;
                if (r[1] == 0x87 && r[2] == 0x00 && r[4] == 0x01 && r[5] == 0x00 && r[7] is >= 1 and <= 100)
                {
                    diagnostics.Add($"  cable battery -> {r[7]}% flags={r[8]:x2}");
                    var power = PowerState(r[8]);
                    return (r[7], power.Charging, power.Full);
                }
                if (r[1] == 0xfe && r[2] == 0x05 && r[3] is >= 1 and <= 100) pushed ??= (r[3], r[4]);
            }
            if (pushed is { } p)
            {
                diagnostics.Add($"  cable pushed battery -> {p.Level}% flags={p.Flags:x2}");
                var power = PowerState(p.Flags);
                return (p.Level, power.Charging, power.Full);
            }
            diagnostics.Add("  cable: no battery reply"); return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  cable query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>();
        if (Receiver(infos, token) is { } receiver) output.Add(receiver);
        var cable = infos.FirstOrDefault(d => d.ProductId == CableProductId && d.UsagePage == 0xff60 && d.Usage == 0x61
            && BatteryHubHid.Fits(caps, d, HidReportField.Output, CableReportLength, token) && BatteryHubHid.Fits(caps, d, HidReportField.Input, CableReportLength, token));
        if (cable is not null)
        {
            diagnostics.Add($"[AULA HERO cable] iface={cable.InterfaceNumber}");
            if (QueryCable(cable.Path, token) is { } wired)
                output.Add(new(CableKey, CableName, wired.Level, wired.Charging, true, Name, Kind: "keyboard", Via: "USB cable", Full: wired.Full));
        }
        return output;
    }

    private DeviceStatus? Receiver(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var mine = infos.Where(d => d.ProductId == ProductId && d.UsagePage == 0xff60 && d.Usage == 0x61
            && BatteryHubHid.Fits(caps, d, HidReportField.Output, FrameLength, token) && BatteryHubHid.Fits(caps, d, HidReportField.Input, FrameLength, token)).ToArray();
        if (mine.Length == 0) { last = null; return null; }
        if (last is { } held && !mine.Any(d => held.Path.AsSpan().SequenceEqual(d.Path))) { last = null; diagnostics.Add("[AULA HERO] receiver at another path: held level dropped"); }
        foreach (var d in mine)
        {
            diagnostics.Add($"[AULA HERO] iface={d.InterfaceNumber}");
            if (Query(d.Path, token) is not { } reading) continue;
            last = (reading.Level, monotonic(), d.Path.ToArray());
            return new(Key, DisplayName, reading.Level, reading.Charging, true, Name, Kind: "keyboard", Via: "2.4 GHz receiver", Full: reading.Full);
        }
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return new(Key, DisplayName, old.Level, false, false, Name, Kind: "keyboard", Via: "2.4 GHz receiver", WakeOnInput: true, ChargingKnown: false, Asleep: true);
        last = null;
        return null;
    }
}
