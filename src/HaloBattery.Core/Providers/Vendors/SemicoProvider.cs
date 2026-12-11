using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/semico.py (#576); BatteryHub 1.1.1 src/drivers/semico.cpp
// (GPL-3.0-or-later; protocol reference only), itself from openajazz PROTOCOL.md
// and Kraber. Only the status query [00][AA 55 CC 33][0E] is written. The state
// byte is 1 while charging and on battery, so charging comes ONLY from the X98 /
// AK820 Max Plus cable ids being enumerated; without them the charger is unknown.
public sealed class SemicoProvider : IDeviceProvider
{
    public const ushort VendorId = 0x1a2c, Dongle = 0x8fff, X98Cable = 0xa034, Ak820Cable = 0xa036;
    public const int ReportLength = 65;
    /// <summary>Shortest Windows report lengths the exchange fits in: the status reply up to its state
    /// byte (AA 55 CC 33 0E level state) and report id 0 plus the five command bytes. Longer is accepted.</summary>
    public const int MinInputLength = 7, MinOutputLength = 6;
    public const double ReadDeadlineSeconds = .6, AsleepKeepSeconds = 1800;
    public const string Key = "semico:1a2c";
    public static IReadOnlyDictionary<ushort, string> Names { get; } = new Dictionary<ushort, string>
        { [X98Cable] = "Attack Shark X98", [Ak820Cable] = "AJAZZ AK820 Max Plus" };
    public static IReadOnlyList<ushort> Pids { get; } = [Dongle, X98Cable, Ak820Cable];
    private static readonly byte[] Command = [0xaa, 0x55, 0xcc, 0x33, 0x0e];
    private readonly IHidTransport transport;
    private readonly Func<double> monotonic;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (string Name, int Level, double When)? last;
    public string Name => "semico";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <param name="monotonicSeconds">Reply deadlines and the asleep hold window (default: a stopwatch, or the injected test clock).</param>
    public SemicoProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null,
        Func<double>? monotonicSeconds = null)
    {
        this.transport = transport; monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] MakeRequest() { var r = new byte[ReportLength]; Command.CopyTo(r, 1); return r; }

    public static byte[] StripId(ReadOnlySpan<byte> report) =>
        report.Length > 1 && report[0] == 0 && report[1] == 0xaa ? report[1..].ToArray() : report.ToArray();

    /// <summary>(online, percent) from a status reply, or null when it is not one.</summary>
    public static (bool Online, int Level)? ParseStatus(ReadOnlySpan<byte> report)
    {
        var b = StripId(report);
        if (b.Length < 7 || !b.AsSpan(0, 5).SequenceEqual(Command)) return null;
        int state = b[6], level = b[5];
        if (state > 3 || level > 100) return null;
        return (state != 0, level);
    }

    public IReadOnlyList<HidDeviceInfo> Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token = default)
    {
        return infos.Where(d => Pids.Contains(d.ProductId) && d.InterfaceNumber == 0 && d.UsagePage == 0xff02 && d.Usage == 0x0002
                && BatteryHubHid.Fits(caps, d, HidReportField.Input, MinInputLength, token)
                && BatteryHubHid.Fits(caps, d, HidReportField.Output, MinOutputLength, token))
            .OrderBy(d => d.ProductId == Dongle ? 0 : 1).ToArray();
    }

    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; throw; } finally { gate.Release(); }
    }

    private (bool Online, int Level)? Query(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            for (int i = 0; i < 4; i++) { token.ThrowIfCancellationRequested(); if (device.Read(ReportLength, 30).Length == 0) break; }
            token.ThrowIfCancellationRequested(); BatteryHubHid.Write(device, MakeRequest(), nativeWriteErrorsAsNegative);
            double deadline = monotonic() + ReadDeadlineSeconds;
            while (monotonic() < deadline)
            {
                token.ThrowIfCancellationRequested(); var reply = device.Read(ReportLength, 100); token.ThrowIfCancellationRequested();
                if (reply.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(reply, 10));
                if (ParseStatus(reply) is { } parsed) return parsed;
            }
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => Poll(cancellationToken), cancellationToken);

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var candidates = Pick(infos, token);
        if (candidates.Count == 0) { last = null; return []; }
        var cable = infos.FirstOrDefault(d => Names.ContainsKey(d.ProductId));
        ushort? cablePid = cable?.ProductId;
        string? name = cablePid is ushort known ? Names[known] : null;
        foreach (var d in candidates)
        {
            diagnostics.Add($"[Semico] pid={d.ProductId:x4} iface={d.InterfaceNumber}");
            if (Query(d.Path, token) is not { } parsed) continue;
            token.ThrowIfCancellationRequested();
            if (!parsed.Online) { diagnostics.Add("  keyboard is offline"); continue; }
            if (name is null)
            {
                string product = (d.Product ?? "").Trim();
                name = product.Length != 0 && product is not ("2.4 Wireless Device" or "USB Gaming Keyboard") ? product : "Wireless keyboard";
            }
            // the cable id is present only while the keyboard is cabled to this PC
            bool onCable = cablePid is not null;
            last = (name, parsed.Level, monotonic());
            return [new(Key, name, parsed.Level, onCable, true, "semico", Kind: "keyboard", ChargingKnown: onCable)];
        }
        // A keyboard that stopped answering is asleep or off: its kept reading is greyed out without
        // a charging state, like Pulsar's and Rapoo's (PR #1 review). The cable id that once meant
        // charging says nothing about a keyboard that no longer answers.
        if (last is { } old && monotonic() - old.When <= AsleepKeepSeconds)
            return [new(Key, old.Name, old.Level, false, false, "semico", Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, Asleep: true)];
        last = null;
        return [];
    }
}
