using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Core.Scheduling;

public sealed partial class PollingCoordinator
{
    // Signal only contenders. A burst can coincide with a scheduled poll or two
    // providers using the same receiver. Never take a second lease or wake a full pass.
    private TaskCompletionSource? readerReleased;
    private void ReaderReleasedLocked()
    {
        readerReleased?.TrySetResult();
        readerReleased = null;
    }

    // One coalesced CM batch. Only match the provider's HID filters, never infer a
    // device key from a VID/PID (two identical peripherals may share both).
    public Task RefreshInterfacesAsync(IEnumerable<(ushort Vid, ushort Pid, bool IsHid)> changed,
        CancellationToken cancellationToken = default) =>
        RefreshInterfacesAsync(changed.Select(d => (d.Vid, d.Pid, d.IsHid, Arrived: true)), cancellationToken);

    public Task RefreshInterfacesAsync(IEnumerable<(ushort Vid, ushort Pid, bool IsHid, bool Arrived)> changed,
        CancellationToken cancellationToken = default)
    {
        var devices = changed.Where(d => d.Vid != 0).ToHashSet();
        if (devices.Count == 0) return Task.CompletedTask;
        List<Task> jobs = [];
        lock (_gate)
        {
            if (_disposed || _suspended || cancellationToken.IsCancellationRequested) return Task.CompletedTask;
            foreach (var slot in _slots)
            {
                if (!slot.Enabled) continue;
                HashSet<(ushort Vid, ushort Pid)>? targets = null;
                foreach (var d in devices)
                    if (Matches(slot, d.Vid, d.Pid, d.IsHid))
                        (targets ??= []).Add((d.Vid, d.Pid));
                if (targets is null) continue;
                // Correlate a removal only with a real falling edge on a key
                // already charging in this reader. Never infer one from a VID alone.
                if (devices.Any(d => !d.Arrived && targets.Contains((d.Vid, d.Pid))))
                {
                    // A receiver may not switch to battery until after all three
                    // probes. Cover a late report without scheduling extra reads.
                    slot.RemovalUntil = Now + 30;
                    slot.RemovalCandidates = null;
                    foreach (var row in slot.Statuses)
                        if (LiveCharge(row) && (row.Charging || row.IsLevelPending))
                            (slot.RemovalCandidates ??= new(StringComparer.Ordinal)).Add(row.Key);
                }
                jobs.Add(ProbeAsync(slot, targets, ++slot.InterfaceGeneration,
                    _epoch, slot.AdmissionVersion, slot.Statuses, cancellationToken));
            }
        }
        return Task.WhenAll(jobs);
    }

    // A USB parent can be a disk or a hub from the same vendor. Only an actual
    // HID collection permits wildcard matching. A known USB product may precede
    // its HID children, or have no HID collection at all (e.g. WinUSB).
    private static bool Matches(Slot slot, ushort vid, ushort pid, bool isHid) => slot.Registration.Provider switch
    {
        HidBatteryProvider => isHid && !HidBatteryProvider.VendorOwned.Contains((vid, pid)),
        GenericHidProtocolProvider generic => generic.Definition.Groups.Any(group =>
            group.Bindings.Any(b => b.Vid == vid && (b.AnyPid ? isHid : b.Pid == pid))),
        DjiProvider => vid == DjiProvider.VendorId && pid == DjiProvider.ProductId,
        BarracudaProvider => vid == BarracudaProvider.VendorId && pid == BarracudaProvider.ProductId,
        BarracudaXProvider => vid == BarracudaXProvider.VendorId && pid == BarracudaXProvider.ProductId,
        WLmouseProvider when !isHid => vid == WLmouseProvider.VendorId && WLmouseProvider.IsFeatureCollection(pid, 0xffff, 0),
        RazerProvider when !isHid => vid == RazerProvider.VendorId && RazerProvider.MaybeWireless(pid, ""),
        // ControllerProvider skips HID naming entirely while XInput has no slots.
        ControllerProvider when isHid && vid is 0x3537 or 0x045e => true,
        _ => slot.Interest.Matches(vid, pid, isHid)
    };

    private static bool LiveCharge(DeviceStatus status) => status.Online && !status.Asleep &&
        !status.PollingStale && !status.PollingPaused && status.ChargingKnown;

    private static bool Transition(DeviceStatus[] before, DeviceStatus[] after) =>
        after.Any(current => LiveCharge(current) && before.Any(old =>
            old.Key == current.Key && LiveCharge(old) && old.Charging != current.Charging));

