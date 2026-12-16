using System.Globalization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Earbuds;

/// <summary>One decoded earbud advertisement. Levels are 0..100, or null when not known; a
/// headphone with a single battery reports it as <see cref="Left"/>.</summary>
public sealed record BudsReading(string Group, string Name, int? Left, int? Right, int? Case,
    bool LeftCharging, bool RightCharging, bool CaseCharging, string Detail = "");

/// <summary>What a decoder made of one payload: a reading, a reason it was ignored, or (both
/// null) not this reader's at all.</summary>
public readonly record struct BudsDecode(BudsReading? Reading, string? Ignored)
{
    public static BudsDecode Of(BudsReading reading) => new(reading, null);
    public static BudsDecode Ignore(string why) => new(null, why);
    public static BudsDecode None => default;
}

/// <summary>
/// Earbud batteries heard in Bluetooth LE advertisements: the part AirPods and Fast Pair share
/// (#40). A subclass names what it reads in an advertisement and decodes it; this class listens,
/// keeps the best recent reading of each group and turns it into tray entries: one with the weaker
/// earbud (the one that runs out first) and one for the case while its level is known. A reading
/// that stops is shown greyed after <see cref="FreshSeconds"/> and dropped after
/// <see cref="KeepSeconds"/>.
///
/// Listening follows the coordinator's lease: <see cref="WatchAsync"/> subscribes to the shared
/// passive watcher for as long as the type is turned on, and cancelling it (turning the type off,
/// sleep, exit) unsubscribes at once and forgets everything heard. A provider that is turned off
/// is never polled or watched, so no watcher runs for it. A late event from a stopped
/// subscription is dropped: each one carries the listening session it was heard in.
///
/// Advertisements are public. A subclass can refuse a reading before it is kept
/// (<see cref="Refuse"/>: AirPods only while that model is connected to this PC), anything weaker
/// than <see cref="MinRssi"/> is ignored, and of several devices of one group the strongest is
/// used - but a device of the same kind nearby can still look like yours, which is why every
/// reader built on this stays experimental and off until the user turns it on. For the same reason the diagnostics show what was decoded and how
/// strong it was, never a sender's address or its raw advertisement: the sender may be a bystander.
/// </summary>
public abstract class AdvertBudsProvider : IBackgroundDeviceProvider
{
    public const int MinRssi = -70;              // dBm: earbuds on the desk measured about -55, two rooms away -75 to -85
    public const double FreshSeconds = 60;       // a reading this recent is live; older ones are shown greyed
    public const double KeepSeconds = 1800;      // then dropped: the earbuds are away or in the closed case
    public const double BestWindowSeconds = 20;  // within this window the strongest device of a group wins
    public static readonly TimeSpan DefaultListenFirst = TimeSpan.FromSeconds(4);   // a one-shot poll listens this long at most
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultRepublish = TimeSpan.FromSeconds(30), DefaultCoalesce = TimeSpan.FromSeconds(1);

    // Seq numbers each accepted reading, so a projection can tell what is new since the last one.
    private sealed record Best(double When, long Seq, short Rssi, ulong Address, BudsReading Reading);
    private sealed record CaseLevel(double When, long Seq, int Level, bool Charging, ulong Address);
    private sealed class Session { public readonly SemaphoreSlim Wake = new(0, 1); }

    private readonly BleAdvertisementHub? hub;
    private readonly Func<double> now;
    private readonly TimeSpan listenFirst, republish, coalesce;
    private readonly object gate = new();
    private readonly SemaphoreSlim leaseGate = new(1, 1);
    private readonly Dictionary<string, Best> best = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CaseLevel> cases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (short Best, int Count)> weak = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> ignored = new(StringComparer.Ordinal);
    private Session? current;
    private string state = "not listening";
    private long heard;
    private long seq, projectedSeq;
    private IReadOnlyList<DeviceStatus> lastStatuses = [];
    private IReadOnlyList<string> diagnostics = [];

    protected AdvertBudsProvider(BleAdvertisementHub? hub, Func<double>? monotonicSeconds, TimeSpan? listenFirst,
        TimeSpan? republish, TimeSpan? coalesce)
    {
        this.hub = hub;
        now = monotonicSeconds ?? ProviderMonotonic.Now;
        this.listenFirst = listenFirst ?? DefaultListenFirst;
        this.republish = republish ?? DefaultRepublish;
        this.coalesce = coalesce ?? DefaultCoalesce;
    }

