using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Scheduling;

namespace HaloBattery.Tests;

/// <summary>halo_battery.pyw merge_bluetooth: the presentation merge reports each hidden
/// standard-HID copy and each Phone Link fallback once per key, through the coordinator's
/// log sink, and again only after the situation stopped and came back.</summary>
public sealed class CoordinatorMergeLogTests
{
    private const string Headset = "Arctis Nova 7";
    private const string Phone = "Kasparas's S26 Ultra";

    private sealed class Provider(string name, Func<DeviceStatus[]> poll) : IDeviceProvider
    {
        public string Name => name;
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DeviceStatus>>(poll());
    }

    [Fact]
    public async Task StandardHidCopyIsLoggedOncePerKeyAcrossRebuiltMerges()
    {
        int level = 50;
        bool vendorPresent = true;
        var lines = new List<string>();
        // A new level every poll replaces the slot arrays, so every poll rebuilds the merge.
        var vendor = new Provider("steelseries", () => vendorPresent
            ? [new DeviceStatus("steelseries:1", Headset, level, false, true, "steelseries")] : []);
        var hid = new Provider("hid_battery", () => [new DeviceStatus("hid_battery:1", Headset, level, false, true, "hid_battery")]);
        using var scheduler = new PollingCoordinator([new(vendor), new(hid)], log: lines.Add);

        for (int poll = 0; poll < 3; poll++, level++)
        {
            var snapshot = await scheduler.PollOnceAsync(force: true);
            Assert.Equal(["steelseries:1"], snapshot.Statuses.Select(status => status.Key));
            _ = scheduler.Snapshot;
        }
        Assert.Equal([$"[HID] {Headset} is read by its own driver, the standard-HID copy is not shown"], lines);

        vendorPresent = false;   // the fallback is shown again, so the key is forgotten ...
        Assert.Equal(["hid_battery:1"], (await scheduler.PollOnceAsync(force: true)).Statuses.Select(status => status.Key));
        vendorPresent = true;    // ... and reported once more when it is hidden again
        level++;
        await scheduler.PollOnceAsync(force: true);
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public async Task PhoneLinkFallbacksAreLoggedOncePerKey()
    {
        int level = 60;
        int? phoneLinkLevel = 43;
        var lines = new List<string>();
        var phoneLink = new Provider("phone_link", () =>
            [new DeviceStatus("phone_link:1", Phone, phoneLinkLevel, false, false, "phone_link", Kind: "phone")]);
        var bluetooth = new Provider("bluetooth", () => [new DeviceStatus("bt:A8D162906B27", Phone, level, false, true, "bluetooth", Kind: "phone")]);
        using var scheduler = new PollingCoordinator([new(phoneLink), new(bluetooth)], log: lines.Add);

        for (int poll = 0; poll < 3; poll++, level++)
            Assert.Equal(["phone_link:1"], (await scheduler.PollOnceAsync(force: true)).Statuses.Select(status => status.Key));
        Assert.Equal([$"[Phone Link] {Phone} is still connected over Bluetooth, Phone Link's last reported level is shown and the Bluetooth copy is not"], lines);

        // Same key, now without a level: still once per key (the set is persistent), as in Python.
        phoneLinkLevel = null;
        Assert.Equal(["bt:A8D162906B27"], (await scheduler.PollOnceAsync(force: true)).Statuses.Select(status => status.Key));
        Assert.Single(lines);
    }

    [Fact]
    public async Task UnreadablePhoneLinkFallbackIsLoggedOnce()
    {
        int level = 60;
        var lines = new List<string>();
        var phoneLink = new Provider("phone_link", () =>
            [new DeviceStatus("phone_link:1", Phone, null, false, false, "phone_link", Kind: "phone")]);
        var bluetooth = new Provider("bluetooth", () => [new DeviceStatus("bt:A8D162906B27", Phone, level, false, true, "bluetooth", Kind: "phone")]);
        using var scheduler = new PollingCoordinator([new(phoneLink), new(bluetooth)], log: lines.Add);
        for (int poll = 0; poll < 3; poll++, level++)
            await scheduler.PollOnceAsync(force: true);
        Assert.Equal([$"[Phone Link] {Phone} cannot be read, its Bluetooth reading is shown instead (approximate)"], lines);
    }

    [Fact]
    public async Task AThrowingLogSinkDoesNotCostTheSnapshot()
    {
        var vendor = new Provider("steelseries", () => [new DeviceStatus("steelseries:1", Headset, 50, false, true, "steelseries")]);
        var hid = new Provider("hid_battery", () => [new DeviceStatus("hid_battery:1", Headset, 50, false, true, "hid_battery")]);
        using var scheduler = new PollingCoordinator([new(vendor), new(hid)], log: _ => throw new IOException("log file locked"));
        Assert.Equal(["steelseries:1"], (await scheduler.PollOnceAsync(force: true)).Statuses.Select(status => status.Key));
    }
}
