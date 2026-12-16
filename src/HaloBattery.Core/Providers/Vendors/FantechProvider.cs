using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/fantech.py and test_device_wdbm_fantech.py; Fantech OemDrv /
// jarjut/xd5-go-web, dongle collection layout confirmed in libratbag issue1893.
// Feature command08/04 only. Legacy shifted replies are source-supported and
// their checksum is metadata, not a mandatory acceptance gate. A null report-length
// lookup is "unknown", never zero (Python 831e1aee / 8155812b).
public sealed class FantechProvider : IDeviceProvider
{
    public const ushort VendorId = 0x25a7;
    public static IReadOnlyList<ushort> Pids { get; } = new ushort[] { 0xfa7b, 0xfa7c, 0xfa7e, InvaderProCable };
    /// <summary>The Redragon M719RGB-PRO (Invader Pro) on its USB cable: OpenMouse-Project/mouse-protocol
    /// src/redragon/m719-pro.ts and src/drivers/vendors.ts @fbb6b751 (AGPL-3.0, facts only) list it next
    /// to the FA7E receiver, hardware-tested there, with the same 08/04 request and the same reply (level
    /// in tenths, charging flag). It keeps its own key and is asked in every poll, after the receiver
    /// ids; never folded into the receiver's icon (no handoff evidence).</summary>
    public const ushort InvaderProCable = 0xfab0;
    private static bool InTenths(ushort pid) => pid is 0xfa7e or InvaderProCable;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly CompXProtocol compx;
    private readonly Dictionary<string, (HidReportLengths? Lengths, double FailedAt)> caps = new(StringComparer.Ordinal);
    private readonly Func<double> capsMonotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "fantech";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="capsMonotonicSeconds">The clock of the failed-lookup retry window (default: a stopwatch).</param>
    public FantechProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? capsMonotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); compx = new(caps); capsMonotonic = capsMonotonicSeconds ?? ProviderMonotonic.Now; this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public IReadOnlyDictionary<string, HidReportLengths?> SnapshotCaps() => caps.ToDictionary(item => item.Key, item => item.Value.Lengths, StringComparer.Ordinal);
    public static byte[] BuildRequest() => CompXProtocol.MakeRequest();
    /// <summary>fantech.py PRODUCT_NAMES: Windows product string to shown name, for other
    /// brands' mice on this receiver. The VGN F1's 1K receiver names itself "VGN F1" and its
    /// owner confirmed the level and charging through this reader (f5fa29c8, #672).</summary>
    public static IReadOnlyDictionary<string, string> ProductNames { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["VGN F1"] = "VGN F1" };
    /// <summary>fantech.py own_name: a reply cannot be tied to one of two receivers on the same
    /// id, so a name is taken only when every collection with a product string carries the same
    /// one; blank strings say nothing either way (b025d1e6, PR #711 review).</summary>
    public static string? OwnName(IEnumerable<HidDeviceInfo> entries)
    {
        var strings = entries.Select(d => (d.Product ?? "").Trim()).Where(s => s.Length != 0).Distinct(StringComparer.Ordinal).ToArray();
        return strings.Length == 1 && ProductNames.TryGetValue(strings[0], out var name) ? name : null;
    }
    /// <summary>fantech.py command_candidates (8155812b, review on #687): collections with a known
    /// feature report of at least 17 bytes first, then - only on a vendor usage page - those whose
    /// length is unknown (null). A known length of 0 is never tried.</summary>
    public static IReadOnlyList<HidDeviceInfo> CommandCandidates(IEnumerable<HidDeviceInfo> entries, Func<HidDeviceInfo, int?> featureLength)
    {
        var known = new List<HidDeviceInfo>(); var unknown = new List<HidDeviceInfo>();
        foreach (var d in entries)
        {
            int? length = featureLength(d);
            if (length is null) { if (d.UsagePage >= 0xff00) unknown.Add(d); }
            else if (length >= 17) known.Add(d);
        }
        return [.. known, .. unknown];
    }
    public static (int Level, bool Charging, bool ChecksumOk)? ParseReply(ReadOnlySpan<byte> r, bool tenths = false,
        Action<int, int, (int Level, bool Charging, bool ChecksumOk)?>? plausibleObserver = null)
    {
        if (r.Length == 0) return null;
        bool checksum = r.Length >= 17 && r[16] == CompXProtocol.Checksum(r[..16]);
        // A span cannot be captured in a delegate: the small typed helper below
        // evaluates the same source closure and reports only actual invocations.
        if (r.Length >= 7 && r[0] == 4) return Plausible(r, 5, 6, tenths, checksum, plausibleObserver) ?? Plausible(r, 4, 5, tenths, checksum, plausibleObserver);
        if (r.Length >= 8 && r[1] == 4) return Plausible(r, 6, 7, tenths, checksum, plausibleObserver);
        return null;
    }
    private static (int Level, bool Charging, bool ChecksumOk)? Plausible(ReadOnlySpan<byte> r, int power, int charge, bool tenths, bool checksum,
        Action<int, int, (int Level, bool Charging, bool ChecksumOk)?>? observer)
    {
        (int Level, bool Charging, bool ChecksumOk)? result = null;
        if (r.Length > charge && r[power] is >= 1 and <= 100 && r[charge] <= 1)
        { int level = tenths ? r[power] * 10 : r[power]; if (level <= 100) result = (level, r[charge] == 1, checksum); }
        observer?.Invoke(power, charge, result); return result;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    // hidlist.length_at_least (fantech.py:151/154, 831e1aee #687): false only when the length is known and short.
    // A failed Windows lookup (null) is unknown and is tried; a Windows answer of 0 is a known "no input report".
    private static bool InputAtLeast(HidReportLengths? lengths, int minimum) => lengths is null || lengths.Input >= minimum;
    // A Windows answer is kept; a failed lookup (null) is asked again after
    // HidReportLengthLookup.RetrySeconds instead of being remembered for the life of the app
    // (hidlist _CAPS_RETRY_S; PR #1 review). The retry window is real elapsed time, so it runs on
    // its own monotonic source, not on the injected IClock.
    private HidReportLengths? Caps(byte[] path, CancellationToken token)
    {
        string key = Convert.ToHexString(path); token.ThrowIfCancellationRequested();
        if (caps.TryGetValue(key, out var entry) && (entry.Lengths is not null || capsMonotonic() - entry.FailedAt < HidReportLengthLookup.RetrySeconds))
            return entry.Lengths;
        var value = compx.QueryReportLengths(path, token); token.ThrowIfCancellationRequested();
        caps[key] = (value, value is null ? capsMonotonic() : 0); return value;
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = new Dictionary<string, (HidReportLengths?, double)>(caps, StringComparer.Ordinal); var outputBefore = compx.SnapshotCaps();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { caps.Clear(); foreach (var item in before) caps[item.Key] = item.Value; compx.RestoreCaps(outputBefore); throw; }
        finally { gate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging, bool ChecksumOk)?> ReadAsync(HidDeviceInfo cmdEntry, IReadOnlyList<HidDeviceInfo> entries, bool tenths = false, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(Read(cmdEntry, entries, tenths, cancellationToken)), cancellationToken);
    private Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return Task.FromResult<IReadOnlyList<DeviceStatus>>([]); }
        token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>();
        foreach (ushort pid in Pids)
        {
            // The first answering id of the original three ends their round, as before; the Invader
            // Pro's cable has its own key and is asked as well.
            if (output.Count != 0 && pid != InvaderProCable) continue;
            var entries = infos.Where(d => d.ProductId == pid).ToArray();
            (int Level, bool Charging, bool ChecksumOk)? result = null;
            // Each candidate is tried in turn: a failing first one no longer stops the right one.
            foreach (var cmd in CommandCandidates(entries, d => Caps(d.Path, token)?.Feature))
                if ((result = Read(cmd, entries, InTenths(pid), token)) is not null) break;
            if (result is not { } got) continue;
            string name = OwnName(entries) ?? (InTenths(pid) ? "Redragon Invader Pro" : "Fantech Helios Go XD5");
            diagnostics.Add($"  -> {got.Level}% charging={got.Charging}");
            output.Add(new($"fantech:{pid:x4}", name, got.Level, got.Charging, true, Name, Kind: "mouse", Via: pid is 0xfa7b or InvaderProCable ? "USB cable" : "2.4 GHz receiver"));
        }
        return Task.FromResult<IReadOnlyList<DeviceStatus>>(output);
    }
    private (int Level, bool Charging, bool ChecksumOk)? Read(HidDeviceInfo cmdEntry, IReadOnlyList<HidDeviceInfo> entries, bool tenths, CancellationToken token)
    {
        IHidDevice? cmd = null; var readers = new List<IHidDevice>();
        try
        {
            token.ThrowIfCancellationRequested(); cmd = transport.OpenPath(cmdEntry.Path); token.ThrowIfCancellationRequested();
            if (InputAtLeast(Caps(cmdEntry.Path, token), 6)) readers.Add(cmd);
            foreach (var d in entries)
            {
                if (ReferenceEquals(d, cmdEntry) || !InputAtLeast(Caps(d.Path, token), 6)) continue;
                IHidDevice? reader = null;
                try
                {
                    token.ThrowIfCancellationRequested(); reader = transport.OpenPath(d.Path); readers.Add(reader); reader = null; token.ThrowIfCancellationRequested();
                }
                catch (Exception e) when (IsIo(e)) { }
                finally { if (reader is not null) try { reader.Dispose(); } catch (Exception) { } }
            }
            int sent;
            token.ThrowIfCancellationRequested();
            try { sent = cmd.SendFeatureReport(BuildRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { sent = -1; }
            token.ThrowIfCancellationRequested(); if (sent < 0) return null;
            double end = clock.UnixSeconds + .5; (int Level, bool Charging, bool ChecksumOk)? found = null;
            while (clock.UnixSeconds < end)
            {
                foreach (var dev in readers)
                {
                    token.ThrowIfCancellationRequested(); var frame = dev.Read(64, 250); token.ThrowIfCancellationRequested(); if (frame.Length == 0) continue;
                    diagnostics.Add("  " + string.Join(" ", frame.Take(16).Select(b => b.ToString("x2"))));
                    var parsed = ParseReply(frame, tenths);
                    if (parsed is { } value && (found is null || value.ChecksumOk)) found = value;
                    if (found is { ChecksumOk: true }) return found;
                }
            }
            if (found is not null) return found;
            try
            {
                token.ThrowIfCancellationRequested(); var feature = cmd.GetFeatureReport(8, 17); token.ThrowIfCancellationRequested();
                if (ParseReply(feature, tenths) is { } result) return result;
            }
            catch (Exception e) when (IsIo(e)) { }
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally
        {
            foreach (var dev in readers) try { dev.Dispose(); } catch (Exception) { }
            if (cmd is not null && !readers.Any(d => ReferenceEquals(d, cmd))) try { cmd.Dispose(); } catch (Exception) { }
        }
        return null;
    }
}