    public abstract string Name { get; }
    /// <summary>Diagnostics prefix, e.g. "[AirPods]".</summary>
    protected abstract string Tag { get; }
    /// <summary>What makes this kind of device advertise, for "nothing heard".</summary>
    protected abstract string Hint { get; }
    /// <summary>True: levels come in steps (AirPods: 10 %) and are shown as "about NN %".</summary>
    protected virtual bool Coarse => false;
    /// <summary>The payloads of one advertisement this reader decodes.</summary>
    protected abstract IEnumerable<byte[]> Payloads(BleAdvertisement advertisement);
    public abstract BudsDecode Decode(byte[] data);

    /// <summary>Why a decoded reading must not be kept (counted in the diagnostics as ignored), or
    /// null to keep it. Asked for every reading before its signal strength is looked at, under the
    /// reader's lock, so the answer and keeping the reading are one step that
    /// <see cref="ForgetReadings"/> cannot fall between.</summary>
    protected virtual string? Refuse(BudsReading reading) => null;
    /// <summary>Tests only: runs on the watcher's thread after an advertisement is decoded and
    /// before it is checked and kept, so a test can hold an in-flight advertisement there.</summary>
    internal Action? BeforeKeeping { get; set; }
    /// <summary>Extra diagnostics lines, after the listening line.</summary>
    protected virtual IEnumerable<string> GateDiagnostics() => [];
    /// <summary>Everything heard was just forgotten (turned off, sleep, a stopped lease).</summary>
    protected virtual void Forgotten() { }
    /// <summary>The reader's monotonic time, in seconds.</summary>
    protected double Now() => now();

