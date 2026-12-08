using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardReceiversAdapters
{
    private static async Task<Scenario> RunAtkRateScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("atk_keyboard"); f.Clock.Now = 100;
        using var activity = new KeyboardActivityGate(f.Clock.Monotonic, new Listener()); int wakes = 0; activity.Wake += () => wakes++;
        var provider = new AtkKeyboardProvider(f, f.Clock, activity, f.Clock.Monotonic, observationHooks: new(f.Found));
        var receiver = AtkEntry(); var keys = AtkEntry(page: 1, usage: 6, path: "atk-keys"); var cable = AtkEntry(0x5055, "ATK V75X", path: "atk-cable");
        f.Entries = [receiver, keys]; var snapshots = new List<Snapshot>();
        async Task Poll(bool oracle = false)
        {
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync(); Assert.Equal(f.Opens - f.FailedOpens, f.Closes);
            snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), oracle));
        }
        void TypeKey() => activity.Observe(1, "atk-keys"u8.ToArray());
        // Source setUp does this poll before every test so the real activity
        // gate has its keyboard path before input. First pause transition logs
        // real time and is exporter-rejected, but all Found helpers survive.
        await Poll();
        switch (test)
        {
            case "test_success_hold_expires_without_losing_typing_activity":
                TypeKey(); await Poll(); wakes = 0; f.Level = 58;
                foreach (int elapsed in new[] { 100, 200, 299 }) { f.Clock.Now = 100 + elapsed; TypeKey(); await Poll(true); }
                Assert.True(activity.Active()); Assert.Equal(0, wakes); Assert.Equal(1, f.Writes);
                f.Clock.Now = 400; TypeKey(); Assert.Equal(1, wakes); await Poll(); Assert.Equal(2, f.Writes); break;
            case "test_failed_attempt_throttles_both_input_wakes_and_requests":
                f.Error = "write"; TypeKey(); await Poll(); wakes = 0; f.Error = null;
                foreach (int elapsed in new[] { 1, 15, 29 }) { f.Clock.Now = 100 + elapsed; TypeKey(); await Poll(true); }
                Assert.Equal(0, wakes); Assert.Equal(1, f.Writes); f.Clock.Now = 130; TypeKey(); Assert.Equal(1, wakes); await Poll(); Assert.Equal(2, f.Writes); break;
            case "test_transport_switch_discards_receiver_success_and_failure_timers":
                foreach (bool failed in new[] { false, true })
                {
                    f.Entries = []; await Poll(true); f.Entries = [receiver, keys]; await Poll(!failed);
                    f.Error = failed ? "write" : null; f.Charge = 1; TypeKey(); await Poll(); int before = f.Writes;
                    f.Error = null; f.Level = 91; f.Charge = 1; f.Entries = [receiver, keys, cable]; await Poll(); Assert.Equal(before + 1, f.Writes);
                    f.Entries = [receiver, keys]; await Poll(); f.Level = 90; f.Charge = 0; TypeKey(); await Poll(); Assert.Equal(before + 2, f.Writes);
                }
                break;
            case "test_disconnect_reconnect_discards_fresh_reading_and_waits_for_input":
                TypeKey(); await Poll(); wakes = 0; f.Entries = []; await Poll(true); f.Entries = [receiver, keys]; await Poll(); Assert.Equal(1, f.Writes);
                f.Level = 40; TypeKey(); Assert.Equal(1, wakes); await Poll(); Assert.Equal(2, f.Writes); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return new(snapshots, f.Helpers.ToArray());
    }
}
