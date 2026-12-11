using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/lofree.py; test_lofree.py/test_device_pr169_lofree.py/
// test_device_pr327_aula.py. Named wire sources: hyzen.lofree.tech transaction;
// lofree.tech/home index-BTVblIUr.js FlowLite84 online/power; AULA HUB CDP and
// measured V9Max+327. Flow requires its own VID/PID/product/FF02:0002, never
// Bluetooth Flow100, Apple/AULA sibling or an unsourced alternate collection.
public sealed record LofreeSnapshot(bool LinkDown, IReadOnlyDictionary<string, int?> Caps);
public sealed class LofreeProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Dongles { get; } = new Dictionary<ushort, string> { [0x0025] = "Lofree Hyzen" };
    public static IReadOnlyDictionary<ushort, ushort> WiredOf { get; } = new Dictionary<ushort, ushort> { [0x0025] = 0x0024 };
    public static IReadOnlyDictionary<ushort, string> AulaPids { get; } = new Dictionary<ushort, string> { [0x22a0] = "AULA V9 Max+ (2.4 GHz receiver)", [0x22b7] = "AULA V9 Max+ (USB cable)" };
    public static IReadOnlyList<(ushort Vid, ushort Pid)> FlowReceivers { get; } = new (ushort, ushort)[] { (0x05ac, 0x024f), (0x3554, 0xfa0a) };
    public const string FlowName = "Lofree Flow Lite84", FlowProduct = "2.4G Wireless Receiver";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, int?> outputCaps = new(StringComparer.Ordinal);
    private bool linkDown;
    public string Name => "lofree";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public LofreeProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public LofreeSnapshot SnapshotState() => new(linkDown, new Dictionary<string, int?>(outputCaps, StringComparer.Ordinal));
    private void Restore(LofreeSnapshot before) { linkDown = before.LinkDown; outputCaps.Clear(); foreach (var item in before.Caps) outputCaps[item.Key] = item.Value; }
    public static byte[] Frame(int b2) { var r = new byte[32]; r[0] = 4; r[3] = checked((byte)b2); return r; }
    public static byte[]? Payload(ReadOnlySpan<byte> r) => r.Length < 2 || r[0] != 4 ? null : r[1..].ToArray();
    public static int FlowChecksum(ReadOnlySpan<byte> frame) { int sum = 0; foreach (byte value in frame) sum += value; return (0x55 - sum) & 255; }
    public static byte[] FlowRequest(int cmd) { var r = new byte[17]; r[0] = 8; r[1] = checked((byte)cmd); r[5] = 128; r[16] = (byte)FlowChecksum(r.AsSpan(0, 16)); return r; }
    public static byte[]? FlowParse(ReadOnlySpan<byte> r, int cmd) => r.Length < 17 || r[0] != 8 || r[1] != cmd || r[2] != 0 || r[16] != FlowChecksum(r[..16]) ? null : r[..17].ToArray();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Strip(string s) { int first = 0, end = s.Length; static bool Space(char c) => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f'; while (first < end && Space(s[first])) first++; while (end > first && Space(s[end - 1])) end--; return s[first..end]; }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    private T GuardedSync<T>(Func<T> operation, CancellationToken token)
    {
        gate.Wait(token); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public int? FlowOutputLength(byte[] path, CancellationToken cancellationToken = default) => GuardedSync(() => OutputLength(path, cancellationToken), cancellationToken);
    private int? OutputLength(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); string key = Convert.ToHexString(path);
        if (!outputCaps.TryGetValue(key, out int? length))
        {
            try { length = caps.Get(path)?.Output; } catch (Exception e) when (e is not OperationCanceledException) { length = null; }
            token.ThrowIfCancellationRequested(); outputCaps[key] = length;
        }
        token.ThrowIfCancellationRequested(); return length;
    }
    public HidDeviceInfo? FlowPick(IReadOnlyList<HidDeviceInfo> infos, ushort vendorId, ushort productId, CancellationToken cancellationToken = default) => GuardedSync(() => PickFlow(infos, vendorId, productId, cancellationToken), cancellationToken);
    private HidDeviceInfo? PickFlow(IReadOnlyList<HidDeviceInfo> infos, ushort vid, ushort pid, CancellationToken token)
    {
        var control = infos.Where(d => d.VendorId == vid && d.ProductId == pid && d.Product is not null && HidProductIdentity.CaseFoldEqualsAscii(Strip(d.Product), FlowProduct) && d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
        if (control.Length == 0) { diagnostics.Add("  no FF02:0002 control collection for a verified Flow receiver; nothing is written"); return null; }
        foreach (var d in control)
        {
            var length = OutputLength(d.Path, token); if (length is null or 17) return d;
            diagnostics.Add($"  {d.UsagePage:x4}:{d.Usage:x4} output={length} cannot take a 17-byte frame; skipped");
        }
        return null;
    }
    private int Write(IHidDevice dev, byte[] packet, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int n;
        try { n = dev.Write(packet); } catch (IOException) when (nativeWriteErrorsAsNegative) { n = -1; }
        token.ThrowIfCancellationRequested(); return n;
    }
    private byte[] Read(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var r = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return r; }
    private IHidDevice? Open(byte[] path, CancellationToken token)
    {
        IHidDevice? acquired = null;
        try { token.ThrowIfCancellationRequested(); acquired = transport.OpenPath(path); token.ThrowIfCancellationRequested(); var result = acquired; acquired = null; return result; }
        catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
        finally { if (acquired is not null) Close(acquired); }
    }
    private static void Close(IHidDevice dev) { try { dev.Dispose(); } catch { } }
    private byte[]? Wait(IHidDevice dev, Func<byte[], bool> want, double deadline, bool watchLink, CancellationToken token)
    {
        while (clock.UnixSeconds < deadline)
        {
            byte[] r;
            try { r = Read(dev, 64, 100, token); } catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); return null; }
            var p = Payload(r); if (p is null) continue;
            if (watchLink && p.Length > 7 && p[0] == 0xaa && p[2] == 0xaa)
            { if (p[7] != 255) linkDown = true; continue; }
            if (want(p)) return p;
        }
        token.ThrowIfCancellationRequested(); return null;
    }
    public Task<byte[]?> WaitAsync(IHidDevice dev, Func<byte[], bool> want, double deadline, bool watchLink = false, CancellationToken cancellationToken = default) => Guarded(() => Wait(dev, want, deadline, watchLink, cancellationToken), cancellationToken);
    private byte[]? Command(IHidDevice dev, int cmd, bool watchLink, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); double deadline = clock.UnixSeconds + 3;
        Write(dev, Frame(1), token);
        if (Wait(dev, p => p.Length >= 3 && p[2] == 1, deadline, watchLink, token) is null)
        { diagnostics.Add($"    cmd {cmd:x2}: no start acknowledgement"); return null; }
        // Both START/command/END have32-byte frame, report id included.
        Write(dev, Frame(cmd), token);
        var answer = Wait(dev, p => p.Length > 7 && (p[2] == cmd || p[2] == 0) && p[4] == 0 && p[5] == 0, deadline, watchLink, token);
        Write(dev, Frame(2), token);
        Wait(dev, p => p.Length >= 3 && p[2] == 2, Math.Min(deadline, clock.UnixSeconds + .5), false, token);
        if (answer is null) diagnostics.Add($"    cmd {cmd:x2}: no answer");
        else diagnostics.Add($"    cmd {cmd:x2}: " + Convert.ToHexString(answer.AsSpan(0, Math.Min(10, answer.Length))));
        return answer;
    }
    public Task<byte[]?> CommandAsync(IHidDevice dev, int cmd, bool watchLink = false, CancellationToken cancellationToken = default) => Guarded(() => Command(dev, cmd, watchLink, cancellationToken), cancellationToken);
    private int? Query(byte[] path, CancellationToken token)
    {
        var dev = Open(path, token); if (dev is null) return null;
        try
        {
            byte[]? answer;
            try
            {
                var online = Command(dev, 0xaa, false, token); if (online is null) return null;
                if (online[7] == 0) { diagnostics.Add("    keyboard offline (off or asleep)"); return null; }
                answer = Command(dev, 0x1a, false, token);
            }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); return null; }
            if (answer is null) return null; int level = answer[7];
            if (level > 100) { diagnostics.Add($"    level {level} out of range, not shown"); return null; }
            return level;
        }
        finally { Close(dev); }
    }
    private byte[]? FlowCommand(IHidDevice dev, int cmd, CancellationToken token)
    {
        Write(dev, FlowRequest(cmd), token);
        for (int i = 0; i < 4; i++)
        {
            var r = Read(dev, 17, 250, token); if (r.Length == 0) break;
            if (FlowParse(r, cmd) is { } result) { diagnostics.Add($"    cmd {cmd:x2}: " + Convert.ToHexString(result)); return result; }
        }
        diagnostics.Add($"    cmd {cmd:x2}: no reply"); return null;
    }
    private (int Level, bool Charging)? FlowQuery(byte[] path, CancellationToken token)
    {
        var dev = Open(path, token); if (dev is null) return null;
        try
        {
            byte[]? answer;
            try
            {
                for (int i = 0; i < 4; i++) if (Read(dev, 17, 30, token).Length == 0) break;
                var online = FlowCommand(dev, 3, token);
                if (online is null || online[6] != 1) { if (online is not null) diagnostics.Add("    keyboard offline (off or asleep)"); return null; }
                answer = FlowCommand(dev, 4, token);
            }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); return null; }
            if (answer is null) return null; int level = answer[6];
            if (level > 100) { diagnostics.Add($"    level {level} out of range, not shown"); return null; }
            int mv = (answer[8] << 8) | answer[9]; if (mv != 0) diagnostics.Add($"    {mv} mV");
            return (level, answer[7] == 1);
        }
        finally { Close(dev); }
    }
    private (int Level, bool Charging)? QueryMouse(byte[] path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); linkDown = false; var dev = Open(path, token); if (dev is null) return null;
        try
        {
            byte[]? answer;
            try { answer = Command(dev, 0x1a, true, token); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    write: " + e.Message); return null; }
            if (answer is null) return null; int level = answer[7];
            if (level is < 1 or > 100) { diagnostics.Add($"    level {level} out of range, not shown"); return null; }
            int charge = answer.Length > 8 ? answer[8] : 0;
            return (level, charge is 1 or 2);
        }
        finally { Close(dev); }
    }
    public Task<int?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> FlowQueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => FlowQuery(path, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> QueryMouseAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QueryMouse(path, cancellationToken), cancellationToken);
    private IReadOnlyList<HidDeviceInfo> Enumerate(ushort vid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> result;
        try { result = transport.Enumerate(vid); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"enumerate({vid:x4}): {e.Message}"); result = []; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private void PollFlow(List<DeviceStatus> output, CancellationToken token)
    {
        foreach (var id in FlowReceivers)
        {
            var infos = Enumerate(id.Vid, token).Where(d => d.ProductId == id.Pid).ToArray(); if (infos.Length == 0) continue;
            var d = PickFlow(infos, id.Vid, id.Pid, token); if (d is null) continue;
            diagnostics.Add($"[Lofree] {FlowName} pid={id.Pid:x4} iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            var got = FlowQuery(d.Path, token); token.ThrowIfCancellationRequested(); if (got is not { } reading) continue;
            diagnostics.Add($"  -> {reading.Level}%");
            output.Add(new($"lofree:{id.Pid:x4}", FlowName, reading.Level, reading.Charging, true, Name, Kind: "keyboard"));
        }
    }
    private void PollMice(List<DeviceStatus> output, CancellationToken token)
    {
        var infos = Enumerate(0x320f, token).Where(d => AulaPids.ContainsKey(d.ProductId) && d.UsagePage == 0xff1c && d.Usage == 0x92).OrderBy(d => d.ProductId != 0x22b7).ToArray();
        string name = ""; (int Level, bool Charging)? got = null;
        foreach (var d in infos)
        {
            string product = Strip(d.Product ?? ""); if (product.Length != 0) name = product;
            diagnostics.Add($"[AULA] {(name.Length != 0 ? name : AulaPids[d.ProductId])} pid={d.ProductId:x4}");
            got = QueryMouse(d.Path, token); token.ThrowIfCancellationRequested(); if (got is not null) break;
        }
        if (got is not { } reading) return;
        diagnostics.Add($"  -> {reading.Level}%" + (reading.Charging ? ", charging" : "") + (linkDown ? ", link reported down" : ""));
        output.Add(new("aula:mouse", name.Length != 0 ? name : AulaPids[0x22a0], reading.Level, reading.Charging, !linkDown, Name, Kind: "mouse"));
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); var infos = Enumerate(0x388d, token); var present = infos.Select(d => d.ProductId).ToHashSet(); var output = new List<DeviceStatus>();
        foreach (var d in infos)
        {
            if (!Dongles.TryGetValue(d.ProductId, out string? fallback) || d.UsagePage != 0xff1c || d.Usage != 0x92) continue;
            string product = Strip((d.Product ?? "").Split('@')[0]), name = product.Length != 0 ? "Lofree " + product : fallback;
            diagnostics.Add($"[Lofree] {name} pid={d.ProductId:x4}");
            if (WiredOf.TryGetValue(d.ProductId, out ushort wired) && present.Contains(wired)) { diagnostics.Add("  the keyboard is on its cable: the dongle is not read"); continue; }
            var level = Query(d.Path, token); token.ThrowIfCancellationRequested(); if (level is null) continue;
            diagnostics.Add($"  -> {level}%");
            output.Add(new($"lofree:{d.ProductId:x4}", name, level, false, true, Name, Kind: "keyboard"));
        }
        PollFlow(output, token); PollMice(output, token); token.ThrowIfCancellationRequested(); return output;
    }
}
