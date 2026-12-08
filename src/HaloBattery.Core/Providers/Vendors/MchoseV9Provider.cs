using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>C-Media 291D:385D only; independent of the MCHOSE mouse protocols.
/// Source: providers/mchose_v9.py; JoaoKSS/MCHOSE_v9_PRO_Controller mchose_qt.py
/// HIDService.query_status at 79724bf9c9f4405bbf08d5522f6006f5a044b257:146-179;
/// tests/test_device_pr248_mchose_v9.py. Exactly one 64-byte output status request;
/// a refused write has NO 65-byte or feature-report fallback, no EQ request,
/// chosen-collection cache or persistent charge cache is present in Python.</summary>
public sealed class MchoseV9Provider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "mchose_v9";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public static byte[] MakeRequest() { var result = new byte[64]; result[0] = 0x55; result[1] = 0x65; result[2] = 1; return result; }
    public static (int Level, int Status)? ParseStatus(ReadOnlySpan<byte> reply) =>
        reply.Length >= 4 && reply[0] == 0x55 && reply[1] == 0x65 && reply[2] <= 100 ? (reply[2], reply[3]) : null;
    public static bool IsAllowed(HidDeviceInfo info) => info.VendorId == 0x291d && info.ProductId == 0x385d;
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
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x291d); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var group in infos.GroupBy(info => (info.VendorId, info.ProductId)))
            {
                if (group.Key != ((ushort)0x291d, (ushort)0x385d)) continue;
                string product = (group.First().Product ?? "").Trim(); var columns = group.Where(info => info.UsagePage >= 0xff00);
                foreach (var info in columns)
                {
                    cancellationToken.ThrowIfCancellationRequested(); var got = await ReadCore(info.Path, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested(); if (got is null) continue;
                    bool charging = got.Value.Status == 0;
                    diagnostics.Add($"  -> mchose_v9 {got.Value.Level}% status=0x{got.Value.Status:x2}" + (charging ? " (charging)" : ""));
                    return [new("mchose_v9", product.Length == 0 ? "MCHOSE V9 Pro" : product, got.Value.Level, charging, true, Name, Kind: "headset")];
                }
            }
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

