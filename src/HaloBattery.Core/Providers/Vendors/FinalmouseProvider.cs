using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/finalmouse.py: Finalmouse XPanel read protocols; OpenMouse5a4f643
// src/finalmouse/index.ts mainInput05 and PR284 capture. Actual source order is
// link36, status38, optionalvoltage5, charging37.0102 cable is firmware-only.
public sealed class FinalmouseProvider : IDeviceProvider
{
    public const ushort VendorId = 0x361d;
    public static IReadOnlyDictionary<ushort, string> Dongles { get; } = new Dictionary<ushort, string> { [0x0100] = "Finalmouse UltralightX" };
    public static IReadOnlyList<double> Volts { get; } = [3.0, 3.62, 3.66, 3.74, 3.88, 4.17, 4.38];
    public static IReadOnlyList<double> Percent { get; } = [.2, 5, 10, 25, 50, 75, 100];
    public const int VoltageCommand = 5, LinkCommand = 36, ChargingCommand = 37, BatteryStatusCommand = 38;
    /// <summary>Starlight X dongles, from BatteryHub 1.1.4 src/drivers/finalmouse.cpp kModels @ 1f964ae1
    /// (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0; clean-room port, protocol reference only;
    /// BatteryHub hardware-tested on a Starlight X dongle). xpanel's frames go out on output report 01
    /// and come back on input report 02 of a usage page FF00 collection whose usage is not pinned
    /// down (usage 1 is tried first). Only GETs: the profile roster (57) that xpanel reads first,
    /// then wake/all (96), after which the dongle pushes its status burst.</summary>
    public static IReadOnlyDictionary<ushort, string> StarlightDongles { get; } = new Dictionary<ushort, string> { [0x0300] = "Finalmouse Starlight X", [0x0301] = "Finalmouse Starlight X" };
    public const byte StarlightOutputId = 1, StarlightInputId = 2;
    public const int ProfileRosterCommand = 57, WakeAllCommand = 96;
    /// <summary>The bare GET as BatteryHub writes it ([id][02][0x80|cmd][00]); hidapi pads it to the
    /// collection's output report length.</summary>
    public static byte[] StarlightGet(int command) => [StarlightOutputId, 2, (byte)(0x80 | command), 0];
    /// <summary>What a Starlight X status burst said; -1 = not seen.</summary>
    public sealed class StarlightBurst
    {
        public int Soc = -1, Millivolts = -1, Charging = -1, Link = -1;
        /// <summary>One input report: [02][inner length = 2 + n][command][n][payload].</summary>
        public void Decode(ReadOnlySpan<byte> r)
        {
            if (r.Length < 4 || r[0] != StarlightInputId) return;
            int inner = Math.Min(r[1], r.Length - 2); if (inner < 2) return;
            int n = Math.Min(r[3], inner - 2); var p = r[4..];
            static bool Valid(int mv) => mv is > 0 and < 5000;
            switch (r[2])
            {
                case VoltageCommand: if (n >= 2 && Valid(p[0] | p[1] << 8)) Millivolts = p[0] | p[1] << 8; break;
                case BatteryStatusCommand:
                    if (n >= 3 && p[0] <= 100) { Soc = p[0]; if (Valid(p[1] | p[2] << 8)) Millivolts = p[1] | p[2] << 8; }
                    break;
                case ChargingCommand: if (n >= 1) Charging = p[0]; break;
                case LinkCommand: if (n >= 1) Link = p[0]; break;
            }
        }
        /// <summary>The Starlight X's own percentage, else its voltage on xpanel's curve.</summary>
        public int? Level => Soc >= 0 ? Soc : Millivolts > 0 ? VoltsToPercent(Millivolts) : null;
    }
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly double timeout;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool Charging, double When)> last = new(StringComparer.Ordinal);
    public string Name => "finalmouse";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public FinalmouseProvider(IHidTransport transport, IClock? clock = null, double timeoutSeconds = .5)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); timeout = timeoutSeconds; sessions = AuroraHidBackend.Sessions(transport); monotonic = ProviderMonotonic.Resolve(null, clock); }
    private readonly Func<double> monotonic;
    public IReadOnlyDictionary<string, (int Level, bool Charging, double When)> SnapshotState() => new Dictionary<string, (int, bool, double)>(last, StringComparer.Ordinal);
    public void RestoreState(IReadOnlyDictionary<string, (int Level, bool Charging, double When)> state) { last.Clear(); foreach (var pair in state) last[pair.Key] = pair.Value; }
    public static byte[] Request(int command, IReadOnlyList<byte>? payload = null)
    {
        int count = payload?.Count ?? 0; var frame = new byte[Math.Max(64, 4 + count)]; frame[0] = 4; frame[1] = (byte)(2 + count); frame[2] = (byte)(0x80 | command); frame[3] = (byte)count;
        for (int i = 0; i < count; i++) frame[4 + i] = payload![i]; return frame;
    }
    public static (int Command, byte[] Payload)? ParseFrame(ReadOnlySpan<byte> data)
    { if (data.Length < 4 || data[0] != 5 || data.Length < 4 + data[3]) return null; return (data[2] & 0x7f, data.Slice(4, data[3]).ToArray()); }
    public static int? VoltsToPercent(int millivolts)
    {
        if (millivolts is 0 or 0xffff) return null; double volts = millivolts / 1000d;
        if (volts > Volts[^1]) return 100; if (volts < Volts[0]) return 0;
        for (int i = 0; i < Volts.Count - 1; i++)
            if (Volts[i] <= volts && volts <= Volts[i + 1]) return (int)Math.Floor(Percent[i] + (Percent[i + 1] - Percent[i]) * (volts - Volts[i]) / (Volts[i + 1] - Volts[i]) + .5);
        return 100;
    }
    public static int? ParseBatteryStatus(ReadOnlySpan<byte> payload) => payload.Length >= 3 && payload[0] <= 100 ? payload[0] : null;
    public static int? ParseVbat(ReadOnlySpan<byte> payload) => payload.Length >= 2 ? VoltsToPercent(payload[0] | (payload[1] << 8)) : null;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    public Task<byte[]?> AskAsync(IHyperXSession device, int command, CancellationToken cancellationToken = default) => Guarded(() => Ask(device, command, cancellationToken), cancellationToken);
    private byte[]? Ask(IHyperXSession device, int command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { device.Write(Request(command)); } catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add($"  cmd {command}: write: {e.Message}"); return null; }
        token.ThrowIfCancellationRequested(); double end = clock.UnixSeconds + timeout;
        while (clock.UnixSeconds < end)
        {
            token.ThrowIfCancellationRequested(); var r = device.Read(64, 50); token.ThrowIfCancellationRequested();
            if (ParseFrame(r) is { } frame && frame.Command == command) { diagnostics.Add($"  cmd {command}: " + VendorHid.Hex(r, 4 + frame.Payload.Length)); return frame.Payload; }
        }
        diagnostics.Add($"  cmd {command}: no reply"); return null;
    }
    public Task<(int? Level, bool Charging, bool? Linked)> ReadAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Read(path, cancellationToken), cancellationToken);
    private (int? Level, bool Charging, bool? Linked) Read(byte[] path, CancellationToken token)
    {
        IHyperXSession device; token.ThrowIfCancellationRequested();
        try { device = sessions.Open(path); } catch (IOException e) { diagnostics.Add("  open: " + e.Message); return (null, false, null); }
        try
        {
            token.ThrowIfCancellationRequested(); var link = Ask(device, LinkCommand, token); bool? linked = link is null || link.Length == 0 ? null : link[0] != 0;
            if (linked == false) return (null, false, false);
            var payload = Ask(device, BatteryStatusCommand, token); int? level = payload is null ? null : ParseBatteryStatus(payload);
            if (level is null) { payload = Ask(device, VoltageCommand, token); if (payload is not null) level = ParseVbat(payload); }
            if (level is null) return (null, false, linked);
            var charging = Ask(device, ChargingCommand, token); return (level, charging is { Length: > 0 } && charging[0] == 1, true);
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); return (null, false, null); }
        finally { try { device.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        // Validate the native Enumerate(361D) ownership contract even through
        // an injected backend; a foreign device sharing0100 is not a ULX.
        token.ThrowIfCancellationRequested(); infos = infos.Where(d => d.VendorId == VendorId).ToArray();
        var result = new List<DeviceStatus>();
        foreach (var (pid, model) in Dongles)
        {
            var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
            var vendor = mine.Where(d => d.UsagePage == 0xff00).OrderBy(d => d.Usage != 1).ToArray();
            if (vendor.Length == 0) { diagnostics.Add($"[Finalmouse] pid={pid:x4}: no usage page ff00 collection (found: " + string.Join(", ", mine.Select(d => $"{d.UsagePage:x4}:{d.Usage:x4}")) + ")"); continue; }
            diagnostics.Add($"[Finalmouse] pid={pid:x4} '{model}'"); string key = $"finalmouse:{pid:x4}"; var reading = Read(vendor[0].Path, token);
            if (reading.Level is int level)
            { last[key] = (level, reading.Charging, clock.UnixSeconds); result.Add(new(key, model, level, reading.Charging, true, Name, Kind: "mouse")); continue; }
            if (reading.Linked == false) diagnostics.Add("  the mouse is not connected to the dongle (off or asleep)");
            if (last.TryGetValue(key, out var old) && clock.UnixSeconds - old.When < 300) result.Add(new(key, model, old.Level, old.Charging, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true));
        }
        foreach (var (pid, model) in StarlightDongles)
        {
            var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
            var vendor = mine.Where(d => d.UsagePage == 0xff00).OrderBy(d => d.Usage != 1).ToArray();
            if (vendor.Length == 0) { diagnostics.Add($"[Finalmouse] pid={pid:x4}: no usage page ff00 collection"); continue; }
            diagnostics.Add($"[Finalmouse] pid={pid:x4} '{model}'"); string key = $"finalmouse:{pid:x4}"; bool read = false;
            foreach (var collection in vendor)
            {
                if (ReadStarlight(collection.Path, token) is not { } burst) continue;
                if (burst.Level is int level)
                {
                    last[key] = (level, burst.Charging == 1, clock.UnixSeconds); read = true;
                    result.Add(new(key, model, level, burst.Charging == 1, true, Name, Kind: "mouse", ChargingKnown: burst.Charging >= 0)); break;
                }
                if (burst.Link == 0) { diagnostics.Add("  the mouse is not connected to the dongle (off or asleep)"); break; }
            }
            if (!read && last.TryGetValue(key, out var old) && clock.UnixSeconds - old.When < 300) result.Add(new(key, model, old.Level, old.Charging, false, Name, Kind: "mouse", WakeOnInput: true, Asleep: true));
        }
        token.ThrowIfCancellationRequested(); return result;
    }
    /// <summary>BatteryHub finalmouse.cpp Query: the two GETs, then the status burst for up to one
    /// second; once the percentage (38) is in, only 150 ms more for the charging state (37).
    /// Null when the collection cannot be opened or written.</summary>
    private StarlightBurst? ReadStarlight(byte[] path, CancellationToken token)
    {
        IHyperXSession device; token.ThrowIfCancellationRequested();
        try { device = sessions.Open(path); } catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            foreach (int command in new[] { ProfileRosterCommand, WakeAllCommand })
            {
                token.ThrowIfCancellationRequested();
                if (device.Write(StarlightGet(command)) < 0) { diagnostics.Add($"  cmd {command}: write refused"); return null; }
            }
            var burst = new StarlightBurst(); double end = monotonic() + 1; bool shortened = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (burst.Soc >= 0 && burst.Charging >= 0) break;
                if (burst.Soc >= 0 && !shortened) { end = Math.Min(end, monotonic() + .15); shortened = true; }
                int left = (int)Math.Round((end - monotonic()) * 1000); if (left <= 0) break;
                var r = device.Read(64, Math.Min(left, 100)); token.ThrowIfCancellationRequested();
                if (r.Length == 0) continue;
                diagnostics.Add("  burst: " + VendorHid.Hex(r, 8)); burst.Decode(r);
            }
            return burst;
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); return null; }
        finally { try { device.Dispose(); } catch { } }
    }
}
