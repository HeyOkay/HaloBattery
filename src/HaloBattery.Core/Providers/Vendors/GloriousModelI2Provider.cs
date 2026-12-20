using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Glorious Model I 2 Wireless on its 2.4 GHz receiver (093A:821D). Listen-only: the receiver sends
/// input report 6, <c>06 FB &lt;percent&gt; &lt;toggle&gt; 00 00 00 00</c>, on its vendor collection FF00:FF00
/// (interface 1) by itself, every 20-40 s while the mouse is used, and answers no battery query. That collection
/// has no output or feature report (Windows caps 8/0/0), so Halo never writes to it: it keeps one read-only handle
/// open between polls (Windows hands each handle its own copy of every input report) and shows the last level it
/// heard.
/// <para>Sources, facts only, no code copied: tvollstaedt/glorious-i2-battery @1ebd2d5c README (GPL-2.0; derived
/// from Glorious CORE 2.1.21's MouseI2DeviceHandler and checked on the mouse), Krodity/glorious-i2 @381b15d7
/// PROTOCOL.md "Input reports" (MIT), and BatteryHub src/drivers/glorious_model_i2.cpp @2c90c5c0 (GPL-3.0,
/// protocol reference only; its device-request forms list the 8/0/0 caps). Byte 3 flips between 0 and 1 on
/// consecutive frames; Glorious CORE shows it as "charging", all three sources say it is not, so Halo ignores it.
/// The trailing <c>06 00 ..</c> frame and the button/profile frames (<c>06 F9</c>, <c>06 F6</c>) are not battery
/// frames. On its cable (093A:821A) the mouse sends no frames at all, so the cable's presence marks the last level
/// as charging. Once the cable is gone that level is from before the charge, so it is never shown as current again:
/// until the first frame heard after the cable, the icon says the level isn't reported yet. Bluetooth (093A:821B)
/// uses another layout and is not read here.</para></summary>
public sealed class GloriousModelI2Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
    Func<double>? monotonicSeconds = null) : IDeviceProvider
{
    public const ushort VendorId = 0x093a, Receiver = 0x821d, Cable = 0x821a, VendorPage = 0xff00, VendorUsage = 0xff00;
    public const int Interface = 1, InputLength = 8;
    /// <summary>A frame older than this means the mouse stopped sending (asleep or off): it is then shown greyed
    /// with its last level for <see cref="AsleepKeepSeconds"/>, and dropped after that.</summary>
    public const double FreshSeconds = 90, AsleepKeepSeconds = 300;
    /// <summary>The listener closes its handle by itself once no poll has come for this long (the type was turned
    /// off, or Halo stopped polling). The next poll opens a fresh one.</summary>
    public const double ListenLeaseSeconds = 900;
    public const string Key = "glorious:model-i-2", DisplayName = "Glorious Model I 2 Wireless";
    private readonly IGenericHidReportCaps caps = caps ?? new GenericWindowsReportCaps();
    private readonly Func<double> monotonic = Shared.ProviderMonotonic.Resolve(monotonicSeconds, clock ?? new SystemClock());
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private GloriousModelI2Listener? listener;
    private double lastPoll;
    private (int Level, double When)? last;
    private byte[]? lastPath;
    // The last poll that saw the cable, and the first poll after it that didn't; both cleared by a frame heard later.
    private double? cableSeen, unplugged;
    public string Name => "glorious";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    /// <summary>The level in a battery frame, or null for any other report.</summary>
    public static int? ParseFrame(ReadOnlySpan<byte> report) => report.Length >= 3 && report[0] == 6 && report[1] == 0xfb && report[2] <= 100 ? report[2] : null;
    public static bool IsBatteryCollection(HidDeviceInfo info) => info.VendorId == VendorId && info.ProductId == Receiver &&
        info.InterfaceNumber == Interface && info.UsagePage == VendorPage && info.Usage == VendorUsage;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            if (!infos.Any(info => info.ProductId == Receiver)) { Forget(); return []; }
            diagnostics.Add($"[Glorious Model I 2] receiver {VendorId:x4}:{Receiver:x4}");
            var target = Pick(infos, cancellationToken);
            if (target is null) { diagnostics.Add("  no interface-1 FF00:FF00 collection with the 8-byte battery report: nothing to listen to"); Forget(); return []; }
            if (lastPath is not null && !lastPath.AsSpan().SequenceEqual(target.Path)) last = null;
            lastPath = target.Path.ToArray();
            EnsureListening(target.Path);
            if (listener is { } running && running.Path.AsSpan().SequenceEqual(target.Path))
            {
                var heard = running.Snapshot();
                // A listener only ever replaces an older one, so its last frame is the newest heard.
                if (heard.Level is int level) last = (level, heard.When);
                diagnostics.Add($"  battery reports heard: {heard.Frames}" + (heard.Frame.Length == 0 ? "" : ", last " + heard.Frame) + (running.Running ? "" : " (listener stopped)"));
            }
            bool cable = infos.Any(info => info.ProductId == Cable);
            if (cable)
            {
                cableSeen = monotonic(); unplugged = null;
                // No frame comes while the cable is in; the level stays the one heard on the receiver.
                diagnostics.Add($"  the mouse is on its cable ({Cable:x4}): it sends no battery report there, so the level is the last one heard");
                return [last is { } before
                    ? new(Key, DisplayName, before.Level, true, Source: Name, Kind: "mouse", Approx: $"charging (about {before.Level}% before it was plugged in)",
                        UiMessage: "state.charging_was", UiParams: new Dictionary<string, object?> { ["level"] = before.Level })
                    : new(Key, DisplayName, Charging: true, Source: Name, Kind: "mouse", Approx: "charging (level not reported while charging)", UiMessage: "state.charging_level_unknown")];
            }
            if (cableSeen is { } seen)
            {
                // The mouse sends nothing on its cable, so a frame newer than the last poll that saw the cable came after
                // the unplug and is current again. Until then the last level is the one from before charging.
                if (last is { } after && after.When > seen) { cableSeen = null; unplugged = null; }
                else
                {
                    double now = monotonic(), since = now - (unplugged ??= now);
                    if (since <= FreshSeconds + AsleepKeepSeconds)
                    {
                        diagnostics.Add($"  off the cable for {since:F0} s with no battery report since: the level from before charging is out of date, waiting for the next report");
                        return [new(Key, DisplayName, Source: Name, Approx: "connected, battery level not reported yet", Kind: "mouse", ChargingKnown: false, UiMessage: "state.pending")];
                    }
                    diagnostics.Add($"  off the cable for {since:F0} s with no battery report since: asleep or off");
                    return [];
                }
            }
            if (last is not { } reading) { diagnostics.Add("  no battery report yet (the mouse sends one every 20-40 s while it is used)"); return []; }
            double age = monotonic() - reading.When;
            if (age <= FreshSeconds) { diagnostics.Add($"  -> {reading.Level}% ({age:F0} s ago)"); return [new(Key, DisplayName, reading.Level, false, true, Name, Kind: "mouse")]; }
            if (age <= FreshSeconds + AsleepKeepSeconds)
            {
                diagnostics.Add($"  no battery report for {age:F0} s: asleep or off, showing the last level greyed");
                return [new(Key, DisplayName, reading.Level, false, false, Name, Kind: "mouse", ChargingKnown: false, Asleep: true)];
            }
            diagnostics.Add($"  no battery report for {age:F0} s: asleep or off");
            return [];
        }
        finally { gate.Release(); }
    }

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        foreach (var info in infos.Where(IsBatteryCollection))
        {
            token.ThrowIfCancellationRequested(); HidReportLengths? lengths;
            try { lengths = caps.Get(info.Path); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  report lengths unavailable: " + error.Message); lengths = null; }
            token.ThrowIfCancellationRequested();
            diagnostics.Add($"  iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4} " + (lengths is { } known ? $"input={known.Input} output={known.Output} feature={known.Feature}" : "lengths unknown"));
            // Windows' input length counts the report id byte: report 6 is 8 bytes in all (#866's lesson).
            if (lengths is { } other && other.Input != InputLength) { diagnostics.Add($"  skipped: its input report is {other.Input} bytes, the battery report is {InputLength}"); continue; }
            return info;
        }
        return null;
    }

    private void EnsureListening(byte[] path)
    {
        lastPoll = monotonic();
        if (listener is { } old) foreach (var line in old.TakeNotes()) diagnostics.Add(line);
        if (listener is { Running: true } running && running.Path.AsSpan().SequenceEqual(path)) return;
        listener?.Dispose();
        listener = GloriousModelI2Listener.Start(transport, path, () => monotonic() - lastPoll < ListenLeaseSeconds, monotonic);
        foreach (var line in listener.TakeNotes()) diagnostics.Add(line);
    }

    /// <summary>The receiver or its collection is gone: close the handle and drop what was heard.</summary>
    private void Forget() { listener?.Dispose(); listener = null; last = null; lastPath = null; cableSeen = null; unplugged = null; }
}

