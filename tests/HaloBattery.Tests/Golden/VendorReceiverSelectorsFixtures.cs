using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class VendorReceiverSelectorsAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        if (module == "inphic") return await RunInphicScenarioAsync(sourceTest);
        if (module == "rapoo") return await RunRapooScenarioAsync(sourceTest);
        string test = sourceTest.Split('.').Last(); var f = new Fixture(module); var snapshots = new List<Snapshot>();
        IDeviceProvider provider = module == "dareu" ? new DareuProvider(f, f.Clock, f) : new IRocksProvider(f, f.Clock, f);
        async Task Poll()
        {
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync(); Assert.Equal(f.Opens, f.Closes); snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), true));
        }
        if (module == "dareu")
        {
            f.Entries = DareuEntries();
            void Replies(params byte[][] frames) => f.Queues["col4"] = new(frames);
            switch (test)
            {
                case "test_real_reply_reads_90_percent": Replies(DareuReply(level: 90)); await Poll(); break;
                case "test_charging_flag": Replies(DareuReply(level: 55, charging: 1)); await Poll(); break;
                case "test_skips_ack_event_and_bad_checksum": Replies(DareuReply(status: 1), DareuReply(command: 10, level: 10), DareuReply(level: 30, badChecksum: true), DareuReply(level: 77)); await Poll(); break;
                case "test_no_valid_reply_no_device": Replies(DareuReply(status: 1), DareuReply(level: 101)); await Poll(); break;
                case "test_other_pid_from_mousepower": f.Entries = DareuEntries(0x1084); Replies(DareuReply(level: 40)); await Poll(); break;
                case "test_asleep_keeps_last_reading_greyed_until_unplugged": Replies(DareuReply(level: 90)); await Poll(); await Poll(); f.Entries = DareuEntries(0x9999); await Poll(); f.Entries = DareuEntries(); await Poll(); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else
        {
            f.Entries = IRocksEntries();
            void OnlinePower() => f.RequestReplies = new() { [1] = new(new[] { CompxReply(3, online: true) }), [2] = new(new[] { CompxReply(level: 55) }) };
            switch (test)
            {
                case "test_the_online_request_comes_first": case "test_the_receiver_is_asked_online_then_read": OnlinePower(); await Poll(); break;
                case "test_an_offline_receiver_reads_no_cached_level": f.RequestReplies = new() { [1] = new(new[] { CompxReply(3) }), [2] = new(new[] { CompxReply(level: 75, flag: 1) }) }; await Poll(); break;
                case "test_an_offline_receiver_keeps_the_last_reading_greyed": OnlinePower(); await Poll();
                    // Original FakeLink replaces replies but does NOT reset its
                    // requests counter: next online request is3, not1. Preserve
                    // the source's actual unanswered read instead of inventing4.
                    f.RequestReplies = new() { [1] = new(new[] { CompxReply(3) }) }; f.Clock.Now += 30; await Poll(); f.Clock.Now += 301; await Poll(); break;
                case "test_the_cable_is_read_without_an_online_check": f.Entries = IRocksEntries(0xc010); f.RequestReplies = new() { [1] = new(new[] { CompxReply(level: 75, flag: 1) }) }; await Poll(); f.RequestReplies.Clear(); f.Requests = 0; provider = new IRocksProvider(f, f.Clock, f); await Poll(); break;
                case "test_missing_collections_are_reported_and_nothing_is_sent": f.Entries = [IRocksEntries()[0]]; await Poll(); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        return snapshots;
    }
}
