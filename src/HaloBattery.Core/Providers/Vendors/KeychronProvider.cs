using System.ComponentModel;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/keychron.py + test_keychron.py. Protocol: csutcliff/
// keychron-battery-dkms; captured Link-KM270/Ultra-Link8K373 B3/06 status.
// Output retry ONLY FFC1:0001. No VIA/keyboard/unrelated collection fallback.
public sealed class KeychronProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string>
    { [0xd028] = "Keychron Ultra-Link 8K", [0xd048] = "Keychron M5", [0xd026] = "Keychron Nape Pro" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    public string Name => "keychron";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);
    public KeychronProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public static byte[] MakeRequest() { var r = new byte[64]; r[0] = 0xb3; r[1] = 6; return r; }
    public static (int Level, bool Charging)? ParseLevel(ReadOnlySpan<byte> r)
    { if (r.Length <= 20 || r[0] != 0xb4 || r[1] != 6 || (r[20] & 127) > 100) return null; return (r[20] & 127, (r[20] & 128) != 0); }
    public static string Identity(HidDeviceInfo info)
    { var input = new byte[5 + info.Path.Length]; "path:"u8.CopyTo(input); info.Path.CopyTo(input, 5); return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant(); }
    public static bool IsBatteryCollection(HidDeviceInfo d) => OutputFallbackAllowed(d) || d.InterfaceNumber == 4 && d.UsagePage >= 0xff00 && d.UsagePage != 0xff60;
    public static bool OutputFallbackAllowed(HidDeviceInfo d) => d.UsagePage == 0xffc1 && d.Usage == 1;
    public IReadOnlyList<HidDeviceInfo> Picks(IReadOnlyList<HidDeviceInfo> infos)
    {
        var vendor4 = infos.Where(d => d.InterfaceNumber == 4 && IsBatteryCollection(d)).ToArray();
        if (vendor4.Length > 0) return vendor4;
        var battery = infos.Where(IsBatteryCollection).ToArray();
        if (battery.Length > 0) diagnostics.Add($"  no interface 4 vendor collection; using iface={battery[0].InterfaceNumber} {battery[0].UsagePage:x4}:{battery[0].Usage:x4}");
        return battery;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private int Send(IHidDevice dev, bool feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int result;
        try { result = feature ? dev.SendFeatureReport(MakeRequest()) : dev.Write(MakeRequest()); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { result = -1; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = LegacyKeyAliases;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { aliases.Clear(); foreach (var item in before) aliases[item.Key] = item.Value; throw; }
        finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> QueryAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => Query(info, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> Query(HidDeviceInfo d, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or Win32Exception) { diagnostics.Add("  open: " + e.Message); return null; }
            bool outputOk = OutputFallbackAllowed(d);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt != 0) { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.1), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
                int sent = -1;
                try { sent = Send(dev, true, token); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} feature send: {e.Message}"); }
                bool featureOk = sent >= 0; byte[]? reply = null;
                if (!featureOk) diagnostics.Add($"  attempt {attempt + 1} feature refused ({sent})" + (outputOk ? "; trying output" : ""));
                if (featureOk)
                {
                    try { token.ThrowIfCancellationRequested(); reply = dev.Read(64, 500); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} feature read: {e.Message}"); return null; }
                }
                if (featureOk && reply is { Length: 0 } && outputOk)
                { diagnostics.Add($"  attempt {attempt + 1}: feature accepted, no reply; trying output"); featureOk = false; }
                if (!featureOk)
                {
                    if (!outputOk) continue;
                    try { sent = Send(dev, false, token); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} output send: {e.Message}"); continue; }
                    if (sent < 0) { diagnostics.Add($"  attempt {attempt + 1} output refused ({sent})"); continue; }
                    try { token.ThrowIfCancellationRequested(); reply = dev.Read(64, 500); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  attempt {attempt + 1} output read: {e.Message}"); return null; }
                }
                if (reply is null || reply.Length == 0) { diagnostics.Add($"  attempt {attempt + 1}: no reply"); continue; }
                diagnostics.Add($"  attempt {attempt + 1} reply: " + Convert.ToHexString(reply));
                if (ParseLevel(reply) is { } parsed) return parsed;
            }
            diagnostics.Add("  no usable level in the replies"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); aliases.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x3434); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var item in Pids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue;
            var candidates = Picks(mine); int found = 0;
            if (candidates.Count == 0) diagnostics.Add($"[Keychron] pid={item.Key:x4} '{item.Value}': no battery collection (ffc1:0001, or a vendor page on interface 4) among {mine.Length}; nothing opened");
            foreach (var d in candidates)
            {
                diagnostics.Add($"[Keychron] pid={item.Key:x4} '{item.Value}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                (int Level, bool Charging)? got;
                try { got = await Query(d, token).ConfigureAwait(false); }
                catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"  iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}: {e.Message}"); continue; }
                token.ThrowIfCancellationRequested(); if (got is not { } reading) continue; found++;
                output.Add(new($"keychron:{item.Key:x4}:{Identity(d)}", item.Value, reading.Level, reading.Charging, true, Name));
            }
            if (candidates.Count == 1 && found == 1) aliases[$"keychron:{item.Key:x4}"] = output[^1].Key;
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