/// <summary>A background reader on its own read-only handle to the receiver's FF00:FF00 collection. It never writes.
/// It stops on a read error, when disposed (receiver gone or moved), or once <c>keepGoing</c> says no poll came for
/// the lease time; a stopped listener's handle is closed.</summary>
public sealed class GloriousModelI2Listener : IDisposable
{
    private readonly object gate = new();
    private readonly List<string> notes = [];
    private readonly Func<double> monotonic;
    private volatile bool stopped, running = true;
    private int? level;
    private double when;
    private int frames;
    private string frame = "";
    public byte[] Path { get; }
    public bool Running => running && !stopped;
    private GloriousModelI2Listener(byte[] path, Func<double> monotonic) { Path = path.ToArray(); this.monotonic = monotonic; }

    /// <summary>Opens the handle on the calling thread (so a failure shows in this poll's Diagnostics), then reads on
    /// a background thread.</summary>
    public static GloriousModelI2Listener Start(IHidTransport transport, byte[] path, Func<bool> keepGoing, Func<double> monotonic)
    {
        var listener = new GloriousModelI2Listener(path, monotonic); IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (error is not OperationCanceledException) { listener.Note("  listener open: " + error.Message); listener.running = false; return listener; }
        listener.Note("  listening for the receiver's battery reports (read-only)");
        var thread = new Thread(() => listener.Run(device, keepGoing)) { IsBackground = true, Name = "Glorious Model I 2 battery reports" };
        try { thread.Start(); }
        catch (Exception error) when (error is OutOfMemoryException or ThreadStateException) { listener.running = false; Close(device); }
        return listener;
    }

    private void Run(IHidDevice device, Func<bool> keepGoing)
    {
        try
        {
            while (!stopped && keepGoing())
            {
                long started = Stopwatch.GetTimestamp();
                var report = device.Read(64, 500);
                if (report.Length == 0)
                {
                    // A read that returns empty at once must not spin.
                    if (Stopwatch.GetElapsedTime(started) < TimeSpan.FromMilliseconds(50)) Thread.Sleep(100);
                    continue;
                }
                if (GloriousModelI2Provider.ParseFrame(report) is not int percent) continue;
                lock (gate) { level = percent; when = monotonic(); frames++; frame = VendorHid.Hex(report, 8); }
            }
        }
        catch (Exception error) { if (!stopped) Note("  listener stopped: " + error.Message); }
        finally { running = false; Close(device); }
    }

    public (int? Level, double When, int Frames, string Frame) Snapshot() { lock (gate) return (level, when, frames, frame); }
    private static void Close(IHidDevice device) { try { device.Dispose(); } catch (Exception) { } }
    private void Note(string line) { lock (notes) notes.Add(line); }
    public IReadOnlyList<string> TakeNotes() { lock (notes) { var copy = notes.ToArray(); notes.Clear(); return copy; } }
    public void Dispose() => stopped = true;
}
