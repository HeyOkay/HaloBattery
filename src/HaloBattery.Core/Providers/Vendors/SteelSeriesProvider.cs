using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class SteelSeriesProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly double timeoutSeconds;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly Func<byte[], CancellationToken, Task<byte[]?>>? readOverride;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<ushort, byte[]> classicPaths = [];
    private readonly IHyperXSessionFactory sessions;
    public string Name => "steelseries";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public SteelSeriesProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null,
        TimeSpan? timeout = null, Func<byte[], CancellationToken, Task<byte[]?>>? readOverride = null, IHyperXSessionFactory? sessions = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport);
        timeoutSeconds = (timeout ?? TimeSpan.FromSeconds(1)).TotalSeconds;
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        this.readOverride = readOverride;
    }
    public IReadOnlyDictionary<ushort, byte[]> SnapshotClassicPaths() => classicPaths.ToDictionary(r => r.Key, r => r.Value.ToArray());
    private void Note(string line) => diagnostics.Add(line);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] data, int length) => string.Join(" ", data.Take(length).Select(b => b.ToString("x2")));
    private static void Close(IHidDevice? device) { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
    private void Write(IHidDevice device, byte[] request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The Python native adapter returns -1 for native write failures; the
        // frozen HidApiNative throws IOException. All source exchanges ignore
        // that negative result. Preserve raw injected exceptions as exceptions.
        try { device.Write(request); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { }
        token.ThrowIfCancellationRequested();
    }
    private static byte[] Receive(IHidDevice device, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var reply = device.Read(64, 100); token.ThrowIfCancellationRequested(); return reply; }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token, bool restoreCache = false)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        var before = restoreCache ? classicPaths.ToDictionary(r => r.Key, r => r.Value.ToArray()) : null;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException)
        {
            if (before is not null) { classicPaths.Clear(); foreach (var row in before) classicPaths[row.Key] = row.Value; }
            throw;
        }
        finally { pollGate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => PollCore(cancellationToken), cancellationToken, restoreCache: true);
    public Task<byte[]?> ReadAsync(byte[] path, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(Read(path, cancellationToken)), cancellationToken);
    public Task<byte[]?> ReadMouseAsync(byte[] path, SteelSeriesParser? parser = null, SteelSeriesMouseExchange? exchange = null, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(ReadMouse(path, parser, exchange, cancellationToken)), cancellationToken);
    public Task<((int? Level, bool Charging, bool Online) Reading, bool Answered)> RunExchangeAsync(byte[] path,
        SteelSeriesClassicExchange exchange, bool reportIdZero = false, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(RunExchange(path, exchange, reportIdZero, cancellationToken)), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollClassicAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(PollClassic(infos, cancellationToken)), cancellationToken, restoreCache: true);
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        var mine = infos.Where(d => d.UsagePage == VendorUsagePage && d.Usage == 1).ToArray();
        if (mine.Length == 0)
        {
            Note("  no usage ffc0:0001 collection (found: " + string.Join(", ", infos.Select(d => $"{d.UsagePage:x4}:{d.Usage:x4}")) + ")");
            return null;
        }
        return mine.FirstOrDefault(d => d.InterfaceNumber == Interface) ?? mine[0];
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { Note("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (ushort pid in infos.Select(d => d.ProductId).Distinct().Order())
        {
            token.ThrowIfCancellationRequested();
            if (ApexCables.Values.Contains(pid) && !infos.Any(d => ApexCables.TryGetValue(d.ProductId, out ushort c) && c == pid))
            {
                // only the cable is plugged in: read it under its receiver's icon
                ushort rx = ApexCables.First(item => item.Value == pid).Key;
                if (PollApex(rx, [], infos.Where(d => d.ProductId == pid).ToArray(), token) is { } wired) output.Add(wired);
                continue;
            }
            if (ApexCables.Values.Contains(pid)) continue;   // read together with its receiver
            if (ApexKeyboards.ContainsKey(pid))
            {
                ushort cableId = ApexCables.GetValueOrDefault(pid);
                if (PollApex(pid, infos.Where(d => d.ProductId == pid).ToArray(), infos.Where(d => cableId != 0 && d.ProductId == cableId).ToArray(), token) is { } apex) output.Add(apex);
                continue;
            }
            if (!MouseModels.ContainsKey(pid) && !Models.ContainsKey(pid)) continue;
            var d = Pick(infos.Where(d => d.ProductId == pid).ToArray()); if (d is null) continue;
            if (MouseModels.TryGetValue(pid, out var mouse))
            {
                var exchange = MouseExchanges.TryGetValue(pid, out var chosen) ? chosen : new SteelSeriesMouseExchange(MouseRequest(), 0xaa);
                Note($"[SteelSeries] pid={pid:x4} '{mouse.Name}' (mouse, {exchange.Echo:x2} exchange)");
                var reply = ReadMouse(d.Path, mouse.Parser, exchange, token); var reading = Parse(mouse.Parser, reply);
                if (!reading.Online && FullChargeMarkerModels.Contains(pid) && ParseAeroxFullCharge(reply) is { Online: true } full)
                { Note("  level bits 7f: the full-charge answer, read as 100%"); reading = full; }
                bool chargeFlag = !NoChargingFlagModels.Contains(pid);
                if (!chargeFlag) Note("  this model's reply has no charging flag; charging unknown");
                if (reading.Online && reading.Level is not null)
                    output.Add(new($"steelseries:{pid:x4}", mouse.Name, reading.Level, reading.Charging && chargeFlag, true, Name, Kind: "mouse", ChargingKnown: chargeFlag));
                continue;
            }
            if (!Models.TryGetValue(pid, out var model) || d.UsagePage != 0xffc0) continue;
            Note($"[SteelSeries] pid={pid:x4} '{model.Name}'");
            token.ThrowIfCancellationRequested();
            var response = readOverride is null ? Read(d.Path, token) : await readOverride(d.Path, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested(); var parsed = Parse(model.Parser, response);
            if (parsed.Online && parsed.Level is not null) output.Add(new($"steelseries:{pid:x4}", model.Name, parsed.Level, parsed.Charging, true, Name, Kind: "headset"));
        }
        output.AddRange(PollClassic(infos, token)); token.ThrowIfCancellationRequested(); return output;
    }
    private IReadOnlyList<DeviceStatus> PollClassic(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var output = new List<DeviceStatus>();
        foreach (var entry in ClassicModels)
        {
            token.ThrowIfCancellationRequested(); ushort pid = entry.Key; var model = entry.Value;
            var paths = infos.Where(d => d.ProductId == pid && model.Interfaces.Contains(d.InterfaceNumber) &&
                (model.UsagePage is ushort page ? d.UsagePage == page : d.UsagePage >= 0xff00)).Select(d => d.Path).ToArray();
            if (paths.Length == 0) continue;
            Note($"[SteelSeries] pid={pid:x4} '{model.Name}'");
            classicPaths.TryGetValue(pid, out var known);
            IEnumerable<byte[]> candidates = known is not null && paths.Any(p => p.AsSpan().SequenceEqual(known)) ? [known] : paths;
            foreach (var path in candidates)
            {
                var result = RunExchange(path, model.Exchange, false, token);
                if (pid == 0x1290 && !result.Answered)
                {
                    Note("  retry with HIDAPI report ID 0"); result = RunExchange(path, model.Exchange, true, token);
                }
                if (!result.Answered) continue;
                token.ThrowIfCancellationRequested(); classicPaths[pid] = path.ToArray();
                var reading = result.Reading;
                if (reading.Online && reading.Level is not null)
                {
                    string approx = CoarseModels.Contains(pid) ? $"about {reading.Level}%" : "";
                    output.Add(new($"steelseries:{pid:x4}", model.Name, reading.Level, reading.Charging, true, Name, approx, Kind: "headset",
                        ChargingKnown: pid != 0x1290, UiMessage: approx.Length != 0 ? "state.approx" : "",
                        UiParams: approx.Length != 0 ? new Dictionary<string, object?> { ["level"] = reading.Level } : new Dictionary<string, object?>()));
                }
                else Note("  the headset is off or out of range");
                break;
            }
        }
        return output;
    }
}
