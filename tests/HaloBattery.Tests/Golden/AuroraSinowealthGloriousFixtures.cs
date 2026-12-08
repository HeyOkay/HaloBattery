using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class AuroraSinowealthAdapters
{
    private static JsonElement GloriousEntry(bool minus = false) => Entry(minus ? 0x2024 : 0x2022, minus ? "ffff0" : "ffa0", minus ? 0xffff : 0xffa0, minus ? 0 : 1, minus ? 2 : 1, minus ? "Model O- Wireless" : "Model O Wireless");
    private static JsonElement WiredGlorious(bool minus = false)
    {
        var e = new Dictionary<string, object?> { ["path"] = EncodedBytes(System.Text.Encoding.UTF8.GetBytes(minus ? "wired-o-minus" : "wired")), ["interface_number"] = 0, ["product_id"] = minus ? 0x2013 : 0x2011, ["product_string"] = minus ? "Model O-" : "Model O" };
        return JsonSerializer.SerializeToElement(e);
    }
    private static async Task<IReadOnlyList<Snapshot>> RunGloriousSourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("glorious") { Entries = [GloriousEntry()], Caps = new(0,0,65) }; var p = new GloriousProvider(f, f.Clock, f.Metadata); var rows = new List<Snapshot>();
        void Replies(params byte[][] data) => f.Replies = new(data.Select(b => Packet(b)));
        async Task One() => rows.Add(await Poll(f, p));
        async Task Ask()
        {
            f.ResetTrace(); var result = await p.AskAsync("fake"u8.ToArray(), 65); Assert.Equal(f.Opens, f.Closes);
            rows.Add(new(f.Steps.ToArray(), JsonSerializer.SerializeToElement(new Dictionary<string, object?> { ["return"] = result is { } value ? Tuple(value.Level, value.Charging) : null }), EnumerationSnapshot(f)));
            Assert.All(f.Clock.Sleeps, delay => Assert.Equal(.1, delay));
        }
        if (sourceTest.StartsWith("test_glorious_reply_validation.ExchangeValidationTest.", StringComparison.Ordinal))
        {
            f.Entries = [Entry(0x2022,"fake",0xffa0,1,1)];
            switch (test)
            {
                case "test_echo_retries_until_a_real_answer": Replies(AuroraQuery, GloriousReply(100,1)); await Ask(); Assert.Equal(2, f.Steps.Count(s => s.Operation == "feature")); break;
                case "test_zero_is_accepted_on_first_confirmed_response": Replies(GloriousReply(0), GloriousReply(100,1)); await Ask(); Assert.Single(f.Steps, s => s.Operation == "feature"); break;
                case "test_waking_reply_is_retried": Replies(GloriousReply(0,status:0xa2), GloriousReply(100,1)); await Ask(); Assert.Equal(2, f.Steps.Count(s => s.Operation == "feature")); break;
                case "test_device_disappears_mid_read": f.Fail = "get"; await Ask(); break;
                case "test_short_or_refused_write_never_reads_cached_answer":
                    foreach (int sent in new[] { -1,0,12,64 }) { f.SentOverride = Json(sent.ToString(System.Globalization.CultureInfo.InvariantCulture)); Replies(GloriousReply(100,1)); await Ask(); Assert.DoesNotContain(f.Steps, s => s.Operation == "get-feature"); Assert.Single(f.Replies); } break;
                default: throw new InvalidDataException(sourceTest);
            }
            return rows;
        }
        var foreign = Convert.FromHexString("00A1000208020001FF").Concat(new byte[56]).ToArray();
        switch (test)
        {
            case "test_the_model_o_is_read_and_the_query_is_the_documented_one": Replies(GloriousReply()); await One(); break;
            case "test_a_foreign_reply_is_a_busy_channel_not_a_sleeping_mouse": Replies(foreign); await One(); Assert.Single(p.SnapshotState().Busy); break;
            case "test_a_refused_write_marks_the_reading_stale_and_names_the_holder": f.Fail = "send"; await One(); Assert.Single(p.SnapshotState().Refused); break;
            case "test_an_asleep_or_waking_reply_is_not_a_competing_writer":
                foreach (int status in new[] { 0xa2,0xa4 }) { p = new(f,f.Clock,f.Metadata); Replies(GloriousReply(80,status:status)); await One(); Assert.Empty(p.SnapshotState().Busy); } break;
            case "test_a_refused_collection_still_tries_the_next_one":
                f.Entries = [Entry(0x2022,"first",0xffa0,1,1,"Model O Wireless"), Entry(0x2022,"second",0xffff,1,1,"Model O Wireless")];
                f.RefusePath = "first"; f.FreshRepliesPerOpen = true; Replies(GloriousReply()); await One(); Assert.Equal(2,f.OpenedPaths.Count); break;
            case "test_a_refused_device_does_not_hide_the_next_one":
                f.Entries = [GloriousEntry(), GloriousEntry(true)]; f.RefusePath = "ffa0"; f.FreshRepliesPerOpen = true; Replies(GloriousReply()); await One(); Assert.Equal(2,f.OpenedPaths.Count); break;
            case "test_a_busy_first_device_does_not_excuse_the_second": f.Entries = [GloriousEntry(),GloriousEntry(true)]; Replies(foreign); await One(); Assert.Single(p.SnapshotState().Busy); break;
            case "test_silence_is_reported_as_silence": await One(); break;
            case "test_charging_is_reported": Replies(GloriousReply(charging:1)); await One(); break;
            case "test_a_plugged_cable_counts_as_charging": f.Entries = [GloriousEntry(), WiredGlorious()]; Replies(GloriousReply()); await One(); break;
            case "test_the_cable_alone_keeps_the_last_level_and_says_charging":
                Replies(GloriousReply()); await One(); f.Entries = [GloriousEntry(),WiredGlorious()]; await One(); break;
            case "test_the_cable_with_no_history_is_charging_without_a_level": f.Entries = [GloriousEntry(),WiredGlorious()]; await One(); break;
            case "test_no_answer_keeps_the_last_reading_greyed":
                Replies(GloriousReply()); await One(); Replies(GloriousReply(status:0xa4)); f.Clock.Now += 30; await One(); f.Clock.Now += 301; await One(); break;
            case "test_no_receiver_reports_nothing": f.Entries = []; await One(); break;
            case "test_the_model_o_minus_is_read_with_its_own_key": f.Entries = [GloriousEntry(true)]; Replies(GloriousReply()); await One(); break;
            case "test_the_model_o_minus_cable_counts_as_charging": f.Entries = [GloriousEntry(true),WiredGlorious(true)]; Replies(GloriousReply()); await One(); break;
            case "test_two_glorious_mice_keep_separate_icons": f.Entries = [GloriousEntry(),GloriousEntry(true)]; Replies(GloriousReply(), GloriousReply(charging:1)); await One(); break;
            default: throw new InvalidDataException(sourceTest);
        }
        Assert.All(f.Clock.Sleeps, delay => Assert.Equal(.1, delay)); return rows;
    }
}
