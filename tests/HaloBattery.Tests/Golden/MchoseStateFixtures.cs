using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class MchoseAdapters
{
    private sealed class SourceClock : IClock
    {
        public double Now = 1000;
        public List<double> Delays = [];
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds); return ValueTask.CompletedTask; }
    }
    private sealed record StateSnapshot(string Callable, JsonElement Inputs, JsonElement Result, bool HasGoldenOracle = true);
    private static IReadOnlyList<StateSnapshot> RunSmoothSourceScenario(string test)
    {
        var clock = new SourceClock(); var transport = new MockHidTransport([]); var provider = new MchoseProvider(transport, clock, () => clock.Now);
        var snapshots = new List<StateSnapshot>();
        foreach (var step in SmoothInputs[test.Split('.').Last()])
        {
            if (step.Reset) { provider = new MchoseProvider(transport, clock, () => clock.Now); continue; }
            clock.Now = step.At;
            var actual = provider.SmoothG7(step.Level, step.Charging);
            snapshots.Add(new("MchoseProvider._smooth_g7", JsonSerializer.SerializeToElement(new { level = step.Level, charging = step.Charging }), JsonSerializer.SerializeToElement(actual)));
        }
        transport.AssertComplete(); return snapshots;
    }
    private static IReadOnlyList<StateSnapshot> RunActivitySourceScenario(string sourceTest)
    {
        double now = 0; using var gate = new KeyboardActivityGate(() => now);
        int wakes = 0; gate.Wake += () => wakes++;
        var snapshots = new List<StateSnapshot>();
        void Save(string method, object inputs, object? result = null, bool oracle = true) => snapshots.Add(new("KeyboardActivity." + method, JsonSerializer.SerializeToElement(inputs), JsonSerializer.SerializeToElement(result), oracle));
        object Raw(object path) => path is byte[] bytes ? EncodedBytes(bytes) : path;
        void Configure(object[] paths, bool oracle = true)
        {
            if (paths.All(path => path is byte[])) gate.Configure(paths.Cast<byte[]>().ToArray()); else gate.Configure(paths.Cast<string>().ToArray());
            Save("configure", new { paths = paths.Select(Raw).ToArray() }, oracle: oracle);
        }
        void Observe(int kind, object path, bool oracle = true)
        {
            if (path is byte[] bytes) gate.Observe(kind, bytes); else gate.Observe(kind, (string)path);
            Save("observe", new { kind, path = Raw(path) }, oracle: oracle);
        }
        bool Active(bool oracle = true) { bool active = gate.Active(); Save("active", new { }, active, oracle); return active; }
        void Hold(double seconds, bool oracle = true) { gate.Hold(seconds); Save("hold", new { seconds = (int)seconds }, oracle: oracle); }
        string test = sourceTest.Split('.').Last();
        switch (test)
        {
            case "test_only_matching_keyboard_input_enables_queries":
                Configure([Encoding.ASCII.GetBytes("ATK-KEYS")]); now = 10;
                foreach (var (kind, path) in new[] { (0, "atk-keys"), (2, "atk-keys"), (1, "other") }) { Observe(kind, path); Assert.False(Active()); }
                Observe(1, "atk-keys"); Assert.True(Active()); Assert.Equal(1, wakes); Observe(1, "atk-keys"); Assert.Equal(1, wakes);
                now = 19.999; Assert.True(Active()); now = 20; Assert.False(Active());
                if (sourceTest.StartsWith("test_device_pr308_atk_activity.", StringComparison.Ordinal))
                { Observe(1, "atk-keys"); Assert.Equal(1, wakes); now = 40; Observe(1, "atk-keys"); Assert.Equal(2, wakes); }
                break;
            case "test_typing_bursts_wake_at_most_once_per_retry_gap":
                Configure(["keys"]); foreach (double time in new[] { 0, 15, 29.9 }) { now = time; Observe(1, "keys"); }
                Assert.Equal(1, wakes); now = 30; Observe(1, "keys"); Assert.Equal(2, wakes); break;
            case "test_hold_suppresses_wakes_until_the_reading_is_due":
                Configure(["keys"]); now = 100; Hold(300); now = 399; Observe(1, "keys"); Assert.True(Active()); Assert.Equal(0, wakes);
                now = 400; Observe(1, "keys"); Assert.Equal(1, wakes); Configure(["other"]); Assert.Null(gate.NextWake); break;
            case "test_device_change_and_clock_reversal_cancel_activity":
                Configure(["keys"]); now = 20; Observe(1, "keys"); now = 10; Assert.False(Active()); Configure([]); Assert.Null(gate.LastActivity); break;
            case "test_hid_and_keyboard_interface_guids_match_the_same_device_instance":
                Configure([@"\\?\hid#vid_320f&pid_5088&mi_00#instance-a#{hid-guid}\kbd"]);
                Observe(1, @"\\?\HID#VID_320F&PID_5088&MI_00#instance-b#{keyboard-guid}"); Assert.False(Active());
                // The two matching calls use real time in Python and are rejected
                // by the exporter. Execute them with this independent clock, but
                // their fixed source ordinals do not add frozen observations.
                Observe(1, @"\\?\HID#VID_320F&PID_5088&MI_00#instance-a#{keyboard-guid}", false); Assert.True(Active(false)); break;
            // These source tests exercise the helper through ATK's existing Python
            // poll. Configure/Hold/Active calls inside that provider boundary are
            // not separate frozen helper calls. Reconstruct only its gate state;
            // no ATK provider implementation or query is added in this task.
            case "test_success_hold_expires_without_losing_typing_activity":
                now = 100; Configure([Encoding.ASCII.GetBytes("atk-keys")], false); Observe(1, Encoding.ASCII.GetBytes("atk-keys")); Hold(300, false); wakes = 0;
                foreach (double elapsed in new[] { 100, 200, 299 }) { now = 100 + elapsed; Observe(1, Encoding.ASCII.GetBytes("atk-keys")); }
                Assert.True(Active()); Assert.Equal(0, wakes); now = 400; Observe(1, Encoding.ASCII.GetBytes("atk-keys")); Assert.Equal(1, wakes); Hold(300, false); break;
            case "test_failed_attempt_throttles_both_input_wakes_and_requests":
                now = 100; Configure([Encoding.ASCII.GetBytes("atk-keys")], false); Observe(1, Encoding.ASCII.GetBytes("atk-keys")); wakes = 0;
                foreach (double elapsed in new[] { 1, 15, 29 }) { now = 100 + elapsed; Observe(1, Encoding.ASCII.GetBytes("atk-keys")); }
                Assert.Equal(0, wakes); now = 130; Observe(1, Encoding.ASCII.GetBytes("atk-keys")); Assert.Equal(1, wakes); Hold(300, false); break;
            case "test_disconnect_reconnect_discards_fresh_reading_and_waits_for_input":
                now = 100; Configure([Encoding.ASCII.GetBytes("atk-keys")], false); Observe(1, Encoding.ASCII.GetBytes("atk-keys")); Hold(300, false); wakes = 0;
                Configure([], false); Configure([Encoding.ASCII.GetBytes("atk-keys")], false); Observe(1, Encoding.ASCII.GetBytes("atk-keys")); Assert.Equal(1, wakes); Hold(300, false); break;
            case "test_transport_switch_discards_receiver_success_and_failure_timers":
                now = 100;
                foreach (bool failed in new[] { false, true })
                {
                    Configure([], false); Configure([Encoding.ASCII.GetBytes("atk-keys")], false); Observe(1, Encoding.ASCII.GetBytes("atk-keys")); if (!failed) Hold(300, false);
                    Configure([], false); Configure([Encoding.ASCII.GetBytes("atk-keys")], false); Observe(1, Encoding.ASCII.GetBytes("atk-keys")); Hold(300, false);
                }
                break;
            default: throw new InvalidDataException("Unknown activity source fixture: " + sourceTest);
        }
        return snapshots;
    }
}
