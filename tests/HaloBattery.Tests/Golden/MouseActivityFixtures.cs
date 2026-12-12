using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class MouseActivityAdapters
{
    private static Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string test) => module switch
    {
        "atk_nearlink" => RunNearlinkSourceAsync(test), "akko_s9" => RunAkkoSourceAsync(test), "darmoshark" => RunDarmoSourceAsync(test), _ => throw new InvalidDataException(test)
    };
    private static JsonElement[] NearlinkEntries() => new[]
    {
        (0,1,2), (1,0xffb0,1), (1,0xffb1,1), (1,0xffb2,1), (1,0xffb3,1), (1,0xffb4,1), (2,1,6), (2,12,1), (3,1,128)
    }.Select((s,index) => Entry(0x108c, $@"\\?\hid#vid_373b&pid_108c#col{index:00}", s.Item2,s.Item3,s.Item1,vid:0x373b)).ToArray();
    private static async Task<IReadOnlyList<Snapshot>> RunNearlinkSourceAsync(string sourceTest)
    {
        var f = new Fixture("atk_nearlink") { Entries = NearlinkEntries(), Replies = new(new[] { NearlinkReply() }) };
        var p = new AtkNearlinkProvider(f,f.Clock,f.Metadata); var rows = new List<Snapshot>();
        rows.Add(await Poll(f,p)); Assert.Single(f.OpenedPaths); Assert.Equal(1,p.SnapshotState().RequestCode);
        switch (sourceTest.Split('.').Last())
        {
            case "test_a_mouse_that_stops_answering_keeps_its_reading_greyed": case "test_the_diagnostic_says_the_reading_is_kept": f.Clock.Now = 1060; break;
            case "test_the_kept_reading_does_not_expire_while_the_receiver_is_present": f.Clock.Now = 4600; break;
            case "test_an_unplugged_receiver_is_not_kept": f.Entries = []; f.Clock.Now = 1005; break;
            default: throw new InvalidDataException(sourceTest);
        }
        rows.Add(await Poll(f,p));
        if (f.Entries.Length == 0) { Assert.Empty(f.Steps); Assert.Empty(p.SnapshotState().Last); }
        else { Assert.Equal(2,p.SnapshotState().RequestCode); Assert.Single(f.OpenedPaths); }
        return rows;
    }
    private static JsonElement AkkoEntry(int page = 0x008c, int pid = 0x1087, string? path = null) => Entry(pid,path ?? $"akko-{page:x4}",page,1,3,"Akko S9 Ultra_Dongle",0x36eb);
    private static async Task<IReadOnlyList<Snapshot>> RunAkkoSourceAsync(string sourceTest)
    {
        var f = new Fixture("akko_s9") { Entries = [AkkoEntry()] }; var p = new AkkoS9Provider(f,f.Clock); var rows = new List<Snapshot>();
        void Replies(params byte[][] data) => f.Replies = new(data);
        async Task One() => rows.Add(await Poll(f,p));
        switch (sourceTest.Split('.').Last())
        {
            case "test_the_captured_exchange_gives_the_level": Replies(AkkoReply(0x10,1),AkkoReply(0x12,99)); await One(); Assert.Equal(2,f.Steps.Count(s => s.Operation == "write")); break;
            case "test_the_request_is_the_captured_frame": Replies(AkkoReply(0x10,1),AkkoReply(0x12,100)); await One(); break;
            case "test_link_down_keeps_the_last_level_greyed": case "test_link_down_after_the_keep_window_has_no_level":
                Replies(AkkoReply(0x10,1),AkkoReply(0x12,77)); await One();
                f.Clock.Now += sourceTest.EndsWith("test_link_down_keeps_the_last_level_greyed",StringComparison.Ordinal) ? 60 : 301;
                Replies(AkkoReply(0x10,0)); await One(); Assert.Single(f.Steps,s => s.Operation == "write"); break;
            case "test_a_reply_with_no_level_stays_online_without_a_number": Replies(AkkoReply(0x10,1),AkkoReply(0x12,0,1)); await One(); break;
            case "test_the_headset_collection_is_tried_first":
                f.Entries = [AkkoEntry(12,path:"consumer"),AkkoEntry(path:"headset")]; Replies(AkkoReply(0x10,1),AkkoReply(0x12,88)); await One(); Assert.Equal("headset"u8.ToArray(),Assert.Single(f.OpenedPaths)); break;
            case "test_the_consumer_collection_answers_when_the_headset_page_is_silent":
                f.Entries = [AkkoEntry(path:"headset"),AkkoEntry(12,path:"consumer")]; Replies([],[],AkkoReply(0x10,1),AkkoReply(0x12,88)); await One(); Assert.Equal(2,f.OpenedPaths.Count); Assert.Equal(4,f.Steps.Count(s => s.Operation == "write")); Assert.Equal(new[]{.05},f.Clock.Sleeps); break;
            case "test_silence_keeps_the_icon_offline": await One(); Assert.Equal(2,f.Steps.Count(s => s.Operation == "read")); Assert.Equal(new[]{.05},f.Clock.Sleeps); break;
            case "test_the_usb_cable_is_charging_with_the_last_level":
                Replies(AkkoReply(0x10,1),AkkoReply(0x12,99)); await One(); f.Entries = [AkkoEntry(pid:0x0087)]; Replies(); await One(); Assert.Empty(f.Steps); break;
            case "test_the_usb_cable_alone_shows_charging_without_a_number": f.Entries = [AkkoEntry(pid:0x0087)]; await One(); Assert.Empty(f.Steps); break;
            case "test_the_cable_wins_when_the_dongle_is_still_enumerated": f.Entries = [AkkoEntry(),AkkoEntry(pid:0x0087)]; await One(); Assert.Empty(f.Steps); break;
            case "test_an_open_error_does_not_raise": f.OpenError = true; await One(); Assert.Single(f.Steps); Assert.Equal(0,f.Opens); break;
            case "test_a_write_error_does_not_raise": f.WriteError = true; await One(); Assert.Equal(2,f.Steps.Count(s => s.Operation == "write")); Assert.DoesNotContain(f.Steps,s => s.Operation == "read"); Assert.Equal(new[]{.05},f.Clock.Sleeps); break;
            case "test_another_product_is_ignored": f.Entries = [AkkoEntry(pid:0x1088)]; await One(); Assert.Empty(f.Steps); break;
            case "test_a_retry_reads_after_a_junk_reply": Replies(new byte[64],AkkoReply(0x10,1),AkkoReply(0x12,55)); await One(); Assert.Equal(3,f.Steps.Count(s => s.Operation == "write")); Assert.Equal(new[]{.05},f.Clock.Sleeps); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
    private static JsonElement DarmoEntry(int page = 0xff0a, int usage = 1) => Entry(0x0723,"nrf",page,usage,3,"1K NRF Receiver");
    private static async Task<IReadOnlyList<Snapshot>> RunDarmoSourceAsync(string sourceTest)
    {
        var f = new Fixture("darmoshark") { Entries = [DarmoEntry()] }; var p = new DarmosharkProvider(f,f.Clock); var rows = new List<Snapshot>();
        void Replies(params byte[][] data) => f.Replies = new(data);
        async Task One() => rows.Add(await Poll(f,p));
        switch (sourceTest.Split('.').Last())
        {
            case "test_the_receiver_reads_one_icon_without_charging": Replies(DarmoReply()); await One(); break;
            case "test_v2_receiver_reads_byte_eleven": Replies(DarmoReply(42,true)); await One(); break;
            case "test_no_reply_does_not_create_an_icon": await One(); Assert.Equal(4,f.Steps.Count(s => s.Operation == "read")); break;
            case "test_the_captured_430_exchange_reads_63_with_charging_unknown":
                Replies(Convert.FromHexString("1F008101").Concat(new byte[60]).ToArray(),Convert.FromHexString("41008E0100003F00010203").Concat(new byte[53]).ToArray()); await One(); Assert.Equal(2,f.Steps.Count(s => s.Operation == "read")); break;
            case "test_the_state_byte_is_not_read_as_charging":
                foreach (int state in new[] {0,1,2,3}) { Replies(DarmoReply(55,state:state)); await One(); Assert.All(rows[^1].Statuses,s => { Assert.False(s.Charging); Assert.False(s.ChargingKnown); }); } break;
            case "test_wrong_collection_is_not_opened": f.Entries = [DarmoEntry(1,2)]; await One(); Assert.Empty(f.Steps); break;
            default: throw new InvalidDataException(sourceTest);
        }
        Assert.Empty(f.Clock.Sleeps); return rows;
    }
}