    private async Task ProbeAsync(Slot slot, IReadOnlySet<(ushort Vid, ushort Pid)>? devices, long generation,
        long epoch, long version, DeviceStatus[] before, CancellationToken token, ChargeProbe? charge = null)
    {
        bool Finished() => charge is null ? Transition(before, slot.Statuses) : !charge.Needed(slot);
        // The interface can be announced before the firmware updates its power bit.
        // An unchanged first sample isn't confirmation. Stop on either confirmed edge.
        double start = Now;
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                double due = attempt switch
                {
                    0 => start,
                    1 => start + 1,
                    _ => Math.Max(start + 2.5, Now)
                };
                double wait = due - Now;
                if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait), _time, token).ConfigureAwait(false);
                Task? job = null;
                while (job is null)
                {
                    Task available;
                    lock (_gate)
                    {
                        if (_disposed || _suspended || !slot.Enabled || epoch != _epoch ||
                            version != slot.AdmissionVersion || generation != slot.InterfaceGeneration ||
                            token.IsCancellationRequested || slot.Failures != 0 && Now < slot.Due ||
                            Finished()) return;
                        if (slot.Background is { Accepting: true } && slot.Registration.Provider is IBackgroundDeviceProvider active)
                        {
                            SignalRefresh(active);
                            break;
                        }
                        bool watch = slot.Registration.Provider is IBackgroundDeviceProvider && slot.Failures < 3;
                        if (slot.Operation is null && !ConflictingReaderLocked(slot) && (watch || !AtCapacityLocked()))
                        {
                            job = StartLocked(slot, watch, token, devices, charge);
                            break;
                        }
                        available = (readerReleased ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                    }
                    // Bound contention as well as native calls. A stuck reader must
                    // not leave queued work behind after the short probe window.
                    double remaining = due + 0.5 - Now;
                    if (remaining <= 0) break;
                    try { await available.WaitAsync(TimeSpan.FromSeconds(remaining), _time, token).ConfigureAwait(false); }
                    catch (TimeoutException) { break; }
                }
                if (job is null) continue;
                await job.ConfigureAwait(false);
                lock (_gate)
                {
                    if (Finished() || slot.Failures != 0) return;
                    // Composite hubs may expose non-battery HID controls. A different
                    // battery already cached in the standard slot cannot justify retries.
                    if (devices is not null && slot.Registration.Provider is HidBatteryProvider &&
                        !devices.Any(d => slot.Statuses.Any(s => s.Key == HidBatteryProvider.Key(d.Vid, d.Pid))))
                        return;
                }
                // The sample may have been taken at the beginning of a slow vendor poll.
                // Coalesce a missed intermediate check, but always give the final one
                // its own read, subject to the same lease, cancellation and edge checks.
                if (attempt == 0 && Now - start >= 1) attempt = 1;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    // Some receivers briefly report 100% as the charger disconnects. Publish
    // the falling edge immediately, but do not infer completion from that one
    // sample. Only a fresh reading of the same key can confirm the percentage.
    private void CheckUnpluggedLevels(Slot slot, DeviceStatus[] rows,
        IReadOnlySet<string>? freshKeys)
    {
        if (slot.RemovalCandidates is { } candidates)
        {
            if (Now > slot.RemovalUntil) slot.RemovalCandidates = null;
            else candidates.RemoveWhere(key => !Array.Exists(rows, s => s.Key == key &&
                s.Online && !s.Asleep && !s.PollingStale && !s.PollingPaused));
        }
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (!row.Online || row.Asleep || row.PollingPaused || row.PollingStale) continue;
            if (row.ChargingKnown && (row.Charging || row.Full)) continue;
            DeviceStatus? prior = null;
            foreach (var sample in slot.Statuses)
                if (sample.Key == row.Key) { prior = sample; break; }
            if (prior is null) continue;

            bool fresh = freshKeys is null || freshKeys.Contains(row.Key);
            // A fresh falling edge consumes the removal evidence for this key.
            // Keep it through unknown power reports. Only a new charge or an
            // explicit Full can make an unplugged battery fully charged again.
            bool detached = fresh && row.ChargingKnown && slot.RemovalCandidates?.Remove(row.Key) == true;
            if (prior.AfterUnplug || detached)
                rows[i] = row = row with { AfterUnplug = true };

            if (row.Level != 100 || !row.ChargingKnown || !LiveCharge(prior) ||
                prior.Level is not (>= 0 and < 100)) continue;
            double deadline;
            if (prior.VerifyFullAt is double pending)
            {
                if (fresh && Now >= pending) continue;
                deadline = pending;
            }
            else
            {
                if (!fresh || !prior.Charging || prior.Full) continue;
                deadline = Now + (row.AfterUnplug ? 15 : 5);
            }
            rows[i] = row with { Level = prior.Level, VerifyFullAt = deadline };
        }
    }

    // Existing passive readers send a status, never a request to open another handle.
    // Preserve identity, all independent readings and the time of the last real poll.
    private void OnChargeSignal(Slot slot, DeviceStatus signal)
    {
        if (!LiveCharge(signal) || signal.Level is < 0 or > 100) return;
        PollSnapshot changed;
        lock (_gate)
        {
            if (_disposed || _suspended || !slot.Enabled || slot.Failures != 0 || slot.LastSample is null) return;
            var rows = (DeviceStatus[])slot.Statuses.Clone();
            if (!ApplyCharge(rows, signal)) return;
            CheckUnpluggedLevels(slot, rows, null);
            slot.Statuses = rows;
            if (slot.Operation is not null) slot.SignalDuringRead = signal;
            ScheduleNextLocked(slot);
            _fresh.Clear();
            _fresh.Add(signal.Key);
            _revision++;
            changed = SnapshotLocked();
        }
        Publish(changed);
    }

    private static bool ApplyCharge(DeviceStatus[] rows, DeviceStatus signal)
    {
        int index = Array.FindIndex(rows, row => row.Key == signal.Key && LiveCharge(row));
        if (index < 0 || rows[index].Charging == signal.Charging) return false;
        rows[index] = rows[index] with
        {
            Charging = signal.Charging, Full = signal.Full, Level = signal.Level ?? rows[index].Level,
            VerifyFullAt = null, AfterUnplug = false
        };
        return true;
    }
}
