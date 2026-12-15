using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>FIFINE HT6 on its 2.4 GHz dongle, 3142:00C3. Clean-room port of qu1ncky/BatteryTray
/// src/providers/headset.rs @0d0cb99 (MIT; spec "fifine-ht6", <c>status_5565</c> / <c>mhub_status</c>): the dongle takes
/// the MCHOSE X9's status request, the 64-byte output report <c>55 65 01</c> on the FF90:0001 collection, and answers
/// <c>55 65 &lt;level&gt; &lt;status&gt;</c>, with M HUB's states 02 on battery, 03 charging, 04 full. Status 1A means
/// the dongle has lost its headset (asleep or out of range): the last level stays greyed for at most 300 s. Other
/// <c>55 xx</c> reports on the same collection (55 0A when the headset is switched off) and 55 65 reports with a status
/// nobody has named are not answers. Untested there and here. A class of its own (Settings toggle of the MCHOSE V9 Pro
/// headset reader, <c>mchose_v9</c>) so that reader's pinned enumeration stays unchanged.</summary>
public sealed class FifineHt6Provider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null) : IDeviceProvider
{
    public const ushort VendorId = 0x3142, ProductId = 0x00c3;
    public const string Key = "fifine:3142:00c3", DisplayName = "FIFINE HT6";
    public const double AsleepKeepSeconds = 300;
    public const byte HeadsetLost = 0x1a;
    private const int MaxReads = 6;
    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly Func<double> monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public string Name => "mchose_v9";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <summary>A 55 65 report that answers the request: level 0-100 and a status this dongle is known to send
    /// (02, 03, 04, or 1A for a lost headset). Anything else is waited through.</summary>
    public static (int Level, byte Status)? ParseReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length < 4 || reply[0] != 0x55 || reply[1] != 0x65) return null;
        byte status = reply[3];
        if (status == HeadsetLost) return (reply[2], status);
        return status is 2 or 3 or 4 && reply[2] <= 100 ? (reply[2], status) : null;
    }
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            var columns = infos.Where(info => info.VendorId == VendorId && info.ProductId == ProductId && info.UsagePage == 0xff90 && info.Usage == 1).ToArray();
            if (columns.Length == 0) { last = null; return []; }
            bool lost = false;
            foreach (var info in columns)
            {
                diagnostics.Add($"[FIFINE HT6] iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
                var got = Read(info.Path, cancellationToken); cancellationToken.ThrowIfCancellationRequested();
                if (got is not { } reply) continue;
                if (reply.Status == HeadsetLost) { lost = true; continue; }
                bool full = reply.Status == 4, charging = reply.Status is 3 or 4;
                last = (reply.Level, monotonic());
                return [new(Key, DisplayName, reply.Level, charging, true, Name, Kind: "headset", Full: full)];
            }
            if (lost && last is { } held && monotonic() - held.When is >= 0 and < AsleepKeepSeconds)
            {
                diagnostics.Add($"  headset lost (status 1a); keeping {held.Level}% greyed");
                return [new(Key, DisplayName, held.Level, false, false, Name, Kind: "headset", Asleep: true, ChargingKnown: false)];
            }
            if (lost) { diagnostics.Add("  headset lost (status 1a)"); last = null; }
            return [];
        }
        finally { gate.Release(); }
    }

    private (int Level, byte Status)? Read(byte[] path, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            int sent = device.Write(MchoseV9Provider.MakeRequest()); token.ThrowIfCancellationRequested();
            if (sent < 0) { diagnostics.Add($"  write: -> {sent}"); return null; }
            for (int i = 0; i < MaxReads; i++)
            {
                token.ThrowIfCancellationRequested(); var reply = device.Read(64, 500); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) break;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 8));
                if (ParseReply(reply) is { } got) return got;
            }
            diagnostics.Add("  no 55 65 reply"); return null;
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
    }
}