    public IReadOnlyList<string> Diagnostics { get { lock (gate) return diagnostics; } }
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);   // republished every 30 s
    private BleAdvertisementHub Hub => hub ?? BleAdvertisementHub.Shared;

    // ---- Windows' threads
    private void OnAdvertisement(BleAdvertisement advertisement, Session session)
    {
        bool wake = false;
        foreach (byte[] data in Payloads(advertisement))
        {
            var decoded = Decode(data);
            if (decoded.Reading is null && decoded.Ignored is null) continue;
            BeforeKeeping?.Invoke();
            lock (gate)
            {
                if (!ReferenceEquals(session, current)) return;       // a stopped session's late event
                // Asked under the same lock as ForgetReadings: a forget can no longer fall between the
                // check and keeping the reading, which let a reading checked against the list from
                // before the forget in after it (review on #836).
                if (decoded.Reading is { } candidate && Refuse(candidate) is { } refused) decoded = BudsDecode.Ignore(refused);
                heard++;
                if (decoded.Ignored is { } why) { ignored[why] = ignored.GetValueOrDefault(why) + 1; continue; }
                var reading = decoded.Reading!;
                short rssi = advertisement.Rssi;
                if (rssi < MinRssi)
                {
                    var (strongest, count) = weak.GetValueOrDefault(reading.Name, (rssi, 0));
                    weak[reading.Name] = ((short)Math.Max(strongest, rssi), count + 1);
                    continue;
                }
                double time = now();
                best.TryGetValue(reading.Group, out var old);
                if (old is not null && rssi < old.Rssi && time - old.When <= BestWindowSeconds && advertisement.Address != old.Address) continue;
                // Publish soon when what is shown changes, or a greyed reading comes back.
                wake |= old is null || old.Address != advertisement.Address || time - old.When > FreshSeconds ||
                    old.Reading with { Detail = "" } != reading with { Detail = "" };
                best[reading.Group] = new(time, ++seq, rssi, advertisement.Address, reading);
                if (reading.Case is int level)                        // the case is only known while it reports itself
                {
                    cases.TryGetValue(reading.Group, out var previous);
                    wake |= previous is null || previous.Level != level || previous.Charging != reading.CaseCharging ||
                        previous.Address != advertisement.Address || time - previous.When > FreshSeconds;
                    cases[reading.Group] = new(time, seq, level, reading.CaseCharging, advertisement.Address);
                }
            }
        }
        if (wake) Signal(session);
    }

    private static void Signal(Session session)
    {
        try { session.Wake.Release(); } catch (SemaphoreFullException) { }
    }

    public void RequestBackgroundRefresh()
    {
        Session? session;
        lock (gate) session = current;
        if (session is not null) Signal(session);
    }

    // ---- the coordinator's lease
    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);
        if (!await leaseGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException(Tag + " is already listening.");
        var session = Begin();
        try
        {
            using var subscription = Hub.Subscribe(advertisement => OnAdvertisement(advertisement, session));
            _ = subscription.Ended.ContinueWith(_ => Signal(session), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            await subscription.Started.WaitAsync(StartTimeout, cancellationToken).ConfigureAwait(false);
            lock (gate) if (ReferenceEquals(current, session)) state = "started";
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (statuses, fresh) = Project();
                publish(new(statuses, fresh));
                await session.Wake.WaitAsync(republish, cancellationToken).ConfigureAwait(false);
                if (subscription.Ended.IsFaulted) await subscription.Ended.ConfigureAwait(false);   // the watcher failed
                if (coalesce > TimeSpan.Zero) await Task.Delay(coalesce, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            End(session, cancellationToken.IsCancellationRequested);
            leaseGate.Release();
        }
    }

    /// <summary>A one-shot read (probe, or the coordinator's fallback after repeated watch
    /// failures): listen until something is heard or the listen window passes, then stop.</summary>
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        if (!await leaseGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            lock (gate) return lastStatuses;                                  // a watch owns the listener
        var session = Begin();
        try
        {
            using (var subscription = Hub.Subscribe(advertisement => OnAdvertisement(advertisement, session)))
            {
                await subscription.Started.WaitAsync(StartTimeout, cancellationToken).ConfigureAwait(false);
                lock (gate) if (ReferenceEquals(current, session)) state = "started";
                if (listenFirst > TimeSpan.Zero)
                    await Task.WhenAny(session.Wake.WaitAsync(listenFirst, cancellationToken), subscription.Ended).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (subscription.Ended.IsFaulted) await subscription.Ended.ConfigureAwait(false);
            }
            return Project().Statuses;
        }
        finally
        {
            End(session, cancellationToken.IsCancellationRequested);
            leaseGate.Release();
        }
    }

    private Session Begin()
    {
        var session = new Session();
        lock (gate) { current = session; state = "starting"; heard = 0; }
        return session;
    }

    private void End(Session session, bool forget)
    {
        lock (gate)
        {
            if (ReferenceEquals(current, session)) current = null;
            state = "not listening";
            // Stopped by the app (the type turned off, sleep, exit): nothing heard is kept.
            if (forget) ClearLocked();
        }
    }

    /// <summary>The coordinator turned this type off or the PC is going to sleep. A one-shot
    /// poll (probe or fallback) that already finished, or a watch that ended on its own, has no
    /// lease left to cancel, so what it heard is dropped here: turned on again, the reader shows
    /// only what it hears from then on (review on #747).</summary>
    public void ForgetReadings()
    {
        lock (gate) ClearLocked();
    }

    /// <summary>Sleep also drops the rows the coordinator already shows for this reader.</summary>
    public bool ForgetsReadings => true;

    private void ClearLocked()
    {
        best.Clear(); cases.Clear(); weak.Clear(); ignored.Clear();
        lastStatuses = []; diagnostics = [];
        Forgotten();
    }

    /// <summary>The entries to show now and which of them carry a reading heard since the last
    /// projection; also rebuilds the diagnostics and drops what has aged out.</summary>
    internal (IReadOnlyList<DeviceStatus> Statuses, IReadOnlySet<string> Fresh) Project()
    {
        lock (gate)
        {
            double time = now();
            var lines = new List<string>
            {
                $"{Tag} listening for Bluetooth LE advertisements (passive): {state}; {heard} matching advertisement(s) so far"
            };
            lines.AddRange(GateDiagnostics());
            foreach (var (name, (rssi, count)) in weak.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                lines.Add($"{Tag} {name}: {count} advertisement(s) weaker than {MinRssi} dBm (best {rssi} dBm) ignored as not close enough");
            weak.Clear();
            foreach (var (why, count) in ignored.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                lines.Add($"{Tag} {why}: {count} advertisement(s) ignored");
            ignored.Clear();
            var statuses = new List<DeviceStatus>();
            var fresh = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in best.Keys.Order(StringComparer.Ordinal).ToArray())
            {
                var reading = best[group];
                double age = time - reading.When;
                if (age > KeepSeconds)
                {
                    best.Remove(group); cases.Remove(group);
                    lines.Add($"{Tag} {reading.Reading.Name}: nothing for {Seconds(age)} s; dropped");
                    continue;
                }
                cases.TryGetValue(group, out var caseLevel);
                // A case is shown only beside the pair that reported it, never another's.
                if (caseLevel is not null && (time - caseLevel.When > KeepSeconds || caseLevel.Address != reading.Address))
                {
                    cases.Remove(group);
                    caseLevel = null;
                }
                Entries(reading, age <= FreshSeconds, caseLevel, time, statuses, fresh);
                // Decoded values only: the address and raw bytes may be a bystander's.
                lines.Add($"{Tag} {reading.Reading.Name} {reading.Rssi} dBm, {Seconds(age)} s ago: {Describe(reading.Reading)}");
            }
            if (statuses.Count == 0 && state == "started") lines.Add($"{Tag} nothing heard nearby ({Hint})");
            projectedSeq = seq;
            lastStatuses = statuses.ToArray();
            diagnostics = lines.ToArray();
            return (lastStatuses, fresh);
        }
    }

    private void Entries(Best reading, bool live, CaseLevel? caseLevel, double time, List<DeviceStatus> into, HashSet<string> fresh)
    {
        var r = reading.Reading;
        string key = Name + ":" + r.Group;
        var buds = new[] { (r.Left, r.LeftCharging), (r.Right, r.RightCharging) }.Where(bud => bud.Item1 is not null).ToArray();
        if (buds.Length > 0)
        {
            int level = buds.Min(bud => bud.Item1!.Value);           // the earbud that runs out first
            into.Add(Status(key, r.Name, level, live && buds.Any(bud => bud.Item2), live));
            if (live && reading.Seq > projectedSeq) fresh.Add(key);
        }
        if (caseLevel is not null)
        {
            // Live only while the newest message itself carried it; with the earbuds out the
            // case may not be reported, and its last reading then stays greyed.
            bool caseLive = live && r.Case is not null && time - caseLevel.When <= FreshSeconds;
            into.Add(Status(key + ":case", r.Name + " case", caseLevel.Level, caseLive && caseLevel.Charging, caseLive));
            if (caseLive && caseLevel.Seq > projectedSeq) fresh.Add(key + ":case");
        }
    }

    private DeviceStatus Status(string key, string name, int level, bool charging, bool live) => Coarse
        ? new(key, name, level, charging, live, Name, Approx: $"about {level}%", Kind: "headset",
            UiMessage: "state.approx", UiParams: new Dictionary<string, object?> { ["level"] = level })
        : new(key, name, level, charging, live, Name, Kind: "headset");

    internal static string Describe(BudsReading r)
    {
        static string Pct(int? value) => value is int level ? level.ToString(CultureInfo.InvariantCulture) + "%" : "?";
        static string Charging(bool on) => on ? " charging" : "";
        return $"left {Pct(r.Left)}{Charging(r.LeftCharging)}, right {Pct(r.Right)}{Charging(r.RightCharging)}, " +
            $"case {Pct(r.Case)}{Charging(r.CaseCharging)}{(r.Detail.Length > 0 ? ", " + r.Detail : "")}";
    }

    private static string Seconds(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
}

/// <summary>AirPods (experimental, off until turned on): earbuds and case in 10 % steps from
/// Apple's proximity-pairing advertisement; see <see cref="AirPodsAdvertisement"/>.
///
/// Only the user's own AirPods: an advertisement is kept only while the Bluetooth reader's last
/// list of devices connected to this PC (<see cref="ConnectedBluetoothDevices"/>, at most
/// <see cref="SnapshotMaxAgeSeconds"/> old) holds an Apple device whose paired product id is the
/// advertisement's model. With no such AirPods connected - or no recent list, e.g. with the
/// Bluetooth device type turned off - every advertisement is ignored, so a stranger's AirPods
/// never make an entry. A reading kept while they were connected follows the usual hold after
/// they disconnect (greyed after <see cref="AdvertBudsProvider.FreshSeconds"/>, dropped after
/// <see cref="AdvertBudsProvider.KeepSeconds"/>), since no new advertisement is let in. After
/// <see cref="AdvertBudsProvider.ForgetReadings"/> (turned off, sleep) the current list is not
/// trusted until the Bluetooth reader publishes a newer one. Rule from qu1ncky/BatteryTray
/// src/providers/bluetooth/windows.rs and advertisements.rs @0d0cb99 (MIT); own implementation.</summary>
public sealed class AirPodsProvider(BleAdvertisementHub? hub = null, Func<double>? monotonicSeconds = null,
    TimeSpan? listenFirst = null, TimeSpan? republish = null, TimeSpan? coalesce = null,
    ConnectedBluetoothDevices? connected = null)
    : AdvertBudsProvider(hub, monotonicSeconds, listenFirst, republish, coalesce)
{
    /// <summary>An older list of connected devices counts as none (as for the FreeBuds reader).</summary>
    public const double SnapshotMaxAgeSeconds = 240;
    private const string NoList = "no recent list of Bluetooth devices connected to this PC (the Bluetooth device type is off or has not read yet)";
    private readonly ConnectedBluetoothDevices connected = connected ?? new ConnectedBluetoothDevices(monotonicSeconds);
    private long ignoreSnapshotsThrough;

    public override string Name => "airpods";
    protected override string Tag => "[AirPods]";
    protected override string Hint => "AirPods advertise while the case is open or an earbud is out of it";
    protected override bool Coarse => true;
    protected override IEnumerable<byte[]> Payloads(BleAdvertisement advertisement) =>
        advertisement.Manufacturer(AirPodsAdvertisement.AppleCompanyId);

    /// <summary>The AirPods models connected to this PC now, or null without a usable list.</summary>
    private IReadOnlySet<ushort>? ConnectedModels()
    {
        var snapshot = connected.Latest;
        if (snapshot is null || snapshot.Version <= Interlocked.Read(ref ignoreSnapshotsThrough) ||
            Now() - snapshot.At > SnapshotMaxAgeSeconds) return null;
        return snapshot.Devices.Select(device => device.AppleProduct)
            .OfType<ushort>().Where(AirPodsAdvertisement.Models.ContainsKey).ToHashSet();
    }

    protected override string? Refuse(BudsReading reading)
    {
        var models = ConnectedModels();
        if (models is null) return NoList;
        ushort model = ushort.Parse(reading.Group, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return models.Contains(model) ? null : $"{reading.Name} heard, but no {reading.Name} connected to this PC";
    }

    protected override IEnumerable<string> GateDiagnostics()
    {
        var models = ConnectedModels();
        if (models is null) return [$"{Tag} {NoList}; nothing is shown"];
        if (models.Count == 0) return [$"{Tag} no AirPods connected to this PC; advertisements are shown only for a model connected here"];
        return [$"{Tag} connected to this PC: " + string.Join(", ", models.Order().Select(model => AirPodsAdvertisement.Models[model]))];
    }

    protected override void Forgotten()
    {
        long through = connected.Latest?.Version ?? 0;
        long seen;
        do seen = Interlocked.Read(ref ignoreSnapshotsThrough);
        while (through > seen && Interlocked.CompareExchange(ref ignoreSnapshotsThrough, through, seen) != seen);
    }

    public override BudsDecode Decode(byte[] data)
    {
        var p = AirPodsAdvertisement.Parse(data);
        if (p is null) return BudsDecode.None;
        if (p.Model is null) return BudsDecode.Ignore($"model 0x{p.ModelId:X4}, not an earbud model known here");
        string ears = $"in ear {(p.LeftInEar ? "L" : "-")}{(p.RightInEar ? "R" : "-")}";
        return BudsDecode.Of(new(p.ModelId.ToString("x4", CultureInfo.InvariantCulture), p.Model, p.Left, p.Right, p.Case,
            p.LeftCharging, p.RightCharging, p.CaseCharging, ears));
    }
}

/// <summary>Fast Pair earbuds (experimental, off until turned on): earbuds and case at 1 % from
/// the battery notification in Google Fast Pair account data; see <see cref="FastPairAdvertisement"/>.
/// The advertisement names no model, so the entries are "Fast Pair earbuds" / "... case".</summary>
public sealed class FastPairProvider(BleAdvertisementHub? hub = null, Func<double>? monotonicSeconds = null,
    TimeSpan? listenFirst = null, TimeSpan? republish = null, TimeSpan? coalesce = null)
    : AdvertBudsProvider(hub, monotonicSeconds, listenFirst, republish, coalesce)
{
    public override string Name => "fastpair";
    protected override string Tag => "[Fast Pair]";
    protected override string Hint => "Fast Pair earbuds send their battery while the case is open";
    protected override IEnumerable<byte[]> Payloads(BleAdvertisement advertisement) =>
        advertisement.Service(FastPairAdvertisement.ServiceUuid);

    public override BudsDecode Decode(byte[] data)
    {
        var p = FastPairAdvertisement.Parse(data);
        if (p is null)
            return BudsDecode.Ignore(data.Length == 3 ? "pairing-mode advertisement (model id only, no battery)"
                : "advertisement without battery values");
        FastPairBatteryValue Value(int index) => index < p.Values.Count ? p.Values[index] : new(null, false);
        var (left, right, caseValue) = (Value(0), Value(1), Value(2));
        if (left.Level is null && right.Level is null && caseValue.Level is null) return BudsDecode.Ignore("battery values all unknown");
        bool single = p.Values.Count == 1;
        return BudsDecode.Of(new(single ? "headphones" : "earbuds", single ? "Fast Pair headphones" : "Fast Pair earbuds",
            left.Level, right.Level, caseValue.Level, left.Charging, right.Charging, caseValue.Charging,
            p.Shown ? "shown" : "hide-UI flag"));
    }
}
