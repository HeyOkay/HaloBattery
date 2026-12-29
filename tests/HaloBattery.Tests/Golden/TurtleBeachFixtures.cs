using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class TurtleBeachAdapters
{
    private sealed record Snapshot(IReadOnlyList<HidReplayStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private sealed record Scenario(IReadOnlyList<Snapshot> Polls, IReadOnlyList<CallSnapshot> Calls);
    private static async Task<Scenario> RunSourceScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var fixture = new Fixture(); var polls = new List<Snapshot>();
        TurtleBeachReadOverrides? reads = null; TurtleBeachProvider? provider = null;
        TurtleBeachProvider Provider() => provider ??= new(fixture, fixture.Clock, fixture, reads, n => fixture.Calls.Add(Call("TurtleBeachProvider._read_coap.<locals>.drain", new { n }, null)));
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle = true)
        {
            fixture.Steps.Clear(); int before = fixture.Enumerations;
            var statuses = await Provider().PollAsync(); Assert.Equal(before + 1, fixture.Enumerations); Assert.Equal(fixture.Opens, fixture.Closes);
            polls.Add(new(fixture.Steps.ToArray(), statuses.ToArray(), JsonSerializer.SerializeToElement(new[] { fixture.Entries }), oracle)); return statuses;
        }
        if (test is "test_the_experimental_600x_tunnel_is_tried_when_the_asks_stay_silent" or "test_the_tunnel_is_not_tried_when_the_asks_answer" or "test_only_unknown_models_get_the_second_exchange")
        {
            var called = new List<string>();
            bool answered = test == "test_the_tunnel_is_not_tried_when_the_asks_answer";
            reads = new TurtleBeachReadOverrides
            {
                Sinf = (_, token) => { token.ThrowIfCancellationRequested(); called.Add("sinf"); return Task.FromResult<(int?, string?, bool?)>(answered ? (86, "x", false) : (null, null, null)); },
                Coap = (_, token) => { token.ThrowIfCancellationRequested(); called.Add("coap"); return Task.FromResult<(int?, string?, bool?)>(test == "test_the_experimental_600x_tunnel_is_tried_when_the_asks_stay_silent" ? (60, "600X", null) : (1, "y", false)); }
            };
            ushort pid = test == "test_the_experimental_600x_tunnel_is_tried_when_the_asks_stay_silent" ? (ushort)0x2232 : answered ? (ushort)0x225e : (ushort)0x229b;
            byte[] path = [(byte)'x']; var actual = await Provider().ReadStatusAsync(path, pid);
            fixture.Calls.Add(Call("TurtleBeachProvider._read_status", new { path = EncodedBytes(path), pid }, Reading(actual)));
            Assert.Equal(pid == 0x2232 ? new[] { "sinf", "coap" } : new[] { "sinf" }, called); Assert.Empty(fixture.Steps); Assert.Empty(fixture.InputReports);
            return new(polls, fixture.Calls.ToArray());
        }
        if (sourceTest.Contains(".CoapTests.", StringComparison.Ordinal))
        {
            fixture.Entries = Ifaces(0x2251, product: CoapProduct); fixture.Queues[(1, 2)] = CoapFrames();
            switch (test)
            {
                case "test_silent_700_still_enables_the_client_on_each_poll":
                    fixture.Queues.Clear(); await Poll(); await Poll(); Assert.Equal(80, fixture.InputReports.Count); Assert.Equal(4, fixture.ActualWrites.Count); break;
                case "test_a_refused_enable_write_does_not_wait_for_replies":
                    fixture.RefusedLambda = true; var missing = Assert.Single(await Poll()); Assert.Null(missing.Level); Assert.Equal(5, fixture.InputReports.Count); Assert.Equal(CoapEnable(), Assert.Single(fixture.ActualWrites)); break;
                case "test_charging_is_not_reported_for_the_700_even_when_250_moves":
                    fixture.Queues[(1, 2)] = CoapFrames(CoapRecord.Replace("\"250\":\"0\"", "\"250\":\"1\"", StringComparison.Ordinal));
                    var unknown = Assert.Single(await Poll(false)); Assert.Equal(100, unknown.Level); Assert.False(unknown.ChargingKnown); Assert.False(unknown.Charging); break;
                case "test_the_dongle_and_the_cable_are_one_icon":
                    fixture.Entries = Ifaces(0x2251, product: CoapProduct).Concat(Ifaces(0x2253, product: CoapProduct + " headset")).ToArray();
                    var merged = Assert.Single(await Poll(false)); Assert.Equal("turtlebeach:stealth700", merged.Key); Assert.Equal(100, merged.Level); break;
                case "test_the_two_models_keep_their_own_keys":
                    fixture.Entries = Ifaces().Concat(Ifaces(0x2251, product: CoapProduct)).ToArray(); var keys = (await Poll(false)).Select(status => status.Key).Order().ToArray(); Assert.Equal(new[] { "turtlebeach:stealth700", "turtlebeach:stealthpro2" }, keys); break;
                case "test_the_gsi_record_reads_100_from_the_tunnel":
                case "test_the_name_is_the_product_string_not_the_nickname":
                    var read = Assert.Single(await Poll(false)); Assert.Equal(100, read.Level); Assert.Equal(CoapProduct, read.Name); Assert.False(read.ChargingKnown); break;
                case "test_the_record_stops_the_read_loop":
                    await Poll(false); Assert.InRange(fixture.InputReports.Count, 10, 12); break;
                case "test_the_two_asks_are_his_frames_byte_for_byte":
                    await Poll(false); Assert.Equal(new[] { Convert.ToHexString(CoapEnable()), Convert.ToHexString(CoapAsk()) }, fixture.ActualWrites.Select(packet => Convert.ToHexString(packet)).ToArray()); break;
                case "test_the_pc_transmitter_2262_reads_the_same_way":
                    // 86c6c7b8: 10F5:2262 takes the same two CoAP writes as 2251.
                    fixture.Entries = Ifaces(0x2262, product: CoapProduct); await Poll(false);
                    Assert.Equal(new[] { Convert.ToHexString(CoapEnable()), Convert.ToHexString(CoapAsk()) }, fixture.ActualWrites.Select(packet => Convert.ToHexString(packet)).ToArray()); break;
                default: throw new InvalidDataException(sourceTest);
            }
            return new(polls, fixture.Calls.ToArray());
        }
        switch (test)
        {
            case "test_the_kept_level_expires_with_the_sleep_window":
                fixture.Queues[(1, 1)] = SinfDump; fixture.Queues[(1, 2)] = GsiReply; fixture.Clock.Now = 1000;
                Assert.Equal(86, Assert.Single(await Poll()).Level); fixture.Queues.Clear(); fixture.Clock.Now = 1301;
                // #957 review (deliberate difference): the held charging flag expires with the held level, so past the
                // sleep window charging is unknown; Python carried the old flag on. RecordedPollKey projects that one record.
                var expired = Assert.Single(await Poll()); Assert.Null(expired.Level); Assert.True(expired.Online); Assert.False(expired.ChargingKnown); Assert.False(expired.Charging); break;
            case "test_silent_atlas_polls_never_enable_the_coap_client":
                fixture.Entries = Ifaces(0x225e, product: "Atlas Air"); reads = new() { Coap = (_, _) => throw new InvalidOperationException("Silent Atlas must not enable CoAP") };
                for (int i = 0; i < 3; i++) { var atlas = Assert.Single(await Poll()); Assert.Equal("turtlebeach:atlasair", atlas.Key); Assert.Null(atlas.Level); }
                Assert.Equal(3, fixture.Opens); Assert.Equal(93, fixture.InputReports.Count); Assert.Equal(9, fixture.ActualWrites.Count); break;
            case "test_a_device_without_a_vendor_collection_gets_no_write": fixture.Entries = Ifaces(page: 12); await Poll(); Assert.Empty(fixture.ActualWrites); break;
            case "test_xbox_audio_collection_gets_no_open_or_write": fixture.Entries = Ifaces(0x2285, page: 12); await Poll(); Assert.Empty(fixture.ActualWrites); break;
            case "test_an_unknown_product_id_is_not_talked_to": fixture.Entries = Ifaces(0x229c); Assert.Empty(await Poll()); Assert.Empty(fixture.ActualWrites); break;
            case "test_unknown_neighbor_pid_gets_no_open_or_write": fixture.Entries = Ifaces(0x2286); Assert.Empty(await Poll()); Assert.Empty(fixture.ActualWrites); break;
            case "test_stealth_600x_is_not_opened":
                fixture.Entries = [new() { ["product_id"] = 0x2232, ["usage_page"] = 0xff13, ["usage"] = 1, ["path"] = EncodedBytes(System.Text.Encoding.ASCII.GetBytes("held")), ["serial_number"] = "test" }];
                Assert.Empty(await Poll()); Assert.Empty(fixture.ActualWrites); Assert.Empty(fixture.InputReports); Assert.Equal(0, fixture.Opens); break;
            case "test_a_silent_pair_shows_the_headset_without_a_level":
                fixture.Entries = Ifaces().Concat(Ifaces(0x229e, "SN456")).ToArray(); Assert.Null(Assert.Single(await Poll()).Level); Assert.Equal(62, fixture.InputReports.Count); break;
            case "test_a_push_without_the_level_is_not_a_reading":
                fixture.Queues[(1, 1)] = [Push290, Push290]; fixture.Queues[(1, 2)] = [Push290, Push290]; fixture.Queues[(1, 3)] = [Push290, Push290];
                Assert.Null(Assert.Single(await Poll()).Level); Assert.Equal(32, fixture.InputReports.Count); break;
            case "test_the_total_read_budget_caps_a_level_less_channel":
                fixture.Queues[(1, 1)] = SinfDump; Assert.Null(Assert.Single(await Poll()).Level); Assert.Equal(32, fixture.InputReports.Count); break;
            case "test_the_fallback_goes_out_short_after_a_silent_opener":
            case "test_the_session_opener_is_sent_first_then_the_gsi_ask":
            case "test_a_muted_transmitter_shows_the_headset_without_a_level":
                Assert.Null(Assert.Single(await Poll()).Level); Assert.Equal(31, fixture.InputReports.Count); Assert.Equal(new[] { Convert.ToHexString(SinfAsk), Convert.ToHexString(GsiAsk), Convert.ToHexString(FreshAsk()) }, fixture.ActualWrites.Select(packet => Convert.ToHexString(packet)).ToArray()); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return new(polls, fixture.Calls.ToArray());
    }
}
