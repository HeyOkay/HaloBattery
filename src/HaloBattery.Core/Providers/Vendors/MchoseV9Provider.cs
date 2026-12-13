using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>C-Media 291D:385D (2.4 GHz receiver) and 0D8C:0343 ("MCHOSE V9 PRO HEADSET"
/// wired USB); independent of the MCHOSE mouse protocols.
/// Sources: providers/mchose_v9.py; JoaoKSS/MCHOSE_v9_PRO_Controller mchose_qt.py
/// HIDService.query_status at 79724bf9c9f4405bbf08d5522f6006f5a044b257:146-179;
/// MCHOSE HUB BLK decoder (parseBatteryResponse$1 / resolveChargeStatus) and live HUB UI;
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
    private static readonly (ushort VendorId, ushort ProductId)[] Targets =
    [
        (WiredVendorId, WiredProductId),
        (ReceiverVendorId, ReceiverProductId),
    ];

    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, string Name)? lastLive;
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
                    // On 291D:385D, when FF90:0001 is present open only FF90:0001 (never touch
                    // FF82/FF21/FF22 even when the headset is off); keep >= FF00 fallback only
                    // when no FF90:0001 collection is enumerated (frozen legacy fixtures).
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
                    string product = (columns[0].Product ?? "").Trim();
                    string displayName = product.Length == 0 ? "MCHOSE V9 Pro" : product;
                    foreach (var info in columns)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var got = await ReadCore(info.Path, cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (got is null) continue;
                        int status = got.Value.Status;
                        if (status == 0x1a)
                        {
                            if (lastLive is { } kept)
                            {
                                diagnostics.Add($"  -> mchose_v9 asleep (status=0x{status:x2}); keeping {kept.Level}% greyed");
                                return [new("mchose_v9", kept.Name, kept.Level, false, false, Name, Kind: "headset", Asleep: true)];
                            }
                            diagnostics.Add($"  -> mchose_v9 asleep (status=0x{status:x2}); no prior reading");
                            break;
                        }
                        // MCHOSE HUB BLK decoder (parseBatteryResponse$1 / resolveChargeStatus)
                        // and live HUB UI on 55 65 64 00: 0x02 discharging, 0x03 charging,
                        // 0x04 full, 0x00 and other codes unknown charging state.
                        bool full = status == 0x04;
                        bool charging = status is 0x03 or 0x04;
                        bool chargingKnown = status is 0x02 or 0x03 or 0x04;
                        string stateNote = full ? " (full)" : charging ? " (charging)" : !chargingKnown ? " (charging unknown)" : "";
                        diagnostics.Add($"  -> mchose_v9 {got.Value.Level}% status=0x{status:x2}{stateNote}");
                        lastLive = (got.Value.Level, displayName);
                        return [new("mchose_v9", displayName, got.Value.Level, charging, true, Name, Kind: "headset", ChargingKnown: chargingKnown, Full: full)];
                    }
                }
            }
            if (!anyPresent) lastLive = null;
            cancellationToken.ThrowIfCancellationRequested(); return [];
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

