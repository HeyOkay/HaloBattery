using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class PulsarAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private sealed record Scenario(IReadOnlyList<Snapshot> Polls, IReadOnlyList<CallSnapshot> Calls);
    private static async Task<Scenario> RunSourceScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var fixture = new Fixture(); var polls = new List<Snapshot>(); var calls = new List<CallSnapshot>();
        var provider = new PulsarProvider(fixture, fixture.Clock, new NoMetadata(), monotonic: () => fixture.Clock.Now);
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle)
        {
            fixture.Steps.Clear(); fixture.Enumerations.Clear(); var statuses = await provider.PollAsync(); Assert.Equal(fixture.Opens, fixture.Closes);
            polls.Add(new(fixture.Steps.ToArray(), statuses.ToArray(), JsonSerializer.SerializeToElement(fixture.Enumerations), oracle)); return statuses;
        }
        void Buses(params Bus[] buses) { fixture.Buses.Clear(); fixture.Buses.AddRange(buses); }
        void Aliases() => calls.Add(Call("PulsarProvider.legacy_key_aliases", new { }, provider.LegacyKeyAliases));
        switch (test)
        {
            case "test_the_r1_pro_max_on_its_cable_is_read":
                Buses(new Bus(0x3554, 0xf58c, [Reply(54, 1, 4020)])); var wired = Assert.Single(await Poll(false)); Assert.Equal("pulsar:3554f58a", wired.Key); Assert.Equal(54, wired.Level); Assert.True(wired.Charging); Aliases(); break;
            case "test_the_r1_pro_max_on_its_atk_cable_id_is_read":
                Buses(new Bus(0x373b, 0x1273, [CableReply])); var atk = Assert.Single(await Poll(false)); Assert.Equal("pulsar:3554f58a", atk.Key); Assert.Equal(40, atk.Level); Assert.True(atk.Charging); Aliases(); break;
            case "test_the_cable_and_the_receiver_are_one_icon":
                var dongle = new Bus(0x3554, 0xf58a, [Reply(25, 0, 3658)]); Buses(dongle); Assert.Equal(25, Assert.Single(await Poll(false)).Level);
                foreach (var (vid, pid) in new[] { (0x373b, 0x1273), (0x3554, 0xf58c) })
                {
                    Buses(dongle, new(vid, pid, [CableReply])); var cable = Assert.Single(await Poll(false)); Assert.Equal(40, cable.Level); Assert.True(cable.Charging); Assert.True(cable.Online);
                    Buses(dongle); var kept = Assert.Single(await Poll(false)); Assert.Equal(40, kept.Level); Assert.False(kept.Charging); Assert.False(kept.Online); Assert.Equal("VXE R1 Pro / R1 Pro Max (2.4 GHz)", kept.Name); Aliases(); Assert.Empty(provider.LegacyKeyAliases);
                }
                Buses(new Bus(0x3554, 0xf58a, [Reply(39, 0, 3770)])); Assert.Equal(39, Assert.Single(await Poll(false)).Level);
                Buses(new Bus(0x3554, 0xf58a, [Reply(25, 0, 3658)]), new(0x373b, 0x1273, [CableReply])); var combined = Assert.Single(await Poll(false)); Assert.Equal(40, combined.Level); Assert.True(combined.Charging); break;
            case "test_a_mouse_that_stops_answering_keeps_its_reading_greyed":
            case "test_the_kept_reading_does_not_expire_while_the_receiver_is_present":
            case "test_an_unplugged_receiver_is_not_kept":
            case "test_the_diagnostic_says_the_reading_is_kept":
                bool charging = test == "test_a_mouse_that_stops_answering_keeps_its_reading_greyed";
                var receiver = new Bus(0x3554, 0xf58a, [Reply(64, charging ? 1 : 0, charging ? 4020 : 0)]); Buses(receiver);
                fixture.Clock.Now = 1000; var fresh = Assert.Single(await Poll(true)); Assert.Equal(64, fresh.Level); Assert.True(fresh.Online); Assert.False(fresh.WakeOnInput);
                fixture.Clock.Now = test == "test_the_kept_reading_does_not_expire_while_the_receiver_is_present" ? 4600 : test == "test_an_unplugged_receiver_is_not_kept" ? 1005 : 1060;
                if (test == "test_an_unplugged_receiver_is_not_kept") { receiver.Collections.Clear(); Assert.Empty(await Poll(true)); }
                else
                {
                    var idle = Assert.Single(await Poll(true)); Assert.Equal(64, idle.Level); Assert.False(idle.Online); Assert.Equal(charging, idle.Charging); Assert.True(idle.WakeOnInput);
                    if (test == "test_the_diagnostic_says_the_reading_is_kept") Assert.Contains(provider.Diagnostics, line => line.Contains("greyed", StringComparison.Ordinal));
                }
                break;
            default: throw new InvalidDataException(sourceTest);
        }
        return new(polls, calls);
    }
}
