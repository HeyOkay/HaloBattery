using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/nuphy.py + tests/test_nuphy.py (Python #575). NuPhy WH80 over USB and Halo96 V2
// over its 2.4 GHz receiver. WH80 (19f5:a011): NuPhyIO's read-only GetFunc query
// 55 05 00 <sum> 01 20 00 00 on the unnumbered 64-byte reports of interface 1, usage
// 0001:0000; reply byte 8 = percent (bits 0..6) and charging (bit 7). Halo96 V2 (19f5:3247,
// custom QMK/VIA firmware from ollycrossley/nuphy-custom-firmware only): nothing is written;
// a dedicated reader listens for the consumer-control broadcast (optional 0x0f charging
// prefix, 0x07 start, 0x08+high and 0x10+low nibble digits, 0x00 release). Samples expire
// after 35 s. Protocol and hardware evidence: BatteryHub 1.1.1 docs/nuphy.md and
// docs/nuphy-halo96-v2.md (GPL-3.0-or-later; protocol reference only), based on NuPhyIO's
// SDK and a Halo96 V2 capture.
// Kick75 IO 2.4 GHz dongle (19f5:2620): the same WH80 query on its interface 3 0001:0000
// collection. Clean-room port (protocol reference only, no code copied) of BatteryHub 1.1.4
// src/drivers/nuphy.cpp + autodetect.cpp at 1f964ae1 (GPL-3.0), where only an autodetect test
// covers it (66 %); neither BatteryHub nor Halo has tested it on hardware.
public sealed class NuphyHalo96Frame
{
    public const int Start = 0, ChargingPrefix = 1, High = 2, Low = 3, Release = 4;
    public int Next { get; private set; } = Start;
    public double Started { get; private set; }
    public int Level { get; private set; }
    public bool Charging { get; private set; }

    public (int Level, bool Charging)? Consume(ReadOnlySpan<byte> report, double now)
    {
        if (report.Length < NuphyProvider.Halo96ReportLength || report[0] != 0x03) return null;
        int usage = report[1] | (report[2] << 8);
        if (usage == 0x0f) { Next = ChargingPrefix; Started = now; return null; }
        if (usage == 0x07)
        {
            Charging = Next == ChargingPrefix && now - Started <= NuphyProvider.Halo96GapSeconds;
            Next = High; Started = now; return null;
        }
        if (now - Started > NuphyProvider.Halo96GapSeconds) { Next = Start; return null; }
        if (Next == High && usage is >= 0x08 and <= 0x0e) { Level = (usage - 0x08) << 4; Next = Low; return null; }
        if (Next == Low && usage is >= 0x10 and <= 0x1f) { Level |= usage - 0x10; Next = Release; return null; }
        if (Next == Release && usage == 0x00 && Level <= 100) { Next = Start; return (Level, Charging); }
        Next = Start;
        return null;
    }
}

/// <summary>One Halo96 V2 receiver, read continuously; the poll only takes the latest sample.</summary>
public interface INuphyHalo96Reader
{
    bool Alive { get; }
    (int Level, bool Charging)? Take();
    IReadOnlyList<string> Diagnostics();
    void Stop();
}

public sealed class NuphyHalo96Reader : INuphyHalo96Reader
{
    private readonly IHidTransport transport;
    private readonly byte[] path;
    private readonly Func<double> monotonic;
    private readonly object gate = new();
    /// <summary>The reader runs for as long as the receiver is plugged in and the provider copies its
    /// lines into every poll's diagnostics, so only the most recent lines are kept.</summary>
    public const int MaxDiagnostics = 20;
    private readonly Queue<string> diagnostics = new();
    private readonly Task worker;
    private (int Level, bool Charging, double When)? sample;
    private int stop;
    internal event Action<int, bool>? ChargeChanged;
    public NuphyHalo96Reader(IHidTransport transport, byte[] path, Func<double> monotonic)
    {
        this.transport = transport; this.path = path.ToArray(); this.monotonic = monotonic;
        worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }
    public bool Alive => !worker.IsCompleted;
    public Task Completion => worker;
    public (int Level, bool Charging)? Take()
    {
        (int Level, bool Charging, double When)? current;
        lock (gate) current = sample;
        if (current is not { } s) return null;
        if (monotonic() - s.When > NuphyProvider.Halo96SampleLifetimeSeconds) return null;
        return (s.Level, s.Charging);
    }
    public IReadOnlyList<string> Diagnostics() { lock (gate) return diagnostics.ToArray(); }
    public void Stop() => Volatile.Write(ref stop, 1);
    private void Note(string text) { lock (gate) Remember(text); }
    // Callers hold the gate.
    private void Remember(string text)
    {
        diagnostics.Enqueue(text);
        while (diagnostics.Count > MaxDiagnostics) diagnostics.Dequeue();
    }
    private void Run()
    {
        IHidDevice dev;
        try { dev = transport.OpenPath(path); }
        catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { Note("  open: " + e.Message); return; }
        var frame = new NuphyHalo96Frame();
        try
        {
            while (Volatile.Read(ref stop) == 0)
            {
                byte[] report;
                try { report = dev.Read(NuphyProvider.Halo96ReportLength, NuphyProvider.Halo96ReadTimeoutMs); }
                catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { Note("  read: " + e.Message); return; }
                if (Volatile.Read(ref stop) != 0) break;
                if (report.Length == 0) continue;
                if (frame.Consume(report, monotonic()) is not { } parsed) continue;
                bool changed;
                lock (gate)
                {
                    double now = monotonic();
                    changed = sample is { } previous && previous.Charging != parsed.Charging &&
                        now - previous.When <= NuphyProvider.Halo96SampleLifetimeSeconds;
                    sample = (parsed.Level, parsed.Charging, now);
                    Remember($"  battery report: {VendorHid.Hex(report, 4)} -> {parsed.Level}%{(parsed.Charging ? " charging" : "")}");
                }
                if (changed && Volatile.Read(ref stop) == 0)
                    try { ChargeChanged?.Invoke(parsed.Level, parsed.Charging); }
                    catch (Exception e) { Note("  charge notification: " + e.Message); }
            }
        }
        finally { try { dev.Dispose(); } catch { } }
    }
}

public sealed class NuphyProvider : IDeviceProvider, IChargeSignalSource, IDisposable
{
    public const ushort VendorId = 0x19f5, Wh80ProductId = 0xa011, Halo96ProductId = 0x3247, Kick75IoProductId = 0x2620;
    public static ReadOnlySpan<byte> Wh80Request => [0x55, 0x05, 0x00, 0x00, 0x01, 0x20, 0x00, 0x00];
    public const int Wh80ReportLength = 64;
    public const double Wh80DeadlineSeconds = 0.4;
    public const string Halo96Product = "NuPhy Halo96 V2 Dongle";
    public const int Halo96ReportLength = 3, Halo96ReadTimeoutMs = 250;
    public const double Halo96SampleLifetimeSeconds = 35.0, Halo96GapSeconds = 0.5;
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly Func<byte[], INuphyHalo96Reader> readerFactory;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly List<(byte[] Path, INuphyHalo96Reader Reader)> readers = [];
    private volatile NuphyHalo96Reader? activeReader;
    public event Action<DeviceStatus>? ChargeChanged;
    private bool disposed;
    public string Name => "nuphy";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public NuphyProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null,
        Func<byte[], INuphyHalo96Reader>? readerFactory = null, bool? nativeWriteErrorsAsNegative = null)
    {
        this.transport = transport;
        monotonic = monotonicSeconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        this.readerFactory = readerFactory ?? (path => new NuphyHalo96Reader(transport, path, monotonic));
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    /// <summary>The 65-byte wire report: report id 0, then the SDK's 64-byte body.</summary>
    public static byte[] MakeWh80Request()
    {
        var wire = new byte[1 + Wh80ReportLength];
        Wh80Request.CopyTo(wire.AsSpan(1));
        int sum = 0; for (int i = 5; i < wire.Length; i++) sum += wire[i];
        wire[4] = (byte)(sum & 0xff);
        return wire;
    }

    public static byte[]? StripReportId(ReadOnlySpan<byte> response)
    {
        if (response.IsEmpty) return null;
        var b = response;
        if (b.Length == Wh80ReportLength + 1 && b[0] == 0x00) b = b[1..];
        return b.Length == Wh80ReportLength ? b.ToArray() : null;
    }

    /// <summary>(percent, charging) from a GetFunc reply, or null when it is not one.</summary>
    public static (int Level, bool Charging)? ParseWh80(ReadOnlySpan<byte> response)
    {
        if (StripReportId(response) is not { } b) return null;
        if (b[0] != 0xaa || b[1] != 0x05 || b[2] != 0x00) return null;
        if (b[4] != 0x01 || b[5] != 0x20 || b[6] != 0x00 || b[7] != 0x00) return null;
        int sum = 0; for (int i = 4; i < b.Length; i++) sum += b[i];
        if ((sum & 0xff) != b[3]) return null;
        int raw = b[8], level = raw & 0x7f;
        if (level > 100) return null;
        return (level, (raw & 0x80) != 0);
    }

    public static string Identity(byte[] path)
    {
        var input = new byte[5 + path.Length]; "path:"u8.CopyTo(input); path.CopyTo(input, 5);
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant()[..12];
    }

    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;

    private DeviceStatus? Wh80(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token) =>
        NuphyIo(infos, Wh80ProductId, 1, "WH80", "nuphy:wh80", "NuPhy WH80", token);

    private DeviceStatus? Kick75Io(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token) =>
        NuphyIo(infos, Kick75IoProductId, 3, "Kick75 IO", "nuphy:kick75io", "NuPhy Kick75", token);

    private DeviceStatus? NuphyIo(IReadOnlyList<HidDeviceInfo> infos, ushort productId, int iface, string label, string key, string displayName, CancellationToken token)
    {
        var mine = infos.Where(d => d.ProductId == productId).ToArray();
        if (mine.Length == 0) return null;
        var picked = mine.FirstOrDefault(d => d.InterfaceNumber == iface && d.UsagePage == 0x0001 && d.Usage == 0x0000);
        if (picked is null)
        {
            diagnostics.Add($"[NuPhy] {label}: no interface {iface} 0001:0000 collection among {mine.Length}; not queried");
            return null;
        }
        IHidDevice dev;
        try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(picked.Path); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add($"[NuPhy] {label} open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (dev.Read(Wh80ReportLength, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested();
            try { dev.Write(MakeWh80Request()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
            double deadline = monotonic() + Wh80DeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); byte[] r;
                try { r = dev.Read(Wh80ReportLength, 100); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add($"[NuPhy] {label} read: " + e.Message); return null; }
                token.ThrowIfCancellationRequested();
                if (r.Length == 0) continue;
                diagnostics.Add($"[NuPhy] {label} reply: " + VendorHid.Hex(r, 12));
                if (ParseWh80(r) is not { } parsed) continue;
                return new(key, displayName, parsed.Level, parsed.Charging, true, Name, Kind: "keyboard", Via: productId == Kick75IoProductId ? "2.4 GHz receiver" : "");
            }
            diagnostics.Add($"[NuPhy] {label}: no battery reply");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add($"[NuPhy] {label} query: " + e.Message); return null; }
        finally { try { dev.Dispose(); } catch { } }
    }

    private int ReaderIndex(byte[] path) => readers.FindIndex(r => r.Path.AsSpan().SequenceEqual(path));

    private DeviceStatus Halo96Status(byte[] path, int level, bool charging) =>
        new($"nuphy:halo96:{Identity(path)}", "NuPhy Halo96 V2", level, charging, true, Name, Kind: "keyboard");

    private DeviceStatus? Halo96(IReadOnlyList<HidDeviceInfo> infos)
    {
        // A missing receiver may keep its reader until the HID read fails. Only the
        // receiver selected for this poll can signal a change to an existing row.
        activeReader = null;
        var mine = infos.Where(d => d.ProductId == Halo96ProductId).ToArray();
        if (mine.Length == 0) return null;
        var present = new List<byte[]>();
        DeviceStatus? output = null;
        foreach (var d in mine)
        {
            if (d.InterfaceNumber != 1 || d.UsagePage != 0x000c || d.Usage != 0x0001 || KeyboardReceiverIdentity.Strip(d.Product ?? "") != Halo96Product) continue;
            present.Add(d.Path);
            int index = ReaderIndex(d.Path);
            INuphyHalo96Reader? reader = index >= 0 ? readers[index].Reader : null;
            if (reader is null || !reader.Alive)
            {
                reader?.Stop();
                var path = d.Path.ToArray();
                reader = readerFactory(path);
                if (reader is NuphyHalo96Reader source)
                    source.ChargeChanged += (level, charging) =>
                    {
                        if (ReferenceEquals(activeReader, source)) ChargeChanged?.Invoke(Halo96Status(path, level, charging));
                    };
                if (index >= 0) readers[index] = (readers[index].Path, reader); else readers.Add((d.Path.ToArray(), reader));
            }
            activeReader = reader as NuphyHalo96Reader;
            var sample = reader.Take();
            if (sample is null) activeReader = null;
            diagnostics.AddRange(reader.Diagnostics());
            if (sample is not { } s) { diagnostics.Add("[NuPhy] Halo96 V2: no fresh battery broadcast yet"); continue; }
            output = Halo96Status(d.Path, s.Level, s.Charging);
            break;
        }
        for (int i = readers.Count - 1; i >= 0; i--)
        {
            if (present.Any(p => p.AsSpan().SequenceEqual(readers[i].Path))) continue;
            var gone = readers[i].Reader; readers.RemoveAt(i); gone.Stop();
        }
        if (output is null && present.Count == 0)
            diagnostics.Add("[NuPhy] Halo96 V2 receiver id present, but not the 'NuPhy Halo96 V2 Dongle' product; not opened");
        return output;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { activeReader = null; diagnostics.Add("enumerate: " + e.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            var output = new List<DeviceStatus>();
            if (Wh80(infos, cancellationToken) is { } wh80) output.Add(wh80);
            if (Kick75Io(infos, cancellationToken) is { } kick75) output.Add(kick75);
            cancellationToken.ThrowIfCancellationRequested();
            if (Halo96(infos) is { } halo) output.Add(halo);
            return output;
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        gate.Wait();
        try
        {
            if (disposed) return;
            disposed = true;
            activeReader = null;
            foreach (var (_, reader) in readers) reader.Stop();
            readers.Clear();
        }
        finally { gate.Release(); }
    }
}
