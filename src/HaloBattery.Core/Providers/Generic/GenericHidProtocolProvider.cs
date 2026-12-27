using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Generic;

/// <summary>Reviewed, static JSON protocols only. The common engine owns discovery,
/// bounded request/read exchanges, parsing and per-model identity/retention. Sources
/// and exact commands are declared in each embedded definition. No configuration
/// write, user expression, arbitrary file definition or inferred probe is executed.</summary>
public sealed partial class GenericHidProtocolProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonicSeconds;
    private readonly IGenericHidReportCaps? reportCaps;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, CachedReading> retained = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> rememberedNames = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Group, ushort Pid), byte[]> selectedPaths = new();
    private sealed record CachedReading(int Level, bool Charging, double When, bool ChargingKnown = true, string? DisplayName = null, byte[]? Path = null);
    private sealed record Candidate(HidDeviceGroupDefinition Group, HidDeviceBinding Binding, HidDeviceInfo Info, int Position, int BindingPosition);
    // #816: one poll's physical-receiver lookups for requireSibling groups (each HID path asked at
    // most once) and whether the "can't tell the receivers apart" line was already written.
    private sealed class SiblingScope(Action<string>? note)
    {
        public readonly Dictionary<string, string?> Parents = new(StringComparer.Ordinal);
        public readonly Action<string>? Note = note;
        public bool Noted;
    }
    public HidProtocolDefinition Definition { get; }
    public string Name => Definition.ProviderName ?? Definition.Name;
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public GenericHidProtocolProvider(string definitionName, IHidTransport transport,
        IClock? clock = null, IGenericHidReportCaps? reportCaps = null, Func<double>? monotonicSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        Definition = GenericHidDefinitions.Get(definitionName);
        this.transport = transport;
        this.clock = clock ?? new SystemClock();
        this.monotonicSeconds = monotonicSeconds ?? (clock is null or SystemClock
            ? () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency
            : () => this.clock.UnixSeconds);
        this.reportCaps = reportCaps ?? (transport is HidApiNative or HidEnumerationCache ? new GenericWindowsReportCaps() : null);
    }

    public ParsedHidStatus? Parse(string parserId, ReadOnlySpan<byte> response, bool cable = false,
        bool allowFull = false, byte? command = null) =>
        HidReplyDecoder.Parse(Parser(parserId), response, cable, allowFull, command, Definition.Curves);
    public byte[] Normalize(string parserId, ReadOnlySpan<byte> response) => HidReplyDecoder.Normalize(Parser(parserId), response);
    private HidReplyParserDefinition Parser(string id) => Definition.Parsers.First(p => p.Id == id);
    private HidExchangeDefinition Exchange(string id) => Definition.Exchanges.First(e => e.Id == id);

    public byte[] BuildRequest(string exchangeId, bool cable = false, byte? command = null) =>
        BuildPacket(Exchange(exchangeId), cable, command);
    private static byte[] BuildPacket(HidExchangeDefinition exchange, bool cable, byte? command, int? length = null)
    {
        var packet = exchange.Packet;
        var prefix = Convert.FromHexString(string.Concat(packet.Prefix.Where(c => !char.IsWhiteSpace(c))));
        var report = new byte[length ?? packet.Length];
        prefix.CopyTo(report.AsSpan(packet.LeadingZero ? 1 : 0));
        var cmd = command ?? (exchange.Command is int declaredCommand ? (byte)declaredCommand : (byte?)null);
        foreach (var patch in packet.Patches)
        {
            int patchValue = patch.EchoCommand ? cmd ?? throw new InvalidDataException("Missing request command.")
                : patch.CableValue is int wired ? cable ? wired : patch.ReceiverValue!.Value : patch.Value!.Value;
            report[patch.Offset] = checked((byte)patchValue);
        }
        return report;
    }

    public GenericHidModel? Model(ushort pid, int? model = null)
    {
        foreach (var group in Definition.Groups)
        foreach (var binding in group.Bindings)
            if (binding.AnyPid || binding.Pid == pid)
            {
                var identity = ReplyIdentity(group, pid, model);
                return new(identity?.Key ?? group.Key, identity?.Name ?? binding.Name ?? group.Name,
                    binding.Cable, binding.AllowFull, binding.Exchange);
            }
        return null;
    }

    private static HidReplyIdentity? ReplyIdentity(HidDeviceGroupDefinition group, int pid, int? model) =>
        group.ReplyIdentities.FirstOrDefault(identity => identity.Pid == pid && identity.Model == model) ??
        group.ReplyIdentities.FirstOrDefault(identity => identity.Pid == pid && identity.Model is null);

    public int CandidateScore(HidDeviceInfo info, bool interfacePresent = true) => Score(Definition.Groups[0].Ranking, info, interfacePresent);
    private static int Score(HidEndpointRanking? rank, HidDeviceInfo info, bool interfacePresent = true)
    {
        if (rank is null) return 0;
        int score = (rank.Page == info.UsagePage ? rank.PageWeight : 0) +
            (rank.Usage == info.Usage ? rank.UsageWeight : 0);
        if (rank.InterfaceCeiling is int ceiling && interfacePresent)
            score += Math.Max(0, ceiling - Math.Min(info.InterfaceNumber, ceiling));
        if (rank.PreferredInterface is int preferred)
            return info.InterfaceNumber == preferred ? -score : 4096 - score;
        return -score;
    }

    /// <summary>Pure source selector. AM's standalone collection helper deliberately
    /// supplies requireIdentity=false; live polling always enforces the full identity.</summary>
    public IReadOnlyList<HidDeviceInfo> SelectCandidates(IReadOnlyList<HidDeviceInfo> infos, bool requireIdentity = true)
    {
        var group = Definition.Groups[0];
        var candidates = Ordered(group, infos, requireIdentity, enforceVendor: group.Bindings.Any(binding => binding.Filter.RequireVendorInSelector), new(null)).Where(c => CollectionMatches(c.Binding.Filter, c.Info));
        if (group.DeduplicatePaths) candidates = candidates.DistinctBy(c => Convert.ToHexString(c.Info.Path));
        if (group.ProductAfterDedup) candidates = candidates.Where(c => ProductMatches(c.Binding.Filter, c.Info));
        return (group.Selection == HidGroupSelection.First ? candidates.Take(1) : candidates).Select(c => c.Info).ToArray();
    }

    private IEnumerable<Candidate> Ordered(HidDeviceGroupDefinition group, IReadOnlyList<HidDeviceInfo> infos, bool identity = true, bool enforceVendor = true, SiblingScope? scope = null)
    {
        var candidates = new List<Candidate>();
        if (group.RequireSibling is not null) scope ??= new(Note);
        for (int index = 0; index < infos.Count; index++)
        for (int bindingIndex = 0; bindingIndex < group.Bindings.Length; bindingIndex++)
        {
            var binding = group.Bindings[bindingIndex];
            if (identity && !IdentityMatches(binding, infos[index], enforceVendor, group.ProductAfterDedup)) continue;
            if (!identity && bindingIndex != 0) continue;
            // Only a collection the binding would read is checked (and only it costs a lookup);
            // the others can never be read anyway.
            if (group.RequireSibling is { } sibling && !(CollectionMatches(binding.Filter, infos[index]) &&
                HasSibling(sibling, infos, infos[index], scope!))) continue;
            var effective = binding.AnyPid ? new HidDeviceBinding
            {
                Pid = infos[index].ProductId, Vid = binding.Vid, Cable = !group.DonglePids.Contains((int)infos[index].ProductId),
                Name = binding.Name, Exchange = binding.Exchange, AllowFull = binding.AllowFull, Filter = binding.Filter
            } : binding;
            candidates.Add(new(group, effective, infos[index], index, bindingIndex));
        }
        if (group.DeduplicateBeforeOrder)
            candidates = candidates.Where(candidate => CollectionMatches(candidate.Binding.Filter, candidate.Info))
                .DistinctBy(candidate => PathIdentity(group, candidate)).ToList();
        IEnumerable<Candidate> ordered = group.Order switch
        {
            HidGroupOrder.Definition => candidates.OrderBy(c => c.BindingPosition).ThenBy(c => c.Position),
            HidGroupOrder.Ranked => candidates.OrderBy(c => Score(group.Ranking, c.Info)).ThenBy(c => c.Position),
            HidGroupOrder.PidEnumeration => candidates.GroupBy(c => c.Info.ProductId).SelectMany(g => g),
            HidGroupOrder.CableFirst => candidates.OrderBy(c => !c.Binding.Cable).ThenBy(c => c.Position),
            HidGroupOrder.PidEnumerationCableFirst => candidates.GroupBy(c => c.Info.ProductId)
                .OrderBy(g => !g.First().Binding.Cable).SelectMany(g => g),
            _ => candidates.OrderBy(c => c.Position)
        };
        if (group.PreferSuccessfulPath)
            ordered = ordered.OrderBy(candidate => candidate.BindingPosition).ThenBy(candidate =>
                selectedPaths.TryGetValue((group.Key, candidate.Info.ProductId), out var path) && candidate.Info.Path.AsSpan().SequenceEqual(path) ? 0 : 1)
                .ThenBy(candidate => candidate.Position);
        return ordered;
    }

    /// <summary>#816: the sibling collection must be on the same physical receiver as the candidate
    /// (the same composite USB device; Windows gives each interface its own HID instance id, so the
    /// path alone can't tell). Only a positive match counts: the candidate's receiver and a
    /// sibling's receiver both resolve and are equal. When the candidate's receiver is unknown, or
    /// no known sibling matches and some sibling's receiver is unknown, nothing is asked and one
    /// Diagnostics line per poll says so. Counting collections is no substitute (#850 review): one
    /// receiver exposing only the interface-3 collection and another exposing only the interface-4
    /// one also look like "one candidate, one sibling".</summary>
    private bool HasSibling(HidSiblingCollection sibling, IReadOnlyList<HidDeviceInfo> infos, HidDeviceInfo info, SiblingScope scope)
    {
        var siblings = infos.Where(other => other.VendorId == info.VendorId && other.ProductId == info.ProductId &&
            string.Equals(other.Product ?? "", info.Product ?? "", StringComparison.Ordinal) &&
            other.UsagePage == sibling.Page && other.Usage == sibling.Usage &&
            (sibling.Interface is null || other.InterfaceNumber == sibling.Interface)).DistinctBy(other => Convert.ToHexString(other.Path)).ToArray();
        if (siblings.Length == 0) return false;
        string? parent = PhysicalParent(info.Path, scope);
        if (parent is not null && siblings.Any(other => PhysicalParent(other.Path, scope) == parent)) return true;
        if (parent is not null && siblings.All(other => PhysicalParent(other.Path, scope) is not null)) return false;
        if (!scope.Noted)
        {
            scope.Noted = true;
            scope.Note?.Invoke($"[{Name}] {info.VendorId:x4}:{info.ProductId:x4} \"{info.Product}\": Windows didn't say which USB receiver " +
                $"a candidate collection or its {sibling.Page:x4}:{sibling.Usage:x4} sibling belongs to; not asking it");
        }
        return false;
    }

    private string? PhysicalParent(byte[] path, SiblingScope scope)
    {
        string key = Convert.ToHexString(path);
        if (scope.Parents.TryGetValue(key, out var known)) return known;
        string? parent;
        try { parent = transport.PhysicalParentOf(path); }
        catch (Exception error) when (IsIoError(error)) { parent = null; }
        if (string.IsNullOrWhiteSpace(parent)) parent = null;
        return scope.Parents[key] = parent?.ToUpperInvariant();
    }

    private bool IdentityMatches(HidDeviceBinding binding, HidDeviceInfo info, bool enforceVendor = true, bool deferProduct = false)
    {
        if (!binding.AnyPid && info.ProductId != binding.Pid || enforceVendor && !(binding.Vid is int vid ? info.VendorId == vid : Definition.VendorIds.Contains((int)info.VendorId))) return false;
        return deferProduct || ProductMatches(binding.Filter, info);
    }
    private static bool ProductMatches(HidCollectionFilter filter, HidDeviceInfo info)
    {
        var product = info.Product ?? "";
        if (filter.CollapseProductWhitespace) product = HidProductIdentity.CollapseWhitespace(product);
        else if (filter.TrimProduct) product = product.Trim();
        if (filter.CollapseProductWhitespace && filter.ProductIgnoreCase && filter.ProductEquals is string exact)
            return HidProductIdentity.CaseFoldEqualsAscii(product, exact);
        var comparison = filter.ProductIgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return (filter.ProductEquals is null || string.Equals(product, filter.ProductEquals, comparison)) &&
            (filter.ProductContains is null || product.Contains(filter.ProductContains, comparison));
    }
    private static bool CollectionMatches(HidCollectionFilter filter, HidDeviceInfo info) =>
        (filter.Page is null || filter.Page == info.UsagePage) && (filter.Pages.Length == 0 || filter.Pages.Contains((int)info.UsagePage)) && (filter.Usage is null || filter.Usage == info.Usage) &&
        (filter.Interface is null || filter.Interface == info.InterfaceNumber);
    private static bool LengthMatches(HidLengthConstraint? rule, int? actual) => rule is null || actual is null && rule.AllowUnknown || actual is int length &&
        (rule.Exact is null || rule.Exact == length) && (rule.Min is null || length >= rule.Min) && (rule.Max is null || length <= rule.Max);
    private bool CapsMatch(HidCollectionFilter filter, byte[] path)
    {
        if (filter.InputLength is null && filter.OutputLength is null && filter.FeatureLength is null) return true;
        HidReportLengths? caps;
        try { caps = ReadCaps(path); }
        catch (Exception error) when (IsIoError(error)) { Note("metadata: " + error.Message); return false; }
        return LengthMatches(filter.InputLength, caps?.Input) && LengthMatches(filter.OutputLength, caps?.Output) && LengthMatches(filter.FeatureLength, caps?.Feature);
    }
    private IEnumerable<Candidate> Eligible(HidDeviceGroupDefinition group, IReadOnlyList<Candidate> collected)
    {
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        var donePids = new HashSet<ushort>();
        foreach (var candidate in collected)
        {
            if (group.Selection == HidGroupSelection.FirstPerPid && donePids.Contains(candidate.Info.ProductId)) continue;
            if (group.DeduplicatePaths && !seenPaths.Add(PathIdentity(group, candidate))) continue;
            if (group.ProductAfterDedup && !ProductMatches(candidate.Binding.Filter, candidate.Info)) continue;
            if (group.RememberCableName && candidate.Binding.Cable && candidate.Binding.Name is string cableName) rememberedNames[group.Key] = cableName;
            if (group.CacheSelectedPath && selectedPaths.TryGetValue((group.Key, candidate.Info.ProductId), out var old))
            {
                var cached = collected.FirstOrDefault(c => c.Info.ProductId == candidate.Info.ProductId && c.Info.Path.AsSpan().SequenceEqual(old));
                if (cached is not null)
                {
                    donePids.Add(candidate.Info.ProductId);
                    yield return cached;
                    if (group.Selection == HidGroupSelection.First) yield break;
                    continue;
                }
                selectedPaths.Remove((group.Key, candidate.Info.ProductId));
            }
            if (!CapsMatch(candidate.Binding.Filter, candidate.Info.Path)) continue;
            if (group.CacheSelectedPath) selectedPaths[(group.Key, candidate.Info.ProductId)] = candidate.Info.Path.ToArray();
            if (group.Selection == HidGroupSelection.FirstPerPid) donePids.Add(candidate.Info.ProductId);
            yield return candidate;
            if (group.Selection == HidGroupSelection.First) yield break;
        }
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            orderedMetadata.Clear();
            cancellationToken.ThrowIfCancellationRequested();
            var infos = new List<HidDeviceInfo>();
            try
            {
                foreach (int vid in Definition.VendorIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // The shared HidEnumerationCache checks cfgmgr32 presence before
                    // opening hidapi. No eligible VID means no native data operation.
                    infos.AddRange(transport.Enumerate(checked((ushort)vid)));
                }
            }
            catch (Exception error) when (IsIoError(error)) { Note("enumerate: " + error.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            var result = new List<DeviceStatus>();
            var siblings = new SiblingScope(Note);
            if (Definition.InterleaveGroups)
            {
                var handled = new HashSet<string>(StringComparer.Ordinal);
                var all = Definition.Groups.SelectMany(group => Ordered(group, infos, scope: siblings)
                    .Where(c => CollectionMatches(c.Binding.Filter, c.Info))).OrderBy(c => c.Position);
                foreach (var candidate in all)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (handled.Contains(candidate.Group.Key) || !CapsMatch(candidate.Binding.Filter, candidate.Info.Path)) continue;
                    var attempt = await ReadCandidate(candidate, cancellationToken).ConfigureAwait(false);
                    var reading = attempt.Reading;
                    if (reading is null) continue;
                    cancellationToken.ThrowIfCancellationRequested();
                    handled.Add(candidate.Group.Key);
                    result.Add(Status(candidate.Group, candidate.Binding, reading, candidate.Info));
                }
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }
            foreach (var group in GroupsForPoll(infos, siblings))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var identities = Ordered(group, infos, scope: siblings).ToArray();
                if (identities.Length == 0) { if (group.ClearOnNoIdentity) ClearRetained(group); AddMissing(result, group, group.OnNoIdentity, false); continue; }
                var collected = identities.Where(c => CollectionMatches(c.Binding.Filter, c.Info)).ToArray();
                if (collected.Length == 0) { if (group.ClearOnNoCollection) ClearRetained(group); AddMissing(result, group, group.OnNoCollection, group.RetainOnNoCollection); continue; }
                if (group.ClearOnPathChange && retained.TryGetValue(group.Key, out var kept) && kept.Path is { } keptPath &&
                    !collected.Any(candidate => candidate.Info.Path.AsSpan().SequenceEqual(keptPath))) ClearRetained(group);
                int count = 0; bool omitMissing = false;
                var successfulPids = new HashSet<ushort>();
                var triedPids = new Dictionary<ushort, int>();
                ParsedHidStatus? first = null;
                HidDeviceBinding? firstBinding = null;
                HidDeviceInfo? firstInfo = null;
                foreach (var candidate in Eligible(group, collected))
                {
                    if (group.FirstSuccessPerPid && successfulPids.Contains(candidate.Info.ProductId)) continue;
                    int tried = triedPids.GetValueOrDefault(candidate.Info.ProductId);
                    if (group.MaxCandidatesPerPid is int maximum && tried >= maximum) continue;
                    triedPids[candidate.Info.ProductId] = tried + 1;
                    count++;
                    cancellationToken.ThrowIfCancellationRequested();
                    var attempt = await ReadCandidate(candidate, cancellationToken).ConfigureAwait(false);
                    var reading = attempt.Reading;
                    if (reading is null) { omitMissing |= attempt.Omit; continue; }
                    cancellationToken.ThrowIfCancellationRequested();
                    successfulPids.Add(candidate.Info.ProductId);
                    if (group.PreferSuccessfulPath) selectedPaths[(group.Key, candidate.Info.ProductId)] = candidate.Info.Path.ToArray();
                    if (group.CacheLastAnswer) Remember(group, candidate.Binding, candidate.Info, reading);
                    if (group.EmitAll)
                    {
                        AddStatus(result, group, Status(group, candidate.Binding, reading, candidate.Info));
                        continue;
                    }
                    bool replace = first is null || group.Choose == HidReadingChoice.LastUntilCharging ||
                        group.Choose == HidReadingChoice.FirstCharging && reading.Charging ||
                        group.Choose == HidReadingChoice.FirstChargingAfterAllPids && !first.Charging && reading.Charging;
                    if (replace) { first = reading; firstBinding = candidate.Binding; firstInfo = candidate.Info; }
                    if (group.Choose == HidReadingChoice.FirstChargingAfterAllPids) continue;
                    if (group.Choose is HidReadingChoice.FirstCharging or HidReadingChoice.LastUntilCharging)
                    { if (reading.Charging) break; continue; }
                    if (!group.ProbeUntilCharging || reading.Charging) break;
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (group.EmitAll) continue;
                if (first is null) { if (omitMissing) continue; AddMissing(result, group, count == 0 ? group.OnNoEligible : group.OnSilence, count != 0); continue; }
                if (!group.CacheLastAnswer) Remember(group, firstBinding!, firstInfo, first);
                result.Add(WithPresenceCharging(group, infos, collected, Status(group, firstBinding!, first, firstInfo)));
            }
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        finally { pollGate.Release(); }
    }

    /// <summary>#701: a reading counts as charging while one of the group's
    /// <see cref="HidDeviceGroupDefinition.ChargingWhilePresent"/> ids is listed (infos hold only the
    /// definition's vendors). That device is only looked for in the list; it is never opened or asked.
    /// Only a reading reaches here: a headset that is off gives none, so it is never made charging.
    /// The listed id says only that SOME headset of this model is on the cable, not which receiver it
    /// belongs to, and the group publishes one receiver's reading (review on #828). So the rule applies
    /// only while exactly one physical receiver is attached: <paramref name="receivers"/> are the group's
    /// matching collections (binding pid + collection filter, e.g. the 810's interface 5), counted per
    /// device instance in the HID path (<see cref="HyperXProvider.Stinger2Receiver"/>), which every
    /// collection of one receiver interface shares. With two or more receivers the reading keeps its own
    /// charging state (unknown for the 810).</summary>
    private DeviceStatus WithPresenceCharging(HidDeviceGroupDefinition group, IReadOnlyList<HidDeviceInfo> infos, IReadOnlyList<Candidate> receivers, DeviceStatus status)
    {
        if (group.ChargingWhilePresent.Length == 0) return status;
        var cable = infos.FirstOrDefault(info => group.ChargingWhilePresent.Contains(info.ProductId));
        if (cable is null) return status;
        int count = receivers.Select(candidate => HyperXProvider.Stinger2Receiver(candidate.Info.Path)).Distinct(StringComparer.Ordinal).Count();
        if (count > 1)
        {
            Note($"{group.Name}: {cable.VendorId:x4}:{cable.ProductId:x4} is listed, but {count} receivers are attached and it can't be tied to one of them: charging left unknown");
            return status;
        }
        Note($"{group.Name}: {cable.VendorId:x4}:{cable.ProductId:x4} is listed, so the headset is on the PC's USB cable: charging");
        return status with { Charging = true, ChargingKnown = true };
    }

    private static void AddStatus(List<DeviceStatus> output, HidDeviceGroupDefinition group, DeviceStatus status)
    {
        int index = group.MergeByReplyIdentity ? output.FindIndex(value => value.Key == status.Key) : -1;
        if (index < 0) { output.Add(status); return; }
        var old = output[index];
        output[index] = old with
        {
            Level = Math.Max(old.Level ?? 0, status.Level ?? 0),
            Charging = old.Charging || status.Charging,
            Via = status.Charging ? status.Via : old.Via
        };
    }

    private DeviceStatus Status(HidDeviceGroupDefinition group, HidDeviceBinding binding, ParsedHidStatus reading, HidDeviceInfo? info = null)
    {
        bool online = reading.Online;
        int? level = reading.Level;
        if (group.ReceiverZeroOffline && !binding.Cable && level is null or 0) { online = false; level = null; }
        if (group.NullLevelOffline && !online) level = null;
        string name = rememberedNames.GetValueOrDefault(group.Key) ?? binding.Name ?? group.Name;
        if (group.NameFromProduct && info is not null)
        {
            string product = info.Product ?? "";
            if (group.TrimProductName) product = product.Trim();
            if (!string.IsNullOrEmpty(product)) name = product;
        }
        var identity = ReplyIdentity(group, binding.Pid, reading.Model);
        if (group.NamePolicy is not null && info is not null) name = DisplayName(info.Product, !binding.Cable);
        if (identity is not null) name = identity.Name;
        bool viaCable = reading.Transport is int transport ? transport == 0 : binding.Cable;
        string via = online || group.PreserveOfflineVia ? viaCable ? group.CableVia : group.ReceiverVia : "";
        return new(identity?.Key ?? group.Key, name, level, reading.Charging, online, group.StatusProvider ?? Name, Approx: reading.Charging ? group.ApproxWhenCharging ?? "" : "", Kind: group.Kind,
            Via: via, WakeOnInput: group.WakeOnInput && (!group.WakeOnlyWithLevel || level.HasValue) && (!group.WakeOnlyOffline || !online), ChargingKnown: reading.ChargingKnown);
    }
    private void AddMissing(List<DeviceStatus> output, HidDeviceGroupDefinition group, HidMissingPolicy policy, bool silence)
    {
        if (policy == HidMissingPolicy.Omit) return;
        bool fresh = retained.TryGetValue(group.Key, out var saved) &&
            (group.RetentionSeconds is null || clock.UnixSeconds - saved.When < group.RetentionSeconds.Value);
        if (!fresh && group.ClearOnExpiry) ClearRetained(group);
        bool use = fresh && (policy == HidMissingPolicy.Retain || silence);
        if (!use && policy == HidMissingPolicy.Retain) return;
        output.Add(new(group.Key, use && group.CacheName ? saved!.DisplayName ?? group.Name : rememberedNames.GetValueOrDefault(group.Key) ?? group.Name,
            use ? saved!.Level : null, use && group.PreserveOfflineCharging && saved!.Charging,
            false, group.StatusProvider ?? Name, Kind: group.Kind, WakeOnInput: group.WakeOnInput && (!group.WakeOnlyWithLevel || use),
            ChargingKnown: use && group.PreserveOfflineChargingKnown ? saved!.ChargingKnown : group.OfflineChargingKnown ?? true,
            Asleep: use && group.MarkRetainedAsleep, PollingStale: use && group.MarkRetainedStale));
    }

    private async Task<CandidateResult> ReadCandidate(Candidate candidate, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var exchange = Exchange(candidate.Binding.Exchange);
            int? metadataReadLength = null, expectedWriteLength = null;
            if (exchange.CapsInputOutput)
            {
                var caps = ReadCaps(candidate.Info.Path);
                if (caps is not null)
                {
                    if (caps.Input is < 33 or > 32768 || caps.Output is < 33 or > 32768) return new(null);
                    metadataReadLength = caps.Input; expectedWriteLength = caps.Output;
                }
            }
            device = transport.OpenPath(candidate.Info.Path);
            if (exchange.SetBlocking)
            {
                try { device.SetNonBlocking(false); }
                catch (Exception error) when (IsIoError(error) || error is NotSupportedException) { Note("blocking mode: " + error.Message); }
            }
            int? outputLength = null;
            if (exchange.Packet.UseOutputReportLength || exchange.Packet.UseFeatureReportLength)
            {
                int? length = null;
                try { var caps = ReadCaps(candidate.Info.Path);
                    length = exchange.Packet.UseFeatureReportLength ? caps?.Feature : caps?.Output; }
                catch (Exception error) when (IsIoError(error)) { Note("output metadata: " + error.Message); }
                int required = ProtocolJson.DecodeHex(exchange.Packet.Prefix).Length + (exchange.Packet.LeadingZero ? 1 : 0);
                if (exchange.Packet.Patches.Length != 0) required = Math.Max(required, exchange.Packet.Patches.Max(patch => patch.Offset) + 1);
                int requested = length is null or 0 ? exchange.Packet.FallbackLength : length.Value;
                // Metadata is a length source, never permission to send additional commands.
                if (requested < 0 || requested > (exchange.Packet.UseFeatureReportLength ? 65535 : 4096)) throw new IOException("Invalid output report length.");
                outputLength = Math.Max(required, requested);
            }
            if (candidate.Group.Sequence is { } sequence)
                return await ExecuteSequence(device, sequence, candidate.Binding, token).ConfigureAwait(false);
            var main = (await ExecuteDetailed(device, exchange, candidate.Binding, token, outputLength, metadataReadLength, expectedWriteLength).ConfigureAwait(false)).Reading;
            token.ThrowIfCancellationRequested();
            if (main is null) return new(null);
            if (candidate.Group.OptionalChargingExchange is string charger)
            {
                var extra = await Execute(device, Exchange(charger), candidate.Binding, token).ConfigureAwait(false);
                main = main with { Charging = extra?.Level is int value && value != 0, ChargingKnown = extra is not null };
            }
            return new(main);
        }
        catch (Exception error) when (IsIoError(error)) { Note("read/open: " + error.Message); return new(null); }
        finally
        {
            if (device is not null)
                try { device.Dispose(); } catch (Exception error) { Note("close: " + error.Message); }
        }
    }

    private async Task<ParsedHidStatus?> Execute(IHidDevice device, HidExchangeDefinition exchange, HidDeviceBinding binding, CancellationToken token) =>
        (await ExecuteDetailed(device, exchange, binding, token).ConfigureAwait(false)).Reading;

    private async Task<ExchangeResult> ExecuteDetailed(IHidDevice device, HidExchangeDefinition exchange, HidDeviceBinding binding, CancellationToken token,
        int? outputLength = null, int? inputLength = null, int? expectedWriteLength = null)
    {
        for (int drained = 0; drained < exchange.DrainMax; drained++)
        {
            token.ThrowIfCancellationRequested();
            byte[] stale;
            try { stale = device.Read(exchange.ReadLength, exchange.DrainTimeoutMs); }
            catch (Exception error) when (IsIoError(error)) { Note("drain: " + error.Message); return new(null, ExchangeFailure.Read); }
            token.ThrowIfCancellationRequested();
            if (stale.Length == 0) break;
        }
        double Now() => exchange.MonotonicDeadline ? monotonicSeconds() : clock.UnixSeconds;
        double exchangeDeadline = exchange.DeadlineScope == HidDeadlineScope.Exchange && exchange.DeadlineMs is int totalMs
            ? Now() + totalMs / 1000.0 : 0;
        int attempts = exchange.AlternativeSendLengths.Length == 0 ? exchange.Attempts : exchange.AlternativeSendLengths.Length;
        int traced = 0;
        void Trace(string what, byte[] bytes) { if (exchange.TraceReplies && traced++ < 8) Note($"[{Name}] {what} {Convert.ToHexString(bytes.AsSpan(0, Math.Min(bytes.Length, 12))).ToLowerInvariant()} ({bytes.Length} bytes)"); }
        bool outcome = exchange.TraceReplies || exchange.TraceOutcome;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (attempt > 0 && exchange.RetryDelayMs != 0) await Delay(exchange.RetryDelayMs, token).ConfigureAwait(false);
            try
            {
                var packet = BuildPacket(exchange, binding.Cable, null,
                    exchange.AlternativeSendLengths.Length == 0 ? outputLength : exchange.AlternativeSendLengths[attempt]);
                int sent = exchange.SendKind switch
                {
                    HidSendKind.SetFeature => device.SendFeatureReport(packet),
                    HidSendKind.Output => device.Write(packet),
                    _ => packet.Length
                };
                Trace("sent", packet);
                if (sent < 0 && exchange.NegativeSendFails || exchange.RequireExactWrite && sent != (expectedWriteLength ?? packet.Length))
                    return new(null, ExchangeFailure.Send);
            }
            catch (Exception error) when (IsIoError(error))
            {
                Note("send: " + error.Message);
                if (exchange.SendErrorPolicy == HidSendErrorPolicy.Abort) return new(null, ExchangeFailure.Send);
                continue;
            }
            if (exchange.AttemptReadDelaysMs.Length != 0)
                await Delay(exchange.AttemptReadDelaysMs[Math.Min(attempt, exchange.AttemptReadDelaysMs.Length - 1)], token).ConfigureAwait(false);
            double deadline = exchange.DeadlineScope == HidDeadlineScope.Exchange
                ? exchangeDeadline : Now() + (exchange.DeadlineMs ?? 0) / 1000.0;
            for (int read = 0; exchange.DeadlineMs is null ? read < (exchange.AlternativeReadLengths.Length == 0 ? exchange.ReadsPerAttempt : exchange.AlternativeReadLengths.Length) : Now() < deadline; read++)
            {
                token.ThrowIfCancellationRequested();
                if (exchange.ReadDelayMs != 0) await Delay(exchange.ReadDelayMs, token).ConfigureAwait(false);
                byte[] response;
                try
                {
                    response = exchange.ReadKind == HidReadKind.GetFeature
                        ? device.GetFeatureReport(checked((byte)exchange.ReportId), exchange.AlternativeReadLengths.Length == 0 ? exchange.ReadLength : exchange.AlternativeReadLengths[read])
                        : device.Read(inputLength ?? exchange.ReadLength, exchange.ReadTimeoutMs);
                }
                catch (Exception error) when (IsIoError(error))
                {
                    Note("reply: " + error.Message);
                    if (exchange.ReadErrorPolicy == HidReadErrorPolicy.Abort) return new(null, ExchangeFailure.Read);
                    continue;
                }
                token.ThrowIfCancellationRequested();
                if (response.Length != 0) Trace("reply", response);
                byte? expectedCommand = exchange.Command is int expected ? (byte)expected : null;
                if (exchange.IgnoredReplyChecks is { } ignored && response.Length >= ignored.MinLength &&
                    HidReplyDecoder.ChecksMatch(ignored.Checks, response, 0, binding.Cable, expectedCommand)) continue;
                // Some sourced query helpers finish on a command echo before the
                // caller parses its header/percentage. Invalid matching replies end
                // that exchange; unsolicited commands alone are skipped.
                if (exchange.StopAfterReplyChecks is { } stop)
                {
                    if (response.Length < stop.MinLength ||
                        !HidReplyDecoder.ChecksMatch(stop.Checks, response, 0, binding.Cable, expectedCommand)) continue;
                    return Completed(Parse(exchange.Parser, response, binding.Cable, binding.AllowFull, expectedCommand));
                }
                var parsed = Parse(exchange.Parser, response, binding.Cable, binding.AllowFull,
                    exchange.Command is int cmd ? checked((byte)cmd) : null);
                if (parsed is null)
                {
                    if (response.Length != 0 && exchange.InvalidReplyDelayMs != 0)
                        await Delay(exchange.InvalidReplyDelayMs, token).ConfigureAwait(false);
                    continue;
                }
                // A structurally matching scalar query has completed. Its caller
                // rejects an out-of-range value; it must not resend the query.
                if (parsed.Level is int level &&
                    (exchange.AcceptMin is int min && level < min || exchange.AcceptMax is int max && level > max)) return new(null, ExchangeFailure.Missing);
                if (outcome) Note($"[{Name}] read: {parsed.Level}%{(parsed.Charging ? " charging" : "")}");
                return Completed(parsed);
            }
            if (exchange.DeadlineScope == HidDeadlineScope.Exchange && exchange.DeadlineMs.HasValue && Now() >= exchangeDeadline) break;
        }
        if (outcome) Note($"[{Name}] no reply of the expected shape" + (exchange.DeadlineMs is int waited ? $" within {waited} ms" : ""));
        return new(null, ExchangeFailure.Missing);
    }
    private static bool IsIoError(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private ValueTask Delay(int milliseconds, CancellationToken token) => clock.DelayAsync(TimeSpan.FromMilliseconds(milliseconds), token);
    private void Note(string message) { if (diagnostics.Count < 64) diagnostics.Add(message); }
}

