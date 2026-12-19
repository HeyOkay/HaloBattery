using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/compx_mice.py: Sharkoon Skiller SGM50W and Zenith Pro on their Compx 2.4 GHz
// receivers. Both use the shared 17-byte Compx power frame (08 04, checksum 0x55 - sum of
// bytes 0..15) on different transports:
// * Sharkoon 260D:1125: the request goes as a FEATURE report on FF02:0002; the mouse answers
//   on the FF01:0000 input collection, starting 09 04 00, percentage in byte 6 and charging
//   in byte 7, no reply checksum.
// * Zenith Pro 260D:1114 receiver / 260D:1143 cable: an OUTPUT report on FF02:0002, answered
//   on the same collection as 08 04 ..., percentage byte 6, charging byte 7, millivolts 8-9,
//   the whole 17-byte frame summing to 0x55.
// Read-only: only the power query is sent. Sources: BatteryHub 1.1.2 src/drivers/dareu.cpp
// (the EM901X loop also covers 1125, named there as the Sharkoon) and src/drivers/zenith.cpp
// (observed on hardware, sent by Zenith's "Segment" software). Untried in this app.
// DAREU's own "Jm" mice use the same output-report exchange: OpenMouse-Project/mouse-protocol
// src/dareu/index.ts + src/drivers/dareu/hid.ts and docs/dareu-a950-pro-mg.md /
// docs/dareu-a950-wing.md @fbb6b751 (AGPL-3.0, facts only). Report 8, command 04, a 16-byte
// body whose sum with the report id is 0x55 (the same checksum), answered on the same ff02:0002
// collection with the level in byte 5 and a status in byte 6 (bytes 6 and 7 here, after the
// report id). 1114 is also DAREU's A950 PRO Mg receiver (TM265Dongle) there; 1154 (8K receiver)
// and 1196 (A950 Wing cable) were read on hardware there, 1117 (A950 PRO Mg cable) was not.
public sealed class CompxMiceProvider : IDeviceProvider
{
    public const ushort VendorId = 0x260d, SharkoonPid = 0x1125, ZenithReceiverPid = 0x1114, ZenithCablePid = 0x1143;
    public const ushort DareuProMgCablePid = 0x1117, DareuWingCablePid = 0x1196, Dareu8kReceiverPid = 0x1154;
    public const int Interface = 1, ReportLength = 17;
    public const ushort CommandPage = 0xff02, CommandUsage = 0x0002, ReplyPage = 0xff01, ReplyUsage = 0x0000;
    public const double TimeoutSeconds = 1.0, AsleepKeepSeconds = 300;
    private const int ReadTimeoutMs = 100;
    /// <param name="JmStatus">DAREU Jm status byte: only 1 and 2 mean charging, 0 not charging,
    /// anything else leaves charging unknown (ParseJmPower).</param>
    /// <param name="AnyInterface">The ff02:0002 collection may sit on any interface (the DAREU
    /// sources name no interface number); still exactly one such collection.</param>
    public sealed record Model(string Name, string Key, bool Feature, bool JmStatus = false, bool AnyInterface = false);
    public static IReadOnlyDictionary<ushort, Model> Models { get; } = new Dictionary<ushort, Model>
    {
        [SharkoonPid] = new("Sharkoon Skiller SGM50W", "compx:1125", true),
        [ZenithCablePid] = new("Zenith Pro", "compx:zenith", false),
        // The shared receiver keeps its name and key (golden records pin both); its status byte
        // follows DAREU's Jm definition, since DAREU ships the same receiver.
        [ZenithReceiverPid] = new("Zenith Pro", "compx:zenith", false, JmStatus: true),
        // Each DAREU id keeps its own icon: the 1154 receiver pairs with several mice, and no
        // cable-to-receiver handoff has been observed.
        [DareuProMgCablePid] = new("DAREU A950 PRO Mg (USB cable)", "compx:1117", false, JmStatus: true, AnyInterface: true),
        [DareuWingCablePid] = new("DAREU A950 Wing (USB cable)", "compx:1196", false, JmStatus: true, AnyInterface: true),
        [Dareu8kReceiverPid] = new("DAREU mouse (8K receiver)", "compx:1154", false, JmStatus: true, AnyInterface: true),
    };
    /// <summary>Cable first: while both are present the cable is the one that charges.</summary>
    public static IReadOnlyList<ushort> Order { get; } = [ZenithCablePid, SharkoonPid, ZenithReceiverPid, DareuProMgCablePid, DareuWingCablePid, Dareu8kReceiverPid];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<HidDeviceInfo, HidReportLengths?> declaredLengths;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool? Charging, double When)> last = new(StringComparer.Ordinal);
    public string Name => "compx";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="declaredLengths">The enumeration's report lengths. hidapi 0.15 on Windows leaves them
    /// out, so by default they are unknown (0 or missing counts as unknown, as in Python).</param>
    /// <param name="monotonicSeconds">The reply deadline's clock (default: a stopwatch, or the injected test clock).</param>
    public CompxMiceProvider(IHidTransport transport, IClock? clock = null, Func<HidDeviceInfo, HidReportLengths?>? declaredLengths = null,
        Func<double>? monotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); sessions = AuroraHidBackend.Sessions(transport); this.declaredLengths = declaredLengths ?? (_ => null); }
    public void ForgetLastReadings() => last.Clear();

    /// <summary>The Sharkoon reply: 09 04 00, percentage in byte 6, charging in byte 7.</summary>
    public static (int Level, bool Charging)? ParseReply09(ReadOnlySpan<byte> r)
    {
        if (r.Length < ReportLength || r[0] != 0x09 || r[1] != 0x04 || r[2] != 0x00) return null;
        return r[6] > 100 ? null : (r[6], r[7] != 0);
    }
    /// <summary>A DAREU Jm power reply: the CompX frame checks, then the status byte as DAREU's
    /// Energy page defines it (OpenMouse drivers/dareu/hid.ts batteryState @fbb6b751): 1 or 2
    /// charging, 0 not charging, any other value unknown (null).</summary>
    public static (int Level, bool? Charging)? ParseJmPower(ReadOnlySpan<byte> r)
    {
        if (CompXProtocol.ParsePower(r) is not { } power) return null;
        return (power.Level, r[7] switch { 0 => false, 1 or 2 => true, _ => null });
    }
    private static bool AtLeast(int? value) => (value is int n && n != 0 ? n : ReportLength) >= ReportLength;
    /// <summary>The one feature/input pair (Sharkoon) or one in-out collection (Zenith); null when absent or ambiguous.</summary>
    public (HidDeviceInfo Command, HidDeviceInfo Reply)? Collections(IReadOnlyList<HidDeviceInfo> infos, ushort pid, bool feature, bool anyInterface = false)
    {
        var mine = infos.Where(d => d.ProductId == pid && (anyInterface || d.InterfaceNumber == Interface)).ToArray();
        if (feature)
        {
            var cmd = mine.Where(d => d.UsagePage == CommandPage && d.Usage == CommandUsage && AtLeast(declaredLengths(d)?.Feature)).ToArray();
            var rep = mine.Where(d => d.UsagePage == ReplyPage && d.Usage == ReplyUsage && AtLeast(declaredLengths(d)?.Input)).ToArray();
            return cmd.Length == 1 && rep.Length == 1 ? (cmd[0], rep[0]) : null;
        }
        var both = mine.Where(d => d.UsagePage == CommandPage && d.Usage == CommandUsage && AtLeast(declaredLengths(d)?.Input) && AtLeast(declaredLengths(d)?.Output)).ToArray();
        return both.Length == 1 ? (both[0], both[0]) : null;
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or InvalidOperationException;
    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Follow-up review on #842 (same rule as the Wraith reader's keys): the poll's readings are staged and
            // join the asleep-hold cache only after the last cancellation check, so a poll cancelled after reading one
            // id (or after its last read) never shows its level greyed on the next poll.
            var read = new Dictionary<string, (int Level, bool? Charging, double When)>(StringComparer.Ordinal);
            var result = Poll(read, cancellationToken); cancellationToken.ThrowIfCancellationRequested();
            foreach (var item in read) last[item.Key] = item.Value;
            return result;
        }
        finally { gate.Release(); }
    }

    private (int Level, bool Charging)? ReadFeature(byte[] commandPath, byte[] replyPath, CancellationToken token)
    {
        IHyperXSession? command = null, reply = null;
        try
        {
            command = sessions.Open(commandPath);
            reply = sessions.Open(replyPath);
            command.SendFeatureReport(CompXProtocol.MakeRequest());
            double end = monotonic() + TimeoutSeconds;
            while (monotonic() < end)
            {
                token.ThrowIfCancellationRequested();
                var r = reply.Read(ReportLength, ReadTimeoutMs);
                if (r.Length == 0) continue;
                if (ParseReply09(r) is { } got) { diagnostics.Add("  09 reply: " + Hex(r, 10)); return got; }
            }
            diagnostics.Add("  no 09 04 reply");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  feature read: " + e.Message); return null; }
        finally
        {
            foreach (var dev in new[] { command, reply }) if (dev is not null) try { dev.Dispose(); } catch { }
        }
    }
    private (int Level, bool? Charging)? ReadOutput(byte[] path, bool jm, CancellationToken token)
    {
        IHyperXSession? dev = null;
        try
        {
            dev = sessions.Open(path);
            dev.Write(CompXProtocol.MakeRequest());
            double end = monotonic() + TimeoutSeconds;
            while (monotonic() < end)
            {
                token.ThrowIfCancellationRequested();
                var r = dev.Read(ReportLength, ReadTimeoutMs);
                if (r.Length == 0) continue;
                (int Level, bool? Charging)? got = jm ? ParseJmPower(r) : CompXProtocol.ParsePower(r) is { } p ? (p.Level, p.Charging) : null;
                if (got is { } reading) { diagnostics.Add("  08 reply: " + Hex(r, 10) + (reading.Charging is null ? $" (status {r[7]}: charging unknown)" : "")); return reading; }
            }
            diagnostics.Add("  no 08 04 reply with a 0x55 sum");
            return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  output read: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    /// <param name="read">Receives this poll's readings by key; PollAsync commits them to the cache.</param>
    private IReadOnlyList<DeviceStatus> Poll(Dictionary<string, (int Level, bool? Charging, double When)> read, CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested();
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        var output = new List<DeviceStatus>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (ushort pid in Order)
        {
            token.ThrowIfCancellationRequested();
            var model = Models[pid];
            if (done.Contains(model.Key)) continue;
            if (Collections(infos, pid, model.Feature, model.AnyInterface) is not { } pair) continue;
            diagnostics.Add($"[Compx] pid={pid:x4} '{model.Name}' iface={pair.Command.InterfaceNumber} {pair.Command.UsagePage:x4}:{pair.Command.Usage:x4}");
            (int Level, bool? Charging)? got = model.Feature
                ? ReadFeature(pair.Command.Path, pair.Reply.Path, token) is { } f ? (f.Level, f.Charging) : null
                : ReadOutput(pair.Command.Path, model.JmStatus, token);
            if (got is not { } reading)
            {
                if (last.TryGetValue(model.Key, out var cached) && clock.UnixSeconds - cached.When < AsleepKeepSeconds)
                    output.Add(new(model.Key, model.Name, cached.Level, cached.Charging ?? false, false, Name, Kind: "mouse", ChargingKnown: cached.Charging is not null));
                continue;
            }
            read[model.Key] = (reading.Level, reading.Charging, clock.UnixSeconds);
            done.Add(model.Key);
            output.Add(new(model.Key, model.Name, reading.Level, reading.Charging ?? false, true, Name, Kind: "mouse", ChargingKnown: reading.Charging is not null));
        }
        return output;
    }
}
