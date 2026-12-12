using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tray.Shell;

/// <summary>One UI dispatch at a time; latest state plus bounded fresh edges, never an unbounded queue.</summary>
internal sealed class PollPublicationBuffer
{
    private readonly object gate = new();
    private readonly Dictionary<string, long> fresh = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> delivered = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Target, long Revision)> aliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> aliasConflicts = new(StringComparer.Ordinal);
    private PollSnapshot? latest;
    private bool pending;
    private bool queued;
    public bool Add(PollSnapshot received, PollSnapshot current)
    {
        lock (gate)
        {
            var newest = current.Revision > received.Revision ? current : received;
            if (latest is null || newest.Revision >= latest.Revision) latest = newest;
            var present = latest.Statuses.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
            foreach (string key in fresh.Keys.Where(k => !present.Contains(k)).ToArray()) fresh.Remove(key);
            foreach (string key in delivered.Keys.Where(k => !present.Contains(k)).ToArray()) delivered.Remove(key);
            foreach (string key in received.FreshKeys)
                if (present.Contains(key) && received.Revision > delivered.GetValueOrDefault(key, -1))
                    fresh[key] = Math.Max(received.Revision, fresh.GetValueOrDefault(key, -1));
            foreach (string key in aliases.Keys.Where(key => !present.Contains(aliases[key].Target)).ToArray())
            { aliases.Remove(key); aliasConflicts.Remove(key); }
            foreach (var (oldKey, target) in received.Aliases)
                if (present.Contains(target) && received.FreshKeys.Contains(target) &&
                    received.Revision > delivered.GetValueOrDefault(target, -1) &&
                    (!aliases.TryGetValue(oldKey, out var prior) || received.Revision >= prior.Revision))
                {
                    if (aliases.TryGetValue(oldKey, out prior) && prior.Target != target) aliasConflicts.Add(oldKey);
                    else aliases[oldKey] = (target, received.Revision);
                }
            pending = true;
            if (queued) return false;
            queued = true;
            return true;
        }
    }
    public PollSnapshot? Take()
    {
        lock (gate)
        {
            var value = !pending || latest is null ? null : latest with
            {
                FreshKeys = new HashSet<string>(fresh.Keys, StringComparer.Ordinal),
                Aliases = aliases.Where(pair => !aliasConflicts.Contains(pair.Key) && !latest.Statuses.Any(status => status.Key == pair.Key) &&
                        latest.Statuses.Count(status => status.Key == pair.Value.Target && status.Online && !status.PollingStale) == 1)
                    .GroupBy(pair => pair.Value.Target, StringComparer.Ordinal).Where(group => group.Count() == 1)
                    .Select(group => group.Single()).ToDictionary(pair => pair.Key, pair => pair.Value.Target, StringComparer.Ordinal)
            };
            if (value is not null)
                foreach (string key in value.FreshKeys) delivered[key] = value.Revision;
            pending = false; fresh.Clear(); aliases.Clear(); aliasConflicts.Clear(); queued = false;
            return value;
        }
    }
}
