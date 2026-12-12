using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/endgame_4k.py and endgame4k_protocol.py source references. A1
// successful replies have no documented command/target echo; stale success and
// persistent status08 recovery remain unresolved. Ordinary polling is HELD.
public sealed record Endgame4kReading(string Model, string MousePid, string FirmwareBytes, string Transport, int? Percentage, bool? Charging, bool ChargingKnown, string ChargingBasis, IReadOnlyList<int> Samples, string Freshness);
public sealed class Endgame4kProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x1970] = "Endgame Gear 4K receiver", [0x1968] = "Endgame Gear XM2w 4k", [0x1982] = "Endgame Gear XM2w 4k v2" };
    public static IReadOnlySet<ushort> EnabledPids { get; } = new HashSet<ushort>();
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double>? monotonic;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "endgame_4k";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public Endgame4kProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = monotonicSeconds; sessions = AuroraHidBackend.Sessions(transport); }
    public static HidDeviceInfo SelectEndpoint(IReadOnlyList<HidDeviceInfo> inventory, string transport)
    {
        if (transport is not ("receiver" or "wired")) throw new ArgumentException("select receiver or wired transport explicitly");
        var selected = new Dictionary<string, HidDeviceInfo>(StringComparer.Ordinal);
        foreach (var info in inventory)
        {
            if (info.VendorId != Endgame4kProtocol.VendorId || info.UsagePage != 0xff01 || info.Usage != 2 ||
                (transport == "receiver" ? info.ProductId != Endgame4kProtocol.Receiver : !Endgame4kProtocol.Models.ContainsKey(info.ProductId))) continue;
            string path; try { path = KeyboardReceiverIdentity.StrictUtf8.GetString(info.Path); } catch (DecoderFallbackException) { continue; }
            if (path.Length != 0 && !path.Contains('\0')) selected[KeyboardReceiverIdentity.CaseFold(path)] = info;
        }
        return selected.Count == 1 ? selected.Values.First() : throw new Endgame4kProtocol.ProtocolError("expected exactly one endpoint on the selected transport");
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { cancellationToken.ThrowIfCancellationRequested(); diagnostics.Clear(); diagnostics.Add("[Endgame 4K] release hold; not enumerating or opening"); return []; }
        finally { gate.Release(); }
    }
    public async Task<Endgame4kReading?> ProbeExperimentalAsync(string selectedTransport, bool acknowledged = false, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested(); diagnostics.Clear(); diagnostics.Add("[Endgame 4K] experimental; reply freshness unverified");
            if (!acknowledged) throw new ArgumentException("experimental acknowledgement required before device access");
            if (selectedTransport is not ("receiver" or "wired")) throw new ArgumentException("select receiver or wired transport explicitly");
            IHyperXSession? device = null; Endgame4kProtocol.Reader? reader = null; string phase = "enumeration";
            try
            {
                var endpoint = SelectEndpoint(transport.Enumerate(Endgame4kProtocol.VendorId), selectedTransport); cancellationToken.ThrowIfCancellationRequested();
                phase = "open"; device = sessions.Open(endpoint.Path); cancellationToken.ThrowIfCancellationRequested(); reader = new(device, clock, monotonic);
                phase = "identity"; var (pid, firmware) = Endgame4kProtocol.Identity(await reader.ExchangeAsync(Endgame4kProtocol.IdentityCommand, cancellationToken).ConfigureAwait(false));
                bool wired = selectedTransport == "wired";
                if (wired && pid != endpoint.ProductId) throw new Endgame4kProtocol.ProtocolError("cabled identity does not match selected device");
                phase = "battery"; int sample = Endgame4kProtocol.Battery(await reader.ExchangeAsync(Endgame4kProtocol.BatteryCommand, cancellationToken).ConfigureAwait(false));
                return new(Endgame4kProtocol.Models[(ushort)pid], pid.ToString("x4"), firmware, selectedTransport, wired ? null : sample, wired ? true : null, false, wired ? "USB connection inference" : "unknown", wired ? [] : [sample], "unverified");
            }
            catch (Exception error) when (VendorHid.IsIo(error) || error is InvalidCastException)
            { diagnostics.Add($"phase={phase}: " + (error is Endgame4kProtocol.ProtocolError ? error.Message : error.GetType().Name)); return null; }
            finally
            {
                if (reader is not null) diagnostics.Add($"command={reader.Command?.ToString() ?? "None"} reply_count={reader.ReplyCount} length={reader.LastLength} status={(reader.LastStatus is int status ? $"0x{status:x2}" : "unknown")}");
                if (device is not null) try { device.Dispose(); } catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("native close incomplete"); throw; }
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        finally { gate.Release(); }
    }
}
