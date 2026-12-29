using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Generic;

public sealed partial class GenericHidProtocolProvider
{
    private readonly Dictionary<string, HidReportLengths?> orderedMetadata = new(StringComparer.Ordinal);
    private static string PathIdentity(HidDeviceGroupDefinition group, Candidate candidate) =>
        (group.DeduplicatePerPid ? candidate.Info.ProductId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" : "") +
        Convert.ToHexString(candidate.Info.Path);

    private HidReportLengths? ReadCaps(byte[] path)
    {
        if (!Definition.GroupOrderByEnumeration) return reportCaps?.Get(path);
        string key = Convert.ToHexString(path);
        if (!orderedMetadata.TryGetValue(key, out var value)) orderedMetadata[key] = value = reportCaps?.Get(path);
        return value;
    }

    private IEnumerable<HidDeviceGroupDefinition> GroupsForPoll(IReadOnlyList<HidDeviceInfo> infos, SiblingScope? siblings = null)
    {
        if (!Definition.GroupOrderByEnumeration) return Definition.Groups;
        int FirstEligible(HidDeviceGroupDefinition group)
        {
            foreach (var candidate in Ordered(group, infos, scope: siblings).Where(candidate => CollectionMatches(candidate.Binding.Filter, candidate.Info)))
                if (CapsMatch(candidate.Binding.Filter, candidate.Info.Path)) return candidate.Position;
            return int.MaxValue;
        }
        return Definition.Groups.OrderBy(FirstEligible).ToArray();
    }

    private void ClearRetained(HidDeviceGroupDefinition group) { retained.Remove(group.Key); rememberedNames.Remove(group.Key); }
    private void Remember(HidDeviceGroupDefinition group, HidDeviceBinding binding, HidDeviceInfo? info, ParsedHidStatus reading)
    {
        if (reading.Level is not int level) return;
        string? display = group.CacheName ? Status(group, binding, reading, info).Name : null;
        retained[group.Key] = new(level, reading.Charging, clock.UnixSeconds, reading.ChargingKnown, display, group.ClearOnPathChange ? info?.Path.ToArray() : null);
    }

    public int EstimateLevel(int voltage, string curve = "level") =>
        HidValueCurves.Evaluate(Definition.Curves.Single(item => item.Id == curve), voltage);

    public string DisplayName(string? product, bool isDongle = false)
    {
        var group = Definition.Groups[0]; var policy = group.NamePolicy;
        string name = (product ?? "").Trim();
        if (policy is null) return name.Length == 0 ? group.Name : name;
        if (isDongle || name.Length == 0) return policy.DongleFallback;
        return name.Contains(policy.ContainsIgnoreCase, StringComparison.OrdinalIgnoreCase) ? name : policy.Prefix + name;
    }

    /// <summary>Full VID/PID/product identity only; collection/caps gates remain separate.</summary>
    public bool MatchesIdentity(HidDeviceInfo info) => Definition.Groups.Any(group =>
        group.Bindings.Any(binding => IdentityMatches(binding, info)));

    /// <summary>Source query helper with the same full safety gate as live polling.
    /// Never enumerates or mutates a retained poll reading.</summary>
    public async Task<ParsedHidStatus?> QueryAsync(HidDeviceInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            orderedMetadata.Clear();
            foreach (var group in Definition.Groups)
            foreach (var candidate in Ordered(group, [info]).Where(candidate => CollectionMatches(candidate.Binding.Filter, candidate.Info)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!CapsMatch(candidate.Binding.Filter, candidate.Info.Path)) continue;
                var result = await ReadCandidate(candidate, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested(); return result.Reading;
            }
            return null;
        }
        finally { pollGate.Release(); }
    }
}
