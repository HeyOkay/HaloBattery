using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/attackshark_x66.py + test_device_446_attackshark_x66.py.
// YellowHearth1/ajazz-ak980-v2-linux docs/PROTOCOL.md/device.rs: Sonix20/01.
// One request per collection/poll, never resend for wake; checksum NOT a reply gate.
// #723: the AJAZZ AK980 PRO ships with the same 0c45:fefe dongle and the same
// interface 3 ff60:0061 / interface 4 ff59:0061 layout as the AK980 V2 that the
// protocol above was measured on, so a receiver whose product string contains
// "AK980" is asked too, under its own key. Other boards on this dongle (GANSS
// GS3075T, which answers a different query) are still left alone.
// #781 review: the AK980 PRO and the AK980 V2 share the key `ajazz:ak980`, so a kept
// reading remembers the product string of the receiver that answered and is only shown
// greyed while a receiver with that same product string is present. Swapping the PRO for a
// silent V2 (with or without a poll in between that sees no receiver) leaves the V2 icon
// empty instead of showing the PRO's level. Absence alone still keeps the reading, so the
// same receiver plugged back within 300 s shows it greyed as before. With both receivers
// plugged in, the icon is named after the receiver whose level it shows.
// Second #781 review: the product string tells a PRO from a V2 but not one PRO receiver from
// another, so the kept reading also remembers the HID path of the collection that answered
// and is shown greyed only while that same path (with that product string) is present. A
// second, silent AK980 PRO replacing the first shows no level. Windows keeps a receiver's
// path while it stays in the same USB port, so a replug there still shows the kept level.
public sealed class AttackSharkX66Provider : IDeviceProvider
{
    private sealed record Model(string Match, string Key, string Fallback);
    private static readonly Model[] Models = [new("x66", "attackshark:x66", "ATTACKSHARK X66"), new("ak980", "ajazz:ak980", "AJAZZ AK980")];
    private static Model? ModelOf(string? product) => Models.FirstOrDefault(m => (product ?? "").Contains(m.Match, StringComparison.OrdinalIgnoreCase));
    /// <summary>The icon name: the fixed X66 name, or the AK980 receiver's own product string without its " 2.4G" suffix.</summary>
    public static string DisplayName(string? product)
    {
        var model = ModelOf(product); if (model is null || model.Match == "x66") return model?.Fallback ?? "";
        var text = (product ?? "").Trim(); if (text.EndsWith("2.4G", StringComparison.OrdinalIgnoreCase)) text = text[..^4].TrimEnd();
        return text.Length == 0 ? model.Fallback : text;
    }
    public static string? KeyOf(string? product) => ModelOf(product)?.Key;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private Dictionary<string, (int Level, double When, string? Product, byte[] Path)> last = new(StringComparer.Ordinal);
    public string Name => "attackshark_x66";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AttackSharkX66Provider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public (int Level, double When)? SnapshotLast(string key = "attackshark:x66") => last.TryGetValue(key, out var value) ? (value.Level, value.When) : null;
    public static byte[] MakeRequest() { var r = new byte[33]; r[1] = 0x20; r[2] = 1; r[32] = 0x21; return r; }
    public static byte[] StripId(ReadOnlySpan<byte> data) => data.Length == 33 && data[0] == 0 ? data[1..].ToArray() : data.ToArray();
    public static int? ParseReply(ReadOnlySpan<byte> r)
    { if (r.Length == 33 && r[0] == 0) r = r[1..]; return r.Length < 5 || r[0] != 0x20 || r[1] != 1 || r[2] != 0 || r[3] > 100 ? null : r[3]; }
    public static IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos) => infos.Where(d =>
        d.ProductId == 0xfefe && ModelOf(d.Product) is { } model && d.UsagePage == 0xff60 && d.Usage == 0x61 &&
        (model.Match != "ak980" || d.InterfaceNumber == 3)).ToArray();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = new Dictionary<string, (int Level, double When, string? Product, byte[] Path)>(last, StringComparer.Ordinal);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }
    public Task<int?> AskAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Ask(path, cancellationToken), cancellationToken);
    public Task<int?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => AskAsync(path, cancellationToken);
    private int? Ask(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            token.ThrowIfCancellationRequested(); int sent;
            try { sent = dev.Write(MakeRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { sent = -1; }
            token.ThrowIfCancellationRequested(); diagnostics.Add($"    write -> {sent}"); if (sent < 0) return null;
            bool logged = false;
            for (int i = 0; i < 8; i++)
            {
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.Read(33, 300); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); continue; }
                if (ParseReply(reply) is { } result) return result;
                if (reply.Length > 0 && !logged) { logged = true; diagnostics.Add("    other reply: " + string.Join(" ", reply.Take(8).Select(b => b.ToString("x2")))); }
            }
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    error: " + e.Message); }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x0c45); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var mine = Pick(infos);
        if (mine.Count == 0) return [];
        var result = new List<DeviceStatus>();
        foreach (var group in mine.GroupBy(d => KeyOf(d.Product)!))
        {
            string key = group.Key, name = DisplayName(group.First().Product); bool read = false;
            foreach (var d in group)
            {
                var level = Ask(d.Path, token); token.ThrowIfCancellationRequested(); if (level is null) continue;
                double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[key] = (level.Value, when, d.Product, d.Path.ToArray());
                result.Add(new(key, DisplayName(d.Product), level, false, true, "attackshark", Kind: "keyboard", WakeOnInput: true, ChargingKnown: false)); read = true; break;
            }
            if (read) continue;
            double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
            bool keep = last.TryGetValue(key, out var old) && now - old.When < 300 && group.Any(d => d.Path.AsSpan().SequenceEqual(old.Path) && string.Equals(d.Product, old.Product, StringComparison.Ordinal));
            if (keep) name = DisplayName(old.Product);
            result.Add(new(key, name, keep ? old.Level : null, false, false, "attackshark", Kind: "keyboard", WakeOnInput: keep, ChargingKnown: false));
        }
        return result;
    }
}
