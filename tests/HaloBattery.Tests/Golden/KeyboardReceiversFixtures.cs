using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardReceiversAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private sealed record Scenario(IReadOnlyList<Snapshot> Polls, IReadOnlyList<Helper> Helpers);
    private static async Task<Scenario> RunSourceScenarioAsync(string module, string sourceTest)
    {
        if (module == "atk_keyboard") return await RunAtkScenarioAsync(sourceTest);
        string test = sourceTest.Split('.').Last(); var f = new Fixture(module); var snapshots = new List<Snapshot>(); var helpers = new List<Helper>();
        IDeviceProvider provider = module == "aula_f108" ? new AulaF108Provider(f, f.Clock, f) : new AttackSharkX66Provider(f, f.Clock);
        async Task Poll(bool oracle = true)
        {
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync();
            if (module == "attackshark_x66") f.CaptureX66Pick();
            Assert.Equal(f.Opens - f.FailedOpens, f.Closes); snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), oracle));
        }
        void Alias() => helpers.Add(new("AulaF108Provider.legacy_key_aliases", JsonSerializer.SerializeToElement(new { }), JsonSerializer.SerializeToElement(((AulaF108Provider)provider).LegacyKeyAliases), JsonSerializer.SerializeToElement(Array.Empty<object>())));
        if (module == "aula_f108")
        {
            switch (test)
            {
                case "test_singleton_legacy_alias_is_cached_without_io_and_cleared": f.Entries = [AulaEntry()]; f.AulaLevels["f108"] = 33; await Poll(false); Alias(); f.Entries = []; await Poll(); Alias(); break;
                case "test_silent_sibling_prevents_ambiguous_legacy_alias": f.Entries = [AulaEntry("one"), AulaEntry("two")]; f.AulaLevels["one"] = 10; await Poll(false); Assert.Equal(10, Assert.Single(snapshots[^1].Statuses).Level); Alias(); break;
                case "test_two_receivers_have_independent_keys_even_if_enumeration_reverses": f.Entries = [AulaEntry("one", true), AulaEntry("two", true)]; f.AulaLevels["one"] = 10; f.AulaLevels["two"] = 90; await Poll(false); Assert.Equal(new int?[] { 10, 90 }, snapshots[^1].Statuses.Select(s => s.Level)); var firstKeys = snapshots[^1].Statuses.Select(s => s.Key).ToArray(); Array.Reverse(f.Entries); await Poll(false); Assert.Equal(firstKeys, snapshots[^1].Statuses.Select(s => s.Key)); Alias(); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else
        {
            f.Entries = [X66Entry()];
            switch (test)
            {
                case "test_the_x66_is_read_without_a_charging_claim": f.Replies.Enqueue(X66Reply()); await Poll(); break;
                case "test_a_receiver_that_times_out_gets_one_write": for (int i = 0; i < 8; i++) f.Replies.Enqueue([]); f.Replies.Enqueue(X66Reply()); await Poll(); await Poll(); Assert.Equal(2, f.Writes); break;
                case "test_a_refused_write_is_not_repeated": f.Replies.Enqueue(X66Reply()); f.HiddenNegativeWrite = true; await Poll(); Assert.Equal(1, f.Writes); break;
                case "test_no_reply_keeps_the_last_reading_greyed": f.Replies.Enqueue(X66Reply()); await Poll(); f.Replies.Clear(); f.Clock.Now += 30; await Poll(); f.Clock.Now += 301; await Poll(); break;
                case "test_another_keyboard_on_the_same_dongle_is_not_claimed": f.Entries = [X66Entry("OTHER 2.4G")]; f.Replies.Enqueue(X66Reply()); await Poll(); break;
                case "test_no_dongle_reports_nothing": f.Entries = []; await Poll(); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        return new(snapshots, helpers);
    }
}
