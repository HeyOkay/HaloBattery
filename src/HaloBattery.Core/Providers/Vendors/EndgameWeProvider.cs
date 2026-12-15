using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/endgame_we.py; okms/xm2we-linux PROTOCOL.md Framing/Battery and
// xm2we frame/query/battery. 3367:1961 receiver, separate FF02:2 feature sender and
// FF01:0 input of the SAME device. Source is stateless and imports no CompX.
// The XM2we / OP1we on its USB cable (3367:1960) takes the same feature request and
// report-9 reply: qu1ncky/BatteryTray src/providers/oem_mouse.rs @0d0cb99 (MIT) lists it
// as the receiver's cable row, asked for the level only (no link query: the mouse is the
// device itself). Unverified there and in Halo. Its own key (path hash), never folded
// into the receiver's icon.
public sealed class EndgameWeProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3367, ProductId = 0x1961, CableProductId = 0x1960;
    public const int BatteryCommand = 4, LinkCommand = 3;
    public const double TimeoutSeconds = .4;
    private readonly IHidTransport transport;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "endgame_we";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public EndgameWeProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null)
    { this.transport = transport; sessions = AuroraHidBackend.Sessions(transport); monotonic = monotonicSeconds ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency); }
    public static byte[] ReceiverPath(ReadOnlySpan<byte> path)
    {
        byte[] lower = path.ToArray(); for (int i = 0; i < lower.Length; i++) if (lower[i] is >= 65 and <= 90) lower[i] += 32;
        string text = Encoding.Latin1.GetString(lower); var parts = text.Split('#');
        static bool Hex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f';
        static bool ColAt(string s, int i) => i + 6 <= s.Length && s.AsSpan(i, 4).SequenceEqual("&col") && Hex(s[i + 4]) && Hex(s[i + 5]);
        // Python regex$ also matches immediately before ONE final LF, which
        // must remain in the byte path after either anchored substitution.
        static int DollarEnd(string s) => s.EndsWith('\n') ? s.Length - 1 : s.Length;
        int hardwareEnd = parts.Length >= 2 ? DollarEnd(parts[1]) : 0;
        if (parts.Length >= 4 && hardwareEnd >= 6 && ColAt(parts[1], hardwareEnd - 6))
        {
            parts[1] = parts[1][..(hardwareEnd - 6)] + parts[1][hardwareEnd..]; string instance = parts[2]; int instanceEnd = DollarEnd(instance);
            if (instanceEnd >= 5 && instance[instanceEnd - 5] == '&' && instance.AsSpan(instanceEnd - 4, 4).ToArray().All(Hex)) parts[2] = instance[..(instanceEnd - 5)] + instance[instanceEnd..];
            return Encoding.Latin1.GetBytes(string.Join('#', parts));
        }
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length;) { if (ColAt(text, i)) i += 6; else result.Append(text[i++]); }
        return Encoding.Latin1.GetBytes(result.ToString());
    }
    public static byte[] QueryFrame(int opcode)
    {
        if (opcode is not (BatteryCommand or LinkCommand)) throw new ArgumentException("Only battery and link queries are allowed");
        var data = new byte[17]; data[0] = 8; data[1] = (byte)opcode; data[16] = (byte)((0x55 - 8 - opcode) & 255); return data;
    }
    public static byte[]? ReplyPayload(ReadOnlySpan<byte> data, int opcode)
    {
        if (data.Length != 17 || data[0] != 9 || data[1] != opcode || data[2] != 0 || data[3] != 0 || data[4] != 0 || data[5] is < 1 or > 10) return null;
        int sum = 0; foreach (byte value in data) sum += value; if ((sum & 255) != 0x55) return null; return data.Slice(6, data[5]).ToArray();
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    public Task<byte[]?> QueryAsync(IHyperXSession sender, IHyperXSession reader, int opcode, CancellationToken cancellationToken = default) => Guarded(() => Query(sender, reader, opcode, cancellationToken), cancellationToken);
    private byte[]? Query(IHyperXSession sender, IHyperXSession reader, int opcode, CancellationToken token)
    {
        byte[] frame = QueryFrame(opcode); diagnostics.Add($"  query {opcode:x2}: sending status request"); int sent;
        token.ThrowIfCancellationRequested();
        try { sent = sender.SendFeatureReport(frame); } catch (IOException e) { diagnostics.Add($"  query {opcode:x2}: send failed: {e.Message}"); return null; }
        token.ThrowIfCancellationRequested(); if (sent != frame.Length) { diagnostics.Add($"  query {opcode:x2}: short send"); return null; }
        double deadline = monotonic() + TimeoutSeconds;
        while (monotonic() < deadline)
        {
            token.ThrowIfCancellationRequested(); int remaining = Math.Max(1, (int)((deadline - monotonic()) * 1000)); byte[] data;
            token.ThrowIfCancellationRequested();
            try { data = reader.Read(64, remaining); } catch (IOException e) { diagnostics.Add($"  query {opcode:x2}: input read failed: {e.Message}"); return null; }
            token.ThrowIfCancellationRequested(); if (data.Length == 0) break;
            if (ReplyPayload(data, opcode) is { } payload) { diagnostics.Add($"  query {opcode:x2}: " + VendorHid.Hex(data, 32)); return payload; }
        }
        diagnostics.Add($"  query {opcode:x2}: no valid reply"); return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (IOException e) { diagnostics.Add("[Endgame WE] enumerate: " + e.Message); return []; }
        // Native vendor enumeration guarantees this; refuse a foreign known-PID
        // descriptor from an injected/misbehaving backend before pairing or I/O.
        token.ThrowIfCancellationRequested(); infos = infos.Where(d => d.VendorId == VendorId).ToArray();
        var results = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in infos)
        {
            if (info.ProductId is not (ProductId or CableProductId) || info.UsagePage != 0xff02 || info.Usage != 2 || !seen.Add(Convert.ToHexString(info.Path))) continue;
            bool cable = info.ProductId == CableProductId;
            diagnostics.Add(cable ? "[Endgame WE] XM2we cable 3367:1960 ff02:0002" : "[Endgame WE] XM2we receiver 3367:1961 ff02:0002"); byte[] normalized = ReceiverPath(info.Path);
            var incoming = infos.FirstOrDefault(d => d.ProductId == info.ProductId && d.UsagePage == 0xff01 && d.Usage == 0 && ReceiverPath(d.Path).AsSpan().SequenceEqual(normalized));
            if (incoming is null) { diagnostics.Add("  no matching ff01:0000 input collection; nothing sent"); continue; }
            IHyperXSession? sender = null, reader = null;
            try
            {
                token.ThrowIfCancellationRequested(); reader = sessions.Open(incoming.Path); token.ThrowIfCancellationRequested(); sender = sessions.Open(info.Path); token.ThrowIfCancellationRequested();
                // On the cable the device answering is the mouse itself, so there is no radio link to ask.
                var battery = Query(sender, reader, BatteryCommand, token); var link = cable ? null : Query(sender, reader, LinkCommand, token);
                if (battery is null || battery[0] > 100) continue;
                bool chargingKnown = battery.Length > 1 && battery[1] is 0 or 1, charging = battery.Length > 1 && battery[1] == 1;
                bool online = cable || charging || (link is not null && link[0] == 1);
                string key = "endgame_we:" + Convert.ToHexString(SHA256.HashData(info.Path)).ToLowerInvariant()[..16];
                results.Add(new(key, "Endgame Gear XM2we", battery[0], charging, online, Name, Kind: "mouse", WakeOnInput: !online, ChargingKnown: chargingKnown,
                    Via: cable ? "USB cable" : ""));
            }
            catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  HID error: " + e.Message); }
            finally
            {
                Exception? failure = null;
                // Source closes command first, then input. Attempt both even if
                // a non-I/O close exception escapes; never leak acquired input.
                foreach (var handle in new[] { sender, reader })
                    if (handle is not null) try { handle.Dispose(); } catch (IOException) { } catch (Exception error) { failure ??= error; }
                if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }
        token.ThrowIfCancellationRequested(); return results;
    }
}
