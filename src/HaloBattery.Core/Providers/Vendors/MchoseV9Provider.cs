using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>C-Media 291D:385D (2.4 GHz receiver) and 0D8C:0343 ("MCHOSE V9 PRO HEADSET"
/// wired USB); independent of the MCHOSE mouse protocols.
/// Sources: providers/mchose_v9.py; JoaoKSS/MCHOSE_v9_PRO_Controller mchose_qt.py
/// HIDService.query_status at 79724bf9c9f4405bbf08d5522f6006f5a044b257:146-179;
/// MCHOSE HUB BLK decoder (parseBatteryResponse$1 / resolveChargeStatus);
/// hardware captures in #326 and PR #248; tests/test_device_pr248_mchose_v9.py.
/// Exactly one 64-byte output status request; a refused write has NO 65-byte or
/// feature-report fallback, no EQ request, chosen-collection cache or persistent
/// charge cache.</summary>
public sealed class MchoseV9Provider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private const ushort ReceiverVendorId = 0x291d, ReceiverProductId = 0x385d;
    private const ushort WiredVendorId = 0x0d8c, WiredProductId = 0x0343;
    private const ushort ControlUsagePage = 0xff90, ControlUsage = 0x0001;
    private const string WiredProductName = "MCHOSE V9 PRO HEADSET";
    private const string ReceiverDisplayName = "MCHOSE V9 Pro";
    private const string WiredDisplayName = "MCHOSE V9 Pro (wired)";
    private const double KeptReadingMaxAgeSeconds = 300;
    private static readonly (ushort VendorId, ushort ProductId)[] Targets =
    [
        (WiredVendorId, WiredProductId),
        (ReceiverVendorId, ReceiverProductId),
    ];

    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? lastLive;
    public string Name => "mchose_v9";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public static byte[] MakeRequest() { var result = new byte[64]; result[0] = 0x55; result[1] = 0x65; result[2] = 1; return result; }
    public static (int Level, int Status)? ParseStatus(ReadOnlySpan<byte> reply) =>
        reply.Length >= 4 && reply[0] == 0x55 && reply[1] == 0x65 && reply[2] <= 100 ? (reply[2], reply[3]) : null;
    private static bool IsWiredTarget(HidDeviceInfo info) =>
        info.VendorId == WiredVendorId &&
        info.ProductId == WiredProductId &&
        string.Equals((info.Product ?? "").Trim(), WiredProductName, StringComparison.Ordinal);
    public static bool IsAllowed(HidDeviceInfo info) =>
        (info.VendorId == ReceiverVendorId && info.ProductId == ReceiverProductId) ||
        IsWiredTarget(info);
    private static bool IsControlCollection(HidDeviceInfo info) =>
        info.UsagePage == ControlUsagePage && info.Usage == ControlUsage;
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    public async Task<(int Level, int Status)?> ReadCollectionAsync(byte[] path, CancellationToken token = default)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        try { var result = await ReadCore(path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        finally { pollGate.Release(); }
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested();
            bool anyPresent = false;
            string? asleepDisplayName = null;
            foreach (var (vendorId, productId) in Targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<HidDeviceInfo> infos;
                try { infos = transport.Enumerate(vendorId); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    diagnostics.Add($"enumerate({vendorId:x4}): {error.Message}");
                    continue;
                }
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var group in infos.GroupBy(info => (info.VendorId, info.ProductId)))
                {
                    if (group.Key != (vendorId, productId)) continue;
                    bool wired = vendorId == WiredVendorId;
                    // Gate C-Media 0D8C:0343 tightly to exact product string AND FF90:0001 so
                    // unrelated C-Media audio devices are never written to.
                    // Real 291D:385D receivers always list FF90:0001 alongside sibling vendor pages
                    // FF82/FF21/FF22 (#326 inventory), so when FF90:0001 is present open only it
                    // (never touch siblings even when the headset is off). The >= FF00 fallback
                    // exists only for frozen legacy fixtures; do not widen it.
                    HidDeviceInfo[] columns;
                    if (wired)
                    {
                        columns = group.Where(info => IsWiredTarget(info) && IsControlCollection(info)).ToArray();
                    }
                    else
                    {
                        var control = group.Where(IsControlCollection).ToArray();
                        columns = control.Length > 0 ? control : group.Where(info => info.UsagePage >= 0xff00).ToArray();
                    }
                    if (columns.Length == 0) continue;
                    anyPresent = true;
                    string displayName = wired ? WiredDisplayName : ReceiverDisplayName;
                    foreach (var info in columns)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var got = await ReadCore(info.Path, cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (got is null) continue;
                        int status = got.Value.Status;
                        if (status == 0x1a)
                        {
                            // Keep checking the remaining transport (e.g. receiver after an asleep
                            // wired reply) so a live reading still wins over a greyed cached row.
                            asleepDisplayName ??= displayName;
                            break;
                        }
                        // Status byte mapping: PR #248 and #326 observed 0x00 on external power over
                        // the receiver (20% -> 60% rising; 02 -> 00 -> 02 on cable plug/unplug), and
                        // Halo shows 100% charging as Full; MCHOSE HUB's BLK decoder maps 0x02
                        // discharging, 0x03 charging, and 0x04 full. Other codes (such as 0x01)
                        // report unknown charging state.
                        bool full = status == 0x04;
                        bool charging = status is 0x00 or 0x03 or 0x04;
                        bool chargingKnown = status is 0x00 or 0x02 or 0x03 or 0x04;
                        string stateNote = full ? " (full)" : charging ? " (charging)" : !chargingKnown ? " (charging unknown)" : "";
                        diagnostics.Add($"  -> mchose_v9 {got.Value.Level}% status=0x{status:x2}{stateNote}");
                        lastLive = (got.Value.Level, clock.UnixSeconds);
                        return [new("mchose_v9", displayName, got.Value.Level, charging, true, Name, Kind: "headset", ChargingKnown: chargingKnown, Full: full)];
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (asleepDisplayName is not null)
            {
                if (lastLive is { } kept)
                {
                    double age = clock.UnixSeconds - kept.When;
                    if (age >= 0 && age < KeptReadingMaxAgeSeconds)
                    {
                        diagnostics.Add($"  -> mchose_v9 asleep (status=0x1a); keeping {kept.Level}% greyed");
                        return [new("mchose_v9", asleepDisplayName, kept.Level, false, false, Name, Kind: "headset", Asleep: true)];
                    }
                    lastLive = null;
                    diagnostics.Add($"  -> mchose_v9 asleep (status=0x1a); prior {kept.Level}% expired");
                }
                else
                {
                    diagnostics.Add("  -> mchose_v9 asleep (status=0x1a); no prior reading");
                }
            }
            if (!anyPresent) lastLive = null;
            return [];
        }
        finally { pollGate.Release(); }
    }
    private async Task<(int Level, int Status)?> ReadCore(byte[] path, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try
            {
                int sent = device.Write(MakeRequest()); token.ThrowIfCancellationRequested();
                if (sent < 0) { diagnostics.Add($"    write: -> {sent}"); return null; }
            }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("    write: " + error.Message); return null; }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false); byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = device.Read(64, 500); }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("    read: " + error.Message); break; }
                token.ThrowIfCancellationRequested(); if (reply.Length == 0) continue;
                var parsed = ParseStatus(reply); if (parsed is not null) return parsed;
            }
            diagnostics.Add("    no 55 65 reply"); return null;
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
    }
}

