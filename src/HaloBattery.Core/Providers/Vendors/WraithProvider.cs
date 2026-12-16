using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/wraith.py: Wraith web-driver's read-only09/8F device-info and
//09/86 button reads trigger pushed09 status. Shared PixArt IDs093A:522C/622C
// are claimed ONLY after the model query identifies18 or20, never from PID alone.
// INCOTT mice share 093A:522C / 622C and the same 09 8F identity reply (byte 2 a fixed 01 guard,
// byte 3 the model code) and the same pushed 09 status (byte 1: above 100 = charging, level =
// raw - 128; identical to the bit-7 rule below for every value that passes it), per
// OpenMouse-Project/mouse-protocol src/incott/index.ts INCOTT_MODEL_BY_CODE / incottDecodeIdentity /
// incottDecodeInputStatus and docs/incott-testing.md @fbb6b751 (AGPL-3.0, facts only): the status
// was hardware-checked over a full charge cycle on a G23V2 (code 0x0e). The mouse pushes that
// status only while it is in use, so an idle INCOTT may give no level in a poll.
public sealed class WraithProvider : IDeviceProvider
{
    public const ushort VendorId = 0x093a, Receiver = 0x522c, Cable = 0x622c;
    public static IReadOnlyList<ushort> Pids { get; } = [Receiver, Cable];
    public static IReadOnlyList<int> Buttons { get; } = [0, 1, 2, 4, 3];
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    /// <summary>Everything a poll remembers for the next one: the model per id, which physical receiver holds the
    /// plain key of each icon key (wraithw1:&lt;pid&gt;, incott:&lt;pid&gt;) and the receivers given a suffixed one (KeyOf),
    /// and the receiver name each collection's group was read under, by HID path, kept while the path stays
    /// enumerated (NameOf; it only names groups, it never joins collections). Follow-up review on #842: an operation
    /// works on a copy that Guarded commits only after its last cancellation check, so a poll cancelled at any point,
    /// also after its own last check, leaves the keys of the next published poll exactly as they were.</summary>
    private sealed class KeyState
    {
        public Dictionary<ushort, int> Models { get; private init; } = [];
        public Dictionary<string, string> PlainHolders { get; private init; } = new(StringComparer.Ordinal);
        public HashSet<(string Key, string Receiver)> Suffixed { get; private init; } = [];
        public Dictionary<string, string> ReceiverOfPath { get; private init; } = new(StringComparer.Ordinal);
        public KeyState Copy() => new()
        {
            Models = new(Models), PlainHolders = new(PlainHolders, StringComparer.Ordinal),
            Suffixed = [.. Suffixed], ReceiverOfPath = new(ReceiverOfPath, StringComparer.Ordinal),
        };
    }
    private KeyState state = new();
    internal int RememberedPaths => state.ReceiverOfPath.Count;
    /// <summary>Tests only: runs after an operation's work and before Guarded's last cancellation check, where a
    /// cancellation that arrives after the poll's own last check lands.</summary>
    internal Action? BeforeFinalCancellationCheck { get; set; }
    public string Name => "wraith";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public WraithProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); sessions = AuroraHidBackend.Sessions(transport); }
    public IReadOnlyDictionary<ushort, int> SnapshotState() => new Dictionary<ushort, int>(state.Models);
    public void RestoreState(IReadOnlyDictionary<ushort, int> snapshot) { state.Models.Clear(); foreach (var item in snapshot) state.Models[item.Key] = item.Value; }
    public static string ModelName(int model) => model == 20 ? "Wraith W1 Freestyle" : "Wraith W1";
    /// <summary>INCOTT identity codes (the vendor configurator's model table, as transcribed by
    /// OpenMouse): 08 and 0E are both the G23V2.</summary>
    public static IReadOnlyDictionary<int, string> IncottModels { get; } = new Dictionary<int, string>
    {
        [0x01] = "INCOTT Ghero", [0x02] = "INCOTT G23", [0x03] = "INCOTT G24", [0x06] = "INCOTT Zero 29",
        [0x08] = "INCOTT G23V2", [0x09] = "INCOTT Zero 39", [0x0e] = "INCOTT G23V2",
    };
    public static bool IsIncott(int model) => IncottModels.ContainsKey(model);
    /// <summary>Icon name per identified model: Wraith codes keep ModelName, INCOTT codes their model.</summary>
    public static string DisplayName(int model) => IncottModels.TryGetValue(model, out var name) ? name : ModelName(model);
    /// <summary>Icon key: Wraith keeps wraithw1:pid; an INCOTT gets its own incott:pid history.</summary>
    public static string KeyFor(int model, ushort pid) => IsIncott(model) ? $"incott:{pid:x4}" : $"wraithw1:{pid:x4}";
    public static (int Level, bool Charging)? ParseStatus(ReadOnlySpan<byte> response) => response.Length >= 2 && response[0] == 9 && (response[1] & 0x7f) <= 100 ? (response[1] & 0x7f, (response[1] & 0x80) != 0) : null;
    // The operation fills a copy of the state; it replaces the state only once the last cancellation check has passed,
    // so a cancelled or failed operation leaves nothing behind (no rollback needed).
    private async Task<T> Guarded<T>(Func<KeyState, Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested(); var staged = state.Copy();
            var result = await operation(staged).ConfigureAwait(false);
            BeforeFinalCancellationCheck?.Invoke(); token.ThrowIfCancellationRequested();
            state = staged; return result;
        }
        finally { gate.Release(); }
    }
    private static void Close(IHyperXSession? device) { if (device is not null) try { device.Dispose(); } catch { } }
    public Task<int?> ProbeAsync(IReadOnlyList<HidDeviceInfo> colls, CancellationToken cancellationToken = default) => Guarded(_ => Task.FromResult(Probe(colls, cancellationToken)), cancellationToken);
    private int? Probe(IReadOnlyList<HidDeviceInfo> colls, CancellationToken token)
    {
        foreach (var d in colls.Reverse())
        {
            IHyperXSession? device = null;
            try
            {
                token.ThrowIfCancellationRequested(); device = sessions.Open(d.Path); token.ThrowIfCancellationRequested();
                device.SendFeatureReport([9, 0x8f]); token.ThrowIfCancellationRequested(); double end = clock.UnixSeconds + .5;
                while (clock.UnixSeconds < end)
                {
                    token.ThrowIfCancellationRequested(); var r = device.GetFeatureReport(9, 9); token.ThrowIfCancellationRequested();
                    if (r.Length < 4 || r[0] != 9 || r[1] != 0x8f) continue;
                    if (r[3] is 18 or 20) { diagnostics.Add($"  model {r[3]} on {System.Text.Encoding.UTF8.GetString(d.Path)}"); return r[3]; }
                    // INCOTT: only with the identity guard byte the vendor app requires.
                    if (r[2] == 1 && IsIncott(r[3])) { diagnostics.Add($"  INCOTT model 0x{r[3]:x2} on {System.Text.Encoding.UTF8.GetString(d.Path)}"); return r[3]; }
                    diagnostics.Add($"  model reply {VendorHid.Hex(r, 4)}: not a known Wraith or INCOTT");
                    return null;
                }
            }
            catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  model probe: " + e.Message); }
            finally { Close(device); }
        }
        return null;
    }
    public Task<bool> ButtonAsync(IHyperXSession device, int button, CancellationToken cancellationToken = default) => Guarded(_ => Button(device, button, cancellationToken), cancellationToken);
    private async Task<bool> Button(IHyperXSession device, int button, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested(); device.SendFeatureReport([9, 0x86, (byte)button]); token.ThrowIfCancellationRequested();
            foreach (double delay in new[] { .15, .02 })
            {
                await clock.DelayAsync(TimeSpan.FromSeconds(delay), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                try { device.GetFeatureReport(9, 9); } catch (Exception e) when (VendorHid.IsIo(e)) { }
                token.ThrowIfCancellationRequested();
            }
            return true;
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { return false; }
    }
    public Task<(int Level, bool Charging)?> ListenAsync(IReadOnlyList<IHyperXSession> readers, int milliseconds, CancellationToken cancellationToken = default) => Guarded(_ => Task.FromResult(Listen(readers, milliseconds, cancellationToken)), cancellationToken);
    private (int Level, bool Charging)? Listen(IReadOnlyList<IHyperXSession> readers, int milliseconds, CancellationToken token)
    {
        double end = clock.UnixSeconds + milliseconds / 1000d;
        while (clock.UnixSeconds < end)
        {
            token.ThrowIfCancellationRequested();
            foreach (var device in readers)
            {
                token.ThrowIfCancellationRequested(); var response = device.Read(64, 50); token.ThrowIfCancellationRequested();
                if (response.Length == 0) continue; diagnostics.Add("  " + VendorHid.Hex(response, 8)); if (ParseStatus(response) is { } result) return result;
            }
        }
        token.ThrowIfCancellationRequested(); return null;
    }
    public Task<(int Level, bool Charging)?> ReadStatusAsync(IReadOnlyList<HidDeviceInfo> entries, IReadOnlyList<HidDeviceInfo> colls, bool cable, CancellationToken cancellationToken = default) => Guarded(_ => ReadStatus(entries, colls, cable, cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> ReadStatus(IReadOnlyList<HidDeviceInfo> entries, IReadOnlyList<HidDeviceInfo> colls, bool cable, CancellationToken token)
    {
        var readers = new List<IHyperXSession>(); IHyperXSession? command = null; var lengths = HidReportLengthLookup.For(caps);
        try
        {
            foreach (var d in entries)
            {
                // wraith.py (#687): length_at_least - a length Windows could not tell is not zero.
                if (d.UsagePage != 0xff05 || !LongEnough(lengths, d, HidReportField.Input, 2, token)) continue;
                try { token.ThrowIfCancellationRequested(); readers.Add(sessions.Open(d.Path)); token.ThrowIfCancellationRequested(); } catch (IOException) { }
            }
            token.ThrowIfCancellationRequested(); command = sessions.Open(colls[^1].Path); token.ThrowIfCancellationRequested();
            if (readers.Count == 0) return null;
            await clock.DelayAsync(TimeSpan.FromMilliseconds(200), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            (int Level, bool Charging)? found = null;
            foreach (int button in Buttons)
            { if (!await Button(command, button, token).ConfigureAwait(false)) continue; found = Listen(readers, 400, token); if (found is not null) break; }
            for (int i = 0; i < 4 && found is null; i++)
            { if (!await Button(command, 0, token).ConfigureAwait(false)) break; found = Listen(readers, 550, token); }
            if (found is { } reading) diagnostics.Add($"  -> {reading.Level}% charging={reading.Charging}"); return found;
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  status error: " + e.Message); return null; }
        finally { foreach (var reader in readers) Close(reader); Close(command); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(next => Poll(next, cancellationToken), cancellationToken);
    /// <summary>Which USB interface of which receiver (or cable) a collection belongs to: in a Windows HID path
    /// (<c>\\?\hid#vid_..&amp;pid_..&amp;mi_..&amp;col..#&lt;instance&gt;&amp;&lt;collection&gt;#{guid}</c>) the instance without its last
    /// field, which every collection of one USB interface shares. A path of another shape stands for itself.</summary>
    public static string ReceiverOf(byte[] path)
    {
        string text = System.Text.Encoding.Latin1.GetString(path).ToLowerInvariant(); var parts = text.Split('#');
        if (parts.Length < 3) return text;
        int cut = parts[2].LastIndexOf('&'); return cut > 0 ? parts[2][..cut] : parts[2];
    }
    private sealed record ReceiverGroup(string Receiver, string? Parent, List<HidDeviceInfo> Members);
    /// <summary>The FF05 collections of one id, one group per physical receiver (follow-up review on #842). Collections
    /// of one USB interface share the instance in their HID path and always belong together. Collections on different
    /// interfaces are joined only when IHidTransport.PhysicalParentOf names the same USB device for both: interface
    /// numbers prove nothing (A's collections on interface 1 and B's on interface 2 look like one device). An
    /// interface whose USB device is unknown stays a group of its own, so one receiver's identity never labels
    /// another's status; a device spreading its collections over two interfaces then shows its name without a
    /// level rather than a guessed one. A group is named by its USB device's instance (the last part of the id:
    /// serial number or port), else by its HID instance, unless its collections already have a name (NameOf); KeyOf,
    /// not this order, decides the keys.</summary>
    private List<ReceiverGroup> ReceiverGroups(KeyState next, IEnumerable<HidDeviceInfo> ff05, CancellationToken token)
    {
        var groups = new List<ReceiverGroup>();
        foreach (var instance in ff05.GroupBy(d => ReceiverOf(d.Path), StringComparer.Ordinal))
        {
            string? parent = null;
            foreach (var d in instance)
            {
                token.ThrowIfCancellationRequested(); parent = transport.PhysicalParentOf(d.Path); token.ThrowIfCancellationRequested();
                if (parent is not null) break;
            }
            if (parent is not null && groups.FirstOrDefault(g => string.Equals(g.Parent, parent, StringComparison.OrdinalIgnoreCase)) is { } same)
            { same.Members.AddRange(instance); continue; }
            groups.Add(new(parent is null ? instance.Key : parent[(parent.LastIndexOf('\\') + 1)..].ToLowerInvariant(), parent, [.. instance]));
        }
        return groups.Select(g => NameOf(next, g)).ToList();
    }
    private static string PathText(byte[] path) => System.Text.Encoding.Latin1.GetString(path);
    /// <summary>Follow-up review on #842: a receiver keeps the name it was first read under while its collections stay
    /// enumerated. Otherwise a USB device lookup that fails for one poll renamed it from its USB instance to its HID
    /// instance, and a second receiver of a family (whose key carries the name) moved to another key and lost its icon
    /// settings and history for that poll. The name is looked up per group after grouping, so a remembered name never
    /// joins interfaces whose USB device is unknown; the halves of a receiver split that way share its name, and Poll
    /// keeps one row per key. Two remembered names in one group (a receiver first read as two halves) resolve to the
    /// ordinally first, never by list order.</summary>
    private ReceiverGroup NameOf(KeyState next, ReceiverGroup group)
    {
        string? known = group.Members.Select(d => next.ReceiverOfPath.GetValueOrDefault(PathText(d.Path))).OfType<string>().Order(StringComparer.Ordinal).FirstOrDefault();
        if (known is null || known == group.Receiver) return group;
        diagnostics.Add($"  receiver {group.Receiver}: keeps its earlier name {known}"); return group with { Receiver = known };
    }
    // Keys follow the receiver, never its place in the list (review on #842, same rule as the Stinger 2 on #788):
    // per icon key one receiver holds the plain key, so a single device keeps the key it always had, and every other
    // receiver gets its instance appended and keeps that key for as long as the app runs, also after the holder is
    // unplugged. The plain key moves to another receiver only while none has been given a suffixed key (a lone
    // receiver moved to another USB port gets a new instance and still finds its settings and history).
    private static string KeyOf(KeyState next, string key, string receiver, IReadOnlyCollection<string> present)
    {
        if (!next.PlainHolders.TryGetValue(key, out var holder) || (!next.Suffixed.Any(s => s.Key == key) && !present.Contains(holder)))
        {
            holder = present.Order(StringComparer.Ordinal).FirstOrDefault(r => !next.Suffixed.Contains((key, r))) ?? holder;
            if (holder is not null) next.PlainHolders[key] = holder;
        }
        if (receiver == holder) return key;
        next.Suffixed.Add((key, receiver)); return $"{key}:{receiver}";
    }
    private static bool LongEnough(HidReportLengthLookup lengths, HidDeviceInfo d, HidReportField field, int minimum, CancellationToken token)
    { token.ThrowIfCancellationRequested(); bool result = lengths.LengthAtLeast(d.Path, field, minimum); token.ThrowIfCancellationRequested(); return result; }
    /// <summary>One poll; every key, name and model it learns goes into <paramref name="next"/>, which Guarded
    /// commits only if the poll is not cancelled before its result is delivered.</summary>
    private async Task<IReadOnlyList<DeviceStatus>> Poll(KeyState next, CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var read = new List<(ushort Pid, string Receiver, IReadOnlyList<HidDeviceInfo> Members, int Model, (int Level, bool Charging)? Got)>(); var lengths = HidReportLengthLookup.For(caps);
        foreach (ushort pid in Pids)
        {
            var entries = infos.Where(d => d.ProductId == pid).ToArray();
            // wraith.py (#687): length_at_least(d, "feature_report_byte_length", 9).
            var colls = entries.Where(d => d.UsagePage == 0xff05 && LongEnough(lengths, d, HidReportField.Feature, 9, token)).ToArray();
            if (colls.Length == 0) continue;
            // Wraith and INCOTT receivers share these ids (review on #842): with two physical receivers the identity
            // and the pushed status must come from the same one, so each is probed, asked and listened to on its own
            // collections only. One receiver keeps reading all collections of its id together, as before.
            var receivers = ReceiverGroups(next, entries.Where(d => d.UsagePage == 0xff05), token);
            if (receivers.Count == 1)
            {
                if (Probe(colls, token) is not int model) continue;
                next.Models[pid] = model; read.Add((pid, receivers[0].Receiver, receivers[0].Members, model, await ReadStatus(entries, colls, pid == Cable, token).ConfigureAwait(false)));
                continue;
            }
            diagnostics.Add($"pid {pid:x4}: {receivers.Count} receivers, each read on its own");
            if (receivers.Any(r => r.Parent is null)) diagnostics.Add("  USB device unknown for some interfaces: their collections are not combined with another interface's");
            foreach (var receiver in receivers)
            {
                var own = colls.Where(receiver.Members.Contains).ToArray();
                if (own.Length == 0) continue;
                diagnostics.Add($"  receiver {receiver.Receiver}");
                if (Probe(own, token) is not int model) continue;
                next.Models[pid] = model; read.Add((pid, receiver.Receiver, receiver.Members, model, await ReadStatus(receiver.Members, own, pid == Cable, token).ConfigureAwait(false)));
            }
        }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        // Names of collections that left the enumeration are forgotten (a failed enumeration returned above, so it
        // forgets nothing); every collection of a group that was read keeps that group's name. Both, like KeyOf's
        // holder and suffix changes, land in the staged state only.
        var enumerated = infos.Select(d => PathText(d.Path)).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in next.ReceiverOfPath.Keys.Where(p => !enumerated.Contains(p)).ToArray()) next.ReceiverOfPath.Remove(gone);
        foreach (var row in read) foreach (var d in row.Members) next.ReceiverOfPath[PathText(d.Path)] = row.Receiver;
        foreach (var (pid, receiver, _, model, got) in read)
        {
            string key = KeyFor(model, pid); var present = read.Where(r => KeyFor(r.Model, r.Pid) == key).Select(r => r.Receiver).ToArray();
            var status = new DeviceStatus(KeyOf(next, key, receiver, present), DisplayName(model), got?.Level, got?.Charging ?? false, got is not null, Name, Kind: "mouse", Via: pid == Cable ? "USB cable" : "2.4 GHz receiver");
            // Two rows under one key are halves of one receiver that kept its name while its USB device was unknown:
            // show one icon, with the half that read a level.
            int same = output.FindIndex(s => s.Key == status.Key);
            if (same < 0) output.Add(status);
            else if (output[same].Level is null && status.Level is not null) output[same] = status;
        }
        return output;
    }
}
