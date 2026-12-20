using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Razer;

namespace HaloBattery.Core.Scheduling;

public sealed partial class PollingCoordinator
{
    private sealed record ChargeProbe(BlacksharkChargeReader Reader, bool Charging)
    {
        public bool Needed(Slot slot) =>
            slot.ChargeReaders?.GetValueOrDefault(Reader.Key) == Reader &&
            slot.Statuses.Any(s => s.Key == Reader.Key && LiveCharge(s) && s.Charging != Charging);
    }

    // Only reconcile against a completed, admitted full poll. Listeners are
    // owned by the slot, so a late report cannot follow a replaced path/key.
    private void SyncChargeReadersLocked(Slot slot, RazerProvider? owner = null)
    {
        if (slot.ChargeReaders is { } readers)
        {
            foreach (var reader in readers.Values.ToArray())
            {
                if (owner is not null && reader.Running &&
                    owner.ChargePaths.TryGetValue(reader.Key, out var current) &&
                    current.AsSpan().SequenceEqual(reader.Path)) continue;
                readers.Remove(reader.Key);
                _ = reader.StopAsync();
            }
        }
        if (owner is null) return;
        foreach (var (key, path) in owner.ChargePaths)
        {
            if (!slot.Statuses.Any(s => s.Key == key && LiveCharge(s))) continue;
            var live = slot.ChargeReaders ??= new(StringComparer.Ordinal);
            if (live.ContainsKey(key)) continue;
            var reader = live[key] = new BlacksharkChargeReader(key, path, owner);
            reader.Start((charging, token) =>
            {
                lock (_gate)
                {
                    if (_disposed || _suspended || !slot.Enabled || token.IsCancellationRequested ||
                        slot.LastSample is null || slot.Failures != 0) return Task.CompletedTask;
                    var probe = new ChargeProbe(reader, charging);
                    if (!probe.Needed(slot)) return Task.CompletedTask;
                    // Serialize confirmations per receiver. Recheck after every
                    // lease handoff: a regular read may already have seen it.
                    return ProbeAsync(slot, null, slot.InterfaceGeneration, _epoch, slot.AdmissionVersion,
                        slot.Statuses, token, probe);
                }
            });
        }
    }

    private PollSnapshot? ConfirmChargeLocked(Slot slot, ChargeProbe probe, DeviceStatus[]? values)
    {
        if (!probe.Needed(slot) || values is not [var sample] || sample.Key != probe.Reader.Key ||
            !LiveCharge(sample) || sample.Charging != probe.Charging) return null;
        var rows = (DeviceStatus[])slot.Statuses.Clone();
        if (!ApplyCharge(rows, sample)) return null;
        // A missed confirmation never invalidates another Razer device or
        // changes its due time. Only the exact confirmed key becomes fresh.
        return CompleteLocked(slot, rows, slot.Aliases, null, new HashSet<string>(StringComparer.Ordinal)
            { sample.Key }, partialRead: true);
    }
}
