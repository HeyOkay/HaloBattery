using System.Diagnostics;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/lamzu_sw.py: manufacturer Aurora index-4fe8914c.js SHA5895a882...
// getBatPer/setReport/getReport and env-models.json SHAf931e5e7..., TACHI
// receiver37B0:000C; issue262 IF2/FFFF:0; Dorsal55f702fc protocol.py244-260.
// No real receiver validation. Ordinary polling is unconditionally release-held.
public sealed record LamzuExperimentalReading(string Model, string Transport, int Percentage, bool? Charging, bool ChargingKnown, string ChargingBasis, string Freshness);
public sealed class LamzuSwProvider : IDeviceProvider
{
    public const ushort VendorId = 0x37b0, ProductId = 0x000c;
    public const int ReportLength = 65;
    public const double RfDelaySeconds = .1, TransactionBudgetSeconds = 4;
    public static IReadOnlySet<ushort> EnabledPids { get; } = new HashSet<ushort>();
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "lamzu_sw";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public LamzuSwProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock();
        this.caps = caps ?? (AuroraHidBackend.IsNative(transport) ? new GenericWindowsReportCaps() : null);
        monotonic = monotonicSeconds ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);
    }
    public static byte[] MakeRequest() { var request = new byte[65]; request[3] = 2; request[4] = 2; request[6] = 0x83; return request; }
    public static (int Level, bool? Charging, bool ChargingKnown)? ParseReply(ReadOnlySpan<byte> response)
    {
        ReadOnlySpan<byte> body;
        if (response.Length == 65 && response[0] == 0) body = response[1..];
        else if (response.Length == 64 && response[0] == 0xa1) body = response;
        else return null;
        if (body[0] != 0xa1 || body[2] != 2 || body[3] != 2 || body[5] != 0x83 || body[7] > 100) return null;
        bool known = body[6] is 0 or 1; return (body[7], known ? body[6] == 1 : null, known);
    }
    public static HidDeviceInfo SelectEndpoint(IReadOnlyList<HidDeviceInfo> inventory)
    {
        var selected = new Dictionary<string, HidDeviceInfo>(StringComparer.Ordinal);
        foreach (var info in inventory)
        {
            if (info.VendorId != VendorId || info.ProductId != ProductId || info.InterfaceNumber != 2 || info.UsagePage != 0xffff || info.Usage != 0) continue;
            string path;
            try { path = KeyboardReceiverIdentity.StrictUtf8.GetString(info.Path); }
            catch (DecoderFallbackException) { continue; }
            if (path.Length != 0 && !path.Contains('\0')) selected[KeyboardReceiverIdentity.CaseFold(path)] = info;
        }
        return selected.Count == 1 ? selected.Values.First() : throw new ArgumentException("expected exactly one Tachi receiver status endpoint");
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { cancellationToken.ThrowIfCancellationRequested(); diagnostics.Clear(); diagnostics.Add("[Lamzu Tachi] release hold; not enumerating or opening"); return []; }
        finally { gate.Release(); }
    }
    private void Check(double deadline, CancellationToken token)
    { token.ThrowIfCancellationRequested(); if (monotonic() >= deadline) throw new DiagnosticError("diagnostic transaction budget exhausted"); }
    private sealed class DiagnosticError(string message) : ArgumentException(message);
    public async Task<LamzuExperimentalReading?> ProbeExperimentalAsync(bool acknowledged = false, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested(); diagnostics.Clear(); diagnostics.Add("[Lamzu Tachi] experimental; real receiver behavior unverified");
            if (!acknowledged) throw new ArgumentException("experimental acknowledgement required before device access");
            IHidDevice? device = null; double deadline = monotonic() + TransactionBudgetSeconds; string phase = "enumeration";
            try
            {
                var endpoint = SelectEndpoint(transport.Enumerate(VendorId)); Check(deadline, cancellationToken);
                phase = "open"; device = transport.OpenPath(endpoint.Path); Check(deadline, cancellationToken);
                var lengths = device.GetReportLengths(); cancellationToken.ThrowIfCancellationRequested();
                if (lengths is null && caps is not null) { lengths = caps.Get(endpoint.Path); cancellationToken.ThrowIfCancellationRequested(); }
                if (lengths?.Feature is not (>= ReportLength and <= 32768)) throw new DiagnosticError("collection cannot carry the sourced 65-byte feature report");
                phase = "send"; Check(deadline, cancellationToken);
                int sent = device.SendFeatureReport(MakeRequest()); cancellationToken.ThrowIfCancellationRequested();
                if (sent != ReportLength) throw new DiagnosticError("feature request was not written in full");
                Check(deadline, cancellationToken);
                if (monotonic() + RfDelaySeconds >= deadline) throw new DiagnosticError("diagnostic transaction budget exhausted");
                await clock.DelayAsync(TimeSpan.FromSeconds(RfDelaySeconds), cancellationToken).ConfigureAwait(false); Check(deadline, cancellationToken);
                phase = "read"; var response = device.GetFeatureReport(0, lengths.Feature); Check(deadline, cancellationToken);
                if (ParseReply(response) is not { } reading) throw new DiagnosticError("no valid Aurora battery reply; payload not used");
                return new("Lamzu Tachi", "receiver", reading.Level, reading.Charging, reading.ChargingKnown, reading.ChargingKnown ? "Aurora reply flag" : "unknown flag", "unverified");
            }
            catch (Exception e) when (VendorHid.IsIo(e) || e is InvalidOperationException or NullReferenceException)
            { diagnostics.Add($"phase={phase}: " + (e is DiagnosticError ? e.Message : e.GetType().Name)); return null; }
            finally
            {
                if (device is not null)
                    try { device.Dispose(); }
                    catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("native close incomplete"); throw; }
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        finally { gate.Release(); }
    }
}
