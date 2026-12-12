using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class ControllerStreamsAdapters
{
    private static async Task<IReadOnlyList<Snapshot>> RunShieldSourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("shield") { Entries = [ShieldInfo()] }; var results = new List<Snapshot>();
        void Device(JsonElement entry, Pad? pad = null) => f.Devices[PathHex(entry)] = new() { Pad = pad ?? new() };
        Device(f.Entries[0]);
        var provider = new ShieldProvider(f, f.Clock, monotonicSeconds: f.Clock.Monotonic);
        switch (test)
        {
            case "test_does_not_touch_unrelated_nvidia_devices": f.Entries = [Entry(123, "other"u8.ToArray())]; results.Add(await Poll(f, provider)); break;
            case "test_timeout_closes_handle_and_returns_no_reading": f.Clock.MonotonicValues = new(new[] { 0d, 2d }); results.Add(await Poll(f, provider)); Assert.Empty(f.Clock.MonotonicValues); break;
            case "test_disconnect_does_not_return_stale_percentage":
                // The first complete real-clock source poll is rejected by the
                // exporter; execute it to establish the exact source sequence.
                results.Add(await Poll(f, provider, false)); Device(f.Entries[0], new() { Fail = true }); results.Add(await Poll(f, provider)); break;
            case "test_charger_failure_preserves_valid_battery_reading":
            case "test_missing_charger_reply_preserves_percentage_as_unknown":
                var commands = new List<int>(); int calls = 0;
                Task<byte[]> Query(IHidDevice device, int command, CancellationToken token)
                {
                    token.ThrowIfCancellationRequested(); commands.Add(command); calls++;
                    if (calls == 1) return Task.FromResult(ShieldBattery(test.Contains("failure", StringComparison.Ordinal) ? 73 : 19));
                    if (calls == 2 && test.Contains("failure", StringComparison.Ordinal)) throw new IOException("Timeout");
                    return Task.FromResult(Array.Empty<byte>());
                }
                provider = new(f, f.Clock, monotonicSeconds: f.Clock.Monotonic, queryOverride: Query); results.Add(await Poll(f, provider)); Assert.Equal(new[] { 7, 58, 16 }, commands); Assert.All(f.Steps, step => Assert.Contains(step.Operation, new[] { "open", "close" })); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return results;
    }
    public static async Task ReplayAdditionalShieldSourceAsync(string test)
    {
        var f = new Fixture("shield"); var provider = new ShieldProvider(f, f.Clock, monotonicSeconds: f.Clock.Monotonic);
        void Devices(params (JsonElement Entry, Pad Pad)[] source)
        { f.Entries = source.Select(x => x.Entry).ToArray(); f.Devices = source.ToDictionary(x => PathHex(x.Entry), x => new Puck { Pad = x.Pad }); }
        async Task<Snapshot> Read() { var result = await Poll(f, provider, false); Assert.All(f.Devices.Values, device => Assert.True(device.Closed)); return result; }
        switch (test)
        {
            case "test_queries_only_status_and_identity_and_skips_noise": Devices((ShieldInfo(), new Pad() { Charging = true })); var one = await Read(); Assert.Equal(73, one.Result[0].GetProperty("fields").GetProperty("level").GetInt32()); Assert.Equal(3, f.Steps.Count(s => s.Operation == "write")); Assert.Equal(6, f.Steps.Count(s => s.Operation == "read")); break;
            case "test_two_controllers_have_distinct_keys": Devices((ShieldInfo("one"), new Pad()), (ShieldInfo("two"), new Pad() { Percent = 40, Serial = "controller0002"u8.ToArray() })); var two = await Read(); Assert.Equal(2, two.Result.GetArrayLength()); Assert.NotEqual(two.Result[0].GetProperty("fields").GetProperty("key").GetString(), two.Result[1].GetProperty("fields").GetProperty("key").GetString()); break;
            case "test_usb_battery_and_charging": Devices((ShieldInfo(path: "vid_0955&pid_7214"), new Pad() { Percent = 65, Charging = true })); var usb = (await Read()).Result[0].GetProperty("fields"); Assert.Equal("", usb.GetProperty("via").GetString()); Assert.True(usb.GetProperty("charging").GetBoolean()); break;
            case "test_same_controller_keeps_key_across_usb_and_bluetooth": Devices((ShieldInfo(), new Pad())); var bt = await Read(); Devices((ShieldInfo(path: "vid_0955&pid_7214"), new Pad() { Charging = true })); var cable = await Read(); Assert.Equal(bt.Result[0].GetProperty("fields").GetProperty("key").GetString(), cable.Result[0].GetProperty("fields").GetProperty("key").GetString()); break;
            case "test_duplicate_transports_prefer_usb_in_either_order":
                foreach (bool reverse in new[] { false, true }) { var a = ShieldInfo(); var b = ShieldInfo(path: "vid_0955&pid_7214"); if (reverse) Devices((b, new Pad()), (a, new Pad())); else Devices((a, new Pad()), (b, new Pad())); var dedup = await Read(); Assert.Equal(1, dedup.Result.GetArrayLength()); Assert.Equal("", dedup.Result[0].GetProperty("fields").GetProperty("via").GetString()); }
                break;
            case "test_missing_board_serial_uses_distinct_interface_fallbacks": Devices((ShieldInfo("", "vid_0955&pid_7214#one"), new Pad() { Serial = new byte[14] }), (ShieldInfo("", "vid_0955&pid_7214#two"), new Pad() { Serial = new byte[14] })); var fallback = await Read(); Assert.Equal(2, fallback.Result.GetArrayLength()); Assert.NotEqual(fallback.Result[0].GetProperty("fields").GetProperty("key").GetString(), fallback.Result[1].GetProperty("fields").GetProperty("key").GetString()); break;
            case "test_swapping_usb_pads_at_same_path_does_not_reuse_identity": var entry = ShieldInfo(path: "vid_0955&pid_7214"); Devices((entry, new Pad())); var before = await Read(); Devices((entry, new Pad() { Serial = "controller0002"u8.ToArray() })); var after = await Read(); Assert.NotEqual(before.Result[0].GetProperty("fields").GetProperty("key").GetString(), after.Result[0].GetProperty("fields").GetProperty("key").GetString()); break;
            default: throw new InvalidDataException(test);
        }
    }
}
