using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class OutputInputAdapters
{
    internal sealed record Snapshot(IReadOnlyList<HidReplayStep> Steps, JsonElement Entries, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations);

    /// <summary>Names and constants below reconstruct the original Python tests, never golden outputs or transport.</summary>
    internal static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string name, string test)
    {
        var fixture = new Fixture(name);
        var provider = new GenericHidProtocolProvider(name, fixture, fixture.Clock, fixture);
        var snapshots = new List<Snapshot>();
        async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            fixture.Steps.Clear(); fixture.Enumerations = 0;
            var result = await provider.PollAsync();
            Assert.Equal(1, fixture.Enumerations);
            Assert.Equal(fixture.Opens - fixture.FailedOpens, fixture.Closes);
            // The exporter also observes nested fixture helpers returning device lists,
            // not just hidlist.enumerate. Preserve those independently reconstructed
            // returns in call order, deduplicating exactly as Recorder.trace does.
            var enumerationContext = fixture.EnumerationPrefix.Concat([fixture.Entries])
                .Where(entries => entries.Length != 0).Select(entries => JsonSerializer.SerializeToElement(entries))
                .DistinctBy(Canonical).ToArray();
            snapshots.Add(new(fixture.Steps.ToArray(), JsonSerializer.SerializeToElement(fixture.Entries), result,
                JsonSerializer.SerializeToElement(enumerationContext)));
            return result;
        }
        void Set(params Dictionary<string, object?>[] entries) => fixture.Entries = entries;
        void NeverOpened(IReadOnlyList<DeviceStatus> statuses) { Assert.Empty(statuses); Assert.Empty(fixture.Steps); }
        Puck Alien()
        {
            Set(AlienEntry());
            return fixture.Add(["kb-vendor"], AlienState(), AlienReply());
        }
        Puck G325(byte charging = 0, byte raw = 90)
        {
            Set(G325Entry());
            return fixture.Add(["ffa0"], G325Ack(), G325Reply(90, charging, raw));
        }

        switch (name, test)
        {
            // tests/test_alienware.py: one persistent FakeDevice and provider per test.
            case ("alienware", "test_unrelated_or_incomplete_collections_are_never_opened"):
                var changes = new Dictionary<string, object?>[]
                {
                    new() { ["usage_page"] = 1, ["usage"] = 6 }, new() { ["usage_page"] = 12, ["usage"] = 1 },
                    new() { ["usage"] = 2 }, new() { ["usage"] = null }, new() { ["interface_number"] = 2 },
                    new() { ["interface_number"] = null }, new() { ["vendor_id"] = 0x1234 }, new() { ["product_id"] = 0x1234 }
                };
                foreach (var change in changes)
                {
                    var entry = AlienEntry(); foreach (var (key, value) in change) entry[key] = value;
                    Set(entry); NeverOpened(await Poll());
                }
                break;
            case ("alienware", "test_the_level_is_read_from_the_vendor_collection"):
                Alien(); Reading(await Poll(), "alienware:211d", 37); break;
            case ("alienware", "test_a_charging_reply_shows_charging"):
                Set(AlienEntry()); fixture.Add(["kb-vendor"], AlienReply(19, 4)); Reading(await Poll(), "alienware:211d", 19, true); break;
            case ("alienware", "test_captured_collection_is_found_after_unrelated_collections"):
                Alien(); var keyboard = AlienEntry("keyboard"); keyboard["usage_page"] = 1; keyboard["usage"] = 6;
                var wrong = AlienEntry("wrong-vendor-usage"); wrong["usage"] = 2;
                Set(keyboard, wrong, AlienEntry()); Reading(await Poll(), "alienware:211d", 37); break;
            case ("alienware", "test_missing_captured_collection_does_not_fall_back_after_previous_success"):
                Alien(); Reading(await Poll(), "alienware:211d", 37); fixture.Entries[0]["usage"] = 2; NeverOpened(await Poll()); break;
            case ("alienware", "test_silence_keeps_the_last_level_greyed_out"):
                var alien = Alien(); Reading(await Poll(), "alienware:211d", 37); alien.Responses.Clear(); fixture.Clock.Now += 30;
                Reading(await Poll(), "alienware:211d", 37, online: false); fixture.Clock.Now += 301;
                Reading(await Poll(), "alienware:211d", null, online: false); break;
            case ("alienware", "test_a_refused_feature_write_is_not_a_reading"):
                Alien().WriteResult = -1; Reading(await Poll(), "alienware:211d", null, online: false); break;
            case ("alienware", "test_every_opened_device_is_closed"):
                var lifecycle = Alien(); Reading(await Poll(), "alienware:211d", 37);
                lifecycle.WriteResult = -1; Reading(await Poll(), "alienware:211d", 37, online: false);
                lifecycle.WriteResult = null; lifecycle.Responses.Clear(); Reading(await Poll(), "alienware:211d", 37, online: false); break;
            case ("alienware", "test_no_receiver_reports_nothing"):
                Set(); NeverOpened(await Poll()); break;

            // tests/test_astro.py creates a fresh provider in each self.poll call.
            // No state crosses loop iterations, so one provider is equivalent here.
            case ("astro", "test_exact_usage_pair_receives_only_the_sourced_battery_frame"):
                Set(AstroEntry("consumer", 12, 1), AstroEntry("control", 0xff32, 0x74, iface: 12));
                fixture.Add(["control"], AstroReply()).Repeat = AstroReply(); Reading(await Poll(), "astro:0b1c", 73, true); break;
            case ("astro", "test_missing_control_pair_never_opens_or_writes_another_collection"):
                foreach (var (page, usage) in new (int?, int?)[] { (0xff32, 1), (0xff32, null), (0xff00, 0x74), (12, 1), (null, null) })
                { Set(AstroEntry("other", page, usage)); NeverOpened(await Poll()); }
                break;
            case ("astro", "test_unknown_product_never_uses_the_matching_vendor_collection"):
                Set(AstroEntry("other-model", 0xff32, 0x74, pid: 0xffff)); NeverOpened(await Poll()); break;
            case ("astro", "test_disappearing_control_does_not_fall_back_to_another_path"):
                Set(AstroEntry("control", 0xff32, 0x74), AstroEntry("other", 12, 1));
                fixture.Add(["control"]).OpenError = true; Assert.Empty(await Poll()); Assert.Equal(1, fixture.Opens); break;
            case ("astro", "test_truncated_garbage_and_out_of_range_replies_do_not_show_a_level"):
                foreach (var reply in new byte[][] { [], [2], [2, 12, 6, 0, 6], [2, 12, 6, 0, 6, 0, 101, 101, 0], Enumerable.Repeat((byte)255, 64).ToArray() })
                { Set(AstroEntry("control", 0xff32, 0x74)); fixture.Add(["control"]).Repeat = reply; Assert.Empty(await Poll()); }
                break;

            // tests/test_device_372_attackshark_r5.py shares FakeDev's queue between endpoints.
            case ("attackshark_r5", "test_only_the_r5_pid_is_opened"):
                var mouse = R5Entry(); mouse["product_id"] = 0x46; mouse["usage_page"] = 1; mouse["usage"] = 2;
                var consumer = R5Entry(); consumer["product_id"] = 0x46; consumer["usage_page"] = 12; consumer["usage"] = 1;
                Set(mouse, consumer); NeverOpened(await Poll()); break;
            case ("attackshark_r5", "test_level_and_charging"):
                Set(R5Entry()); fixture.Add(["r5"], R5Reply(73, 1)); Reading(await Poll(), "attackshark:0047", 73, true); break;
            case ("attackshark_r5", "test_the_other_reply_layout_is_accepted"):
                Set(R5Entry()); fixture.Add(["r5"], Pad([0xa1, 0, 0, 2, 0, 0x83, 66, 0], 65)); Reading(await Poll(), "attackshark:0047", 66); break;
            case ("attackshark_r5", "test_the_second_collection_is_tried"):
                var first = R5Entry("first"); var second = R5Entry("second"); second["usage_page"] = 0xffff;
                Set(first, second); fixture.Add(["first", "second"], [], [], R5Reply(55)); Reading(await Poll(), "attackshark:0047", 55);
                Assert.Equal(3, fixture.Steps.Count(step => step.Operation == HidReplayOperation.SendFeatureReport)); break;
            case ("attackshark_r5", "test_the_root_ffff0000_collection_is_included"):
                var root = R5Entry("root"); root["usage_page"] = 0xffff; root["usage"] = 0; root["interface_number"] = 2;
                Set(root); fixture.Add(["root"], R5Reply(64, 1)); Reading(await Poll(), "attackshark:0047", 64, true); break;
            case ("attackshark_r5", "test_invalid_full_report_cannot_publish_a_live_zero"):
                Set(R5Entry()); var invalid = Pad([0, 0xa1, 0, 2, 2, 0, 0x83, 0, 255], 65);
                fixture.Add(["r5"], invalid, invalid); Assert.Empty(await Poll()); Assert.Equal(2, fixture.FeatureReads); break;
            case ("attackshark_r5", "test_no_reply_shows_nothing"):
                Set(R5Entry()); fixture.Add(["r5"]); Assert.Empty(await Poll()); Assert.Equal(2, fixture.FeatureReads); break;

            // tests/test_device_pr327_aula.py: 33-byte output query and a queued reply.
            case ("aula", "test_other_sonix_products_are_not_opened_or_written"):
                foreach (int pid in new[] { 0xfefe, 0x1234 }) { Set(AulaEntry(pid: pid)); NeverOpened(await Poll()); } break;
            case ("aula", "test_the_known_receiver_requires_its_battery_collection"):
                Set(AulaEntry(page: 0xff70, usage: 0x71)); NeverOpened(await Poll());
                Set(AulaEntry(page: 0xff80, usage: 2)); NeverOpened(await Poll()); break;
            case ("aula", "test_the_wired_collection_is_not_claimed"):
                Set(AulaEntry(pid: 0x2712, page: 0xff67, usage: 0x61)); NeverOpened(await Poll()); break;
            case ("aula", "test_the_keyboard_gives_one_icon_on_its_receiver"):
                Set(AulaEntry()); fixture.Add(["kb-fefc"], AulaReply()); Reading(await Poll(), "aula:fefc", 76); break;
            case ("aula", "test_the_keyboard_disappearing_during_a_read_is_no_reading"):
                Set(AulaEntry()); fixture.Add(["kb-fefc"]).ReadError = true; Assert.Empty(await Poll()); Assert.Equal(1, fixture.InputReads); break;
            case ("aula", "test_a_silent_keyboard_shows_nothing"):
                Set(AulaEntry()); fixture.Add(["kb-fefc"]); Assert.Empty(await Poll());
                Assert.Single(fixture.Steps, step => step.Operation == HidReplayOperation.Write); break;

            // tests/test_device_wdbm_coolermaster.py shares one queue across both handles.
            case ("coolermaster", "test_other_collections_are_not_opened"):
                Set(CmEntry(page: 1)); NeverOpened(await Poll()); Set(CmEntry(iface: 0)); NeverOpened(await Poll()); break;
            case ("coolermaster", "test_mm712_on_the_dongle"):
                Set(CmEntry()); fixture.Add(["cm-01b7"], CmReply(52));
                Assert.Equal("2.4 GHz receiver", Reading(await Poll(), "coolermaster:mm712", 52).Via); break;
            case ("coolermaster", "test_mm731_cable"):
                Set(CmEntry(0x167)); fixture.Add(["cm-0167"], CmReply(77, 1, 0, 0));
                Assert.Equal("USB cable", Reading(await Poll(), "coolermaster:mm731", 77, true).Via); break;
            case ("coolermaster", "test_dongle_and_cable_merge_one_icon"):
                Set(CmEntry(), CmEntry(0x169)); fixture.Add(["cm-01b7", "cm-0169"], CmReply(60), CmReply(60, 1, 0));
                Assert.Equal("USB cable", Reading(await Poll(), "coolermaster:mm712", 60, true).Via); Assert.Equal(2, fixture.Opens); break;
            case ("coolermaster", "test_no_answer_is_empty"):
                Set(CmEntry()); fixture.Add(["cm-01b7"]); Assert.Empty(await Poll());
                Assert.Equal(2, fixture.Steps.Count(step => step.Operation == HidReplayOperation.Write)); break;

            // tests/test_device_379_gs3075t.py: one and only one sourced output per poll.
            case ("gs3075t", "test_another_sonix_product_is_left_alone"):
                Set(GsEntry(pid: 0xfefc)); NeverOpened(await Poll()); break;
            case ("gs3075t", "test_a_fefe_receiver_of_another_board_gets_no_command"):
                foreach (string? product in new string?[] { "X66 2.4G", "", null }) { Set(GsEntry(product: product)); NeverOpened(await Poll()); } break;
            case ("gs3075t", "test_a_refused_write_is_not_repeated"):
                Set(GsEntry()); fixture.Add(["gs-fefe"], GsReply()).WriteResult = -1; Assert.Empty(await Poll()); Assert.Equal(0, fixture.InputReads); break;
            case ("gs3075t", "test_the_keyboard_is_read_on_the_vendor_collection"):
                Set(GsEntry()); fixture.Add(["gs-fefe"], GsReply(85, 2)); Reading(await Poll(), "gs3075t:fefe", 85, true); break;
            case ("gs3075t", "test_a_silent_first_read_does_not_stop_a_later_answer"):
                Set(GsEntry()); fixture.Add(["gs-fefe"], [], GsReply(90)); Reading(await Poll(), "gs3075t:fefe", 90); break;
            case ("gs3075t", "test_no_answer_reports_nothing"):
            case ("gs3075t", "test_a_silent_keyboard_gets_one_write_per_poll"):
                Set(GsEntry()); fixture.Add(["gs-fefe"]); Assert.Empty(await Poll());
                Assert.Single(fixture.Steps, step => step.Operation == HidReplayOperation.Write); break;

            // tests/test_hyperx_alpha2.py: drain gap, constant 61 02, then real 51 02.
            case ("hyperx_alpha2", "test_missing_collection_writes_nothing"):
                var alphaShape = AlphaEntries(); fixture.EnumerationPrefix = [alphaShape];
                Set(alphaShape.Where(entry => (int)entry["usage"]! != 0xff00).ToArray()); NeverOpened(await Poll()); break;
            case ("hyperx_alpha2", "test_ignores_the_chat_half"):
                var chatShape = AlphaEntries(0x0abe); fixture.EnumerationPrefix = [chatShape];
                Set(chatShape.Append(Entry(0x0abe, "chat", null, 0xff13, 1, 5)).ToArray()); NeverOpened(await Poll()); break;
            case ("hyperx_alpha2", "test_reads_the_level_from_the_controller_collection"):
                Set(AlphaEntries()); fixture.Add(["p2"], [], AlphaConstant(), AlphaReply()); Reading(await Poll(), "hyperx:08be", 51);
                Assert.Equal(1, fixture.DrainReads); Assert.Equal(2, fixture.QueryReads); break;
            case ("hyperx_alpha2", "test_survives_a_flooded_queue"):
                Set(AlphaEntries()); fixture.Add(["p2"], new byte[][] { [] }.Concat(Enumerable.Repeat(AlphaKeepalive(), 20)).Append(AlphaReply()).ToArray());
                Reading(await Poll(), "hyperx:08be", 51); Assert.Equal(1, fixture.DrainReads); Assert.Equal(21, fixture.QueryReads); break;
            case ("hyperx_alpha2", "test_drain_is_capped_and_the_reply_still_arrives"):
                Set(AlphaEntries()); fixture.Add(["p2"], Enumerable.Repeat(AlphaKeepalive(), 100).Append(AlphaReply()).ToArray());
                Reading(await Poll(), "hyperx:08be", 51); Assert.Equal(64, fixture.DrainReads); Assert.Equal(37, fixture.QueryReads); break;

            // tests/test_device_232_logitech_g325.py: ACK and independent wall-clock cache.
            case ("logitech_g325", "test_the_g325_reads_the_battery_and_skips_the_ack"):
                G325(); Assert.True(Reading(await Poll(), "logitech:g325", 90).WakeOnInput); break;
            case ("logitech_g325", "test_charging_is_reported"):
                G325(2, 89); Reading(await Poll(), "logitech:g325", 90, true); break;
            case ("logitech_g325", "test_an_unknown_status_suppresses_alerts"):
                G325(1); Assert.False(Reading(await Poll(), "logitech:g325", 90).ChargingKnown); break;
            case ("logitech_g325", "test_no_reply_keeps_the_last_reading_greyed"):
                var g325 = G325(); Reading(await Poll(), "logitech:g325", 90); g325.Responses.Clear(); fixture.Clock.Now += 30;
                Assert.True(Reading(await Poll(), "logitech:g325", 90, online: false).WakeOnInput); fixture.Clock.Now += 301;
                Assert.False(Reading(await Poll(), "logitech:g325", null, online: false).WakeOnInput); break;
            case ("logitech_g325", "test_no_g325_reports_nothing"):
                Set(); NeverOpened(await Poll()); break;
            default: throw new InvalidDataException("Unreconstructed output-input source fixture: " + name + "." + test);
        }
        // Unexported success/error fixtures still verify complete operation order.
        // Their wire bytes are asserted inside Device, independently of definitions.
        if (name == "attackshark_r5" && test != "test_only_the_r5_pid_is_opened")
        {
            var expected = new List<HidReplayOperation>();
            int[] queries = test == "test_the_second_collection_is_tried" ? [2, 1]
                : test is "test_no_reply_shows_nothing" or "test_invalid_full_report_cannot_publish_a_live_zero" ? [2] : [1];
            foreach (int count in queries)
            {
                expected.Add(HidReplayOperation.OpenPath); expected.Add(HidReplayOperation.SetNonBlocking);
                for (int index = 0; index < count; index++) { expected.Add(HidReplayOperation.SendFeatureReport); expected.Add(HidReplayOperation.GetFeatureReport); }
                expected.Add(HidReplayOperation.Close);
            }
            Assert.Equal(expected, Assert.Single(snapshots).Steps.Select(step => step.Operation));
            Assert.Equal(1000 + queries.Sum() * 0.05, fixture.Clock.Now, precision: 8);
        }
        if ((name, test) is ("aula", "test_the_keyboard_gives_one_icon_on_its_receiver") or
            ("aula", "test_the_keyboard_disappearing_during_a_read_is_no_reading") or
            ("coolermaster", "test_mm712_on_the_dongle") or ("coolermaster", "test_mm731_cable") or
            ("gs3075t", "test_the_keyboard_is_read_on_the_vendor_collection"))
            Assert.Equal(new[] { HidReplayOperation.OpenPath, HidReplayOperation.Write, HidReplayOperation.Read, HidReplayOperation.Close }, Assert.Single(snapshots).Steps.Select(step => step.Operation));
        if ((name, test) is ("coolermaster", "test_dongle_and_cable_merge_one_icon"))
            Assert.Equal(Enumerable.Repeat(new[] { HidReplayOperation.OpenPath, HidReplayOperation.Write, HidReplayOperation.Read, HidReplayOperation.Close }, 2).SelectMany(operations => operations), Assert.Single(snapshots).Steps.Select(step => step.Operation));
        if ((name, test) is ("gs3075t", "test_a_silent_first_read_does_not_stop_a_later_answer"))
            Assert.Equal(new[] { HidReplayOperation.OpenPath, HidReplayOperation.Write, HidReplayOperation.Read, HidReplayOperation.Read, HidReplayOperation.Close }, Assert.Single(snapshots).Steps.Select(step => step.Operation));
        if (name == "hyperx_alpha2" && snapshots.Any(snapshot => snapshot.Statuses.Count != 0))
        {
            var steps = Assert.Single(snapshots).Steps;
            Assert.Single(steps, step => step.Operation == HidReplayOperation.Write);
            Assert.Equal(HidReplayOperation.OpenPath, steps[0].Operation); Assert.Equal(HidReplayOperation.Close, steps[^1].Operation);
            Assert.Equal(Enumerable.Repeat(HidReplayOperation.Read, fixture.DrainReads), steps.Skip(1).Take(fixture.DrainReads).Select(step => step.Operation));
            Assert.Equal(HidReplayOperation.Write, steps[fixture.DrainReads + 1].Operation);
            Assert.Equal(Enumerable.Repeat(HidReplayOperation.Read, fixture.QueryReads), steps.Skip(fixture.DrainReads + 2).SkipLast(1).Select(step => step.Operation));
        }
        return snapshots;
    }

    private static DeviceStatus Reading(IReadOnlyList<DeviceStatus> statuses, string key, int? level, bool charging = false, bool online = true)
    {
        var status = Assert.Single(statuses); Assert.Equal(key, status.Key); Assert.Equal(level, status.Level);
        Assert.Equal(charging, status.Charging); Assert.Equal(online, status.Online);
        Assert.False(status.PollingStale); Assert.False(status.PollingPaused); return status;
    }
    private static byte[] Pad(byte[] bytes, int length) { var result = new byte[length]; bytes.CopyTo(result, 0); return result; }
    private static Dictionary<string, object?> Entry(int pid, string path, string? product, int? page, int? usage, int? iface = null, int? vendor = null)
    {
        var result = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path), "bytes"), ["usage_page"] = page, ["usage"] = usage };
        if (product is not null) result["product_string"] = product;
        if (iface is int number) result["interface_number"] = number;
        if (vendor is int id) result["vendor_id"] = id;
        return result;
    }
    private static Dictionary<string, object?> AlienEntry(string path = "kb-vendor") => Entry(0x211d, path, "Alienware Pro KB Gaming Receiver", 0xff00, 1, 1, 0x413c);
    private static Dictionary<string, object?> AstroEntry(string path, int? page, int? usage, int iface = 8, int pid = 0x0b1c)
    { var entry = Entry(pid, path, null, page, usage, iface, 0x046d); entry.Remove("product_string"); return entry; }
    private static Dictionary<string, object?> R5Entry(string path = "r5") => Entry(0x47, path, "R5 Ultra Mouse 2.4G", 0xffa0, 1, 1);
    private static Dictionary<string, object?> AulaEntry(int pid = 0xfefc, int page = 0xff80, int usage = 1) => Entry(pid, $"kb-{pid:x4}", "AULA F87ProV2C Dongle", page, usage, vendor: 0x0c45);
    private static Dictionary<string, object?> CmEntry(int pid = 0x1b7, int page = 0xff0a, int iface = 3)
    { var entry = Entry(pid, $"cm-{pid:x4}", "Cooler Master Mice Dongle", page, null, iface, 0x2516); entry.Remove("usage"); return entry; }
    private static Dictionary<string, object?> GsEntry(int pid = 0xfefe, string? product = "GS3075T 2.4G")
    { var entry = Entry(pid, $"gs-{pid:x4}", product, 0xff60, 0x61, 3, 0x0c45); entry["product_string"] = product; return entry; }
    private static Dictionary<string, object?> G325Entry() => Entry(0xb21, "ffa0", "G325 LIGHTSPEED - Wireless Mode", 0xffa0, 1, 3);
    private static Dictionary<string, object?>[] AlphaEntries(int pid = 0x08be) => new (int Iface, int Page, int Usage)[] { (0, 0xff13, 1), (1, 1, 6), (2, 0xff13, 0xff00), (3, 1, 6), (3, 12, 1) }
        .Select(shape => Entry(pid, $"p{shape.Iface}", null, shape.Page, shape.Usage, shape.Iface)).ToArray();
    private static byte[] AlienReply(byte level = 37, byte state = 0) => Pad([0xe, 0xa1, level, state], 64);
    private static byte[] AlienState() => new byte[] { 0xe, 5, 0 }.Concat(Enumerable.Repeat((byte)0xac, 61)).ToArray();
    private static byte[] AstroReply() => [2, 12, 6, 0, 6, 0, 73, 73, 1];
    private static byte[] R5Reply(byte level = 87, byte charging = 0) => Pad([0, 0xa1, 0, 0, 2, 0, 0x83, level, charging], 65);
    private static byte[] AulaReply() { var bytes = Pad([0, 0x55, 0x10, 0], 33); bytes[26] = 76; return bytes; }
    private static byte[] CmReply(byte level = 55, byte charging = 0, byte link = 1, byte model = 0x50)
    { var bytes = Pad([0x47, 0x81, model], 35); bytes[10] = level; bytes[11] = charging; bytes[12] = link; return bytes; }
    private static byte[] GsReply(byte level = 85, byte charge = 0) { var bytes = Pad([0x55, 0x10, 0x18], 32); bytes[25] = level; bytes[26] = charge; return bytes; }
    private static byte[] AlphaReply() => Pad([0x51, 2, 0x33, 0, 0x1a, 0, 0, 0xf, 1, 1, 0xa], 64);
    private static byte[] AlphaConstant() => Pad([0x61, 2, 0x5a, 0, 1, 0x14, 0, 0, 1, 0x10, 0, 0, 0x80, 1, 9, 1, 0, 0, 0, 0x30], 64);
    private static byte[] AlphaKeepalive() => Pad([0xff, 1], 64);
    private static byte[] G325Ack() => Pad([0x50, 0x23, 3, 0, 3, 0x1a, 0, 0], 64);
    private static byte[] G325Reply(byte level = 90, byte charging = 0, byte raw = 90) => Pad([0x50, 0x23, 0xb, 0, 3, 0x10, 0, 6, 0, 7, 0xa, raw, level, charging], 64);

    private sealed class FixtureClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Puck(IEnumerable<byte[]> responses)
    {
        public Queue<byte[]> Responses = new(responses);
        public byte[]? Repeat;
        public int? WriteResult;
        public bool OpenError, ReadError;
    }
    private sealed class Fixture(string name) : IHidTransport, IGenericHidReportCaps
    {
        private readonly string providerName = name;
        public FixtureClock Clock = new();
        public Dictionary<string, object?>[] Entries = [];
        public Dictionary<string, object?>[][] EnumerationPrefix = [];
        public List<HidReplayStep> Steps = [];
        public int Opens, FailedOpens, Closes, FeatureReads, InputReads, Enumerations, DrainReads, QueryReads;
        private readonly Dictionary<string, Puck> pucks = new(StringComparer.Ordinal);
        public Puck Add(string[] paths, params byte[][] responses)
        { var puck = new Puck(responses); foreach (string path in paths) pucks[path] = puck; return puck; }
        public HidReportLengths? Get(byte[] path) => null; // Original fixtures omit report-length metadata.
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            ushort expectedVendor = providerName switch { "alienware" => 0x413c, "astro" or "logitech_g325" => 0x046d, "attackshark_r5" => 0x373e, "aula" or "gs3075t" => 0x0c45, "coolermaster" => 0x2516, "hyperx_alpha2" => 0x03f0, _ => throw new InvalidDataException(providerName) };
            Assert.Equal(expectedVendor, vendorId); Assert.Equal(0, productId); Enumerations++;
            return Entries.Select(entry =>
            {
                var info = Info(JsonSerializer.SerializeToElement(entry));
                return entry.ContainsKey("vendor_id") ? info : info with { VendorId = expectedVendor };
            }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            Assert.True(pucks.TryGetValue(key, out var puck), "Unexpected data open: " + key);
            Opens++;
            var failure = puck!.OpenError ? new GoldenTransportException("OSError") : null;
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray(), Failure = failure });
            if (failure is not null) { FailedOpens++; throw failure; }
            return new Device(this, puck);
        }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Assert.Equal(owner.providerName switch
                {
                    "alienware" => Pad([0, 0xe, 0xa1], 65),
                    "attackshark_r5" => Pad([0, 0, 0, 2, 2, 0, 0x83], 65),
                    _ => throw new InvalidOperationException("Output-only source fixture cannot issue feature writes.")
                }, report.ToArray());
                int sent = puck.WriteResult ?? report.Length;
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = report.ToArray(), Result = sent }); return sent;
            }
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Assert.Equal(owner.providerName switch
                {
                    "astro" => Pad([2, 12, 3, 0, 6, 12], 64),
                    "aula" => Pad([0, 0xaa, 0x10], 33),
                    "coolermaster" => Pad([0, 0x46, 0x81, 0], 32),
                    "gs3075t" => Pad([0, 0xaa, 0x10, 0x18], 33),
                    "hyperx_alpha2" => Pad([0x50, 2], 64),
                    "logitech_g325" => Pad([0x50, 0x23, 0xb, 0, 3, 0x1a, 0, 3, 0, 7, 0xa], 64),
                    _ => throw new InvalidOperationException("Feature-only source fixture cannot issue output writes.")
                }, report.ToArray());
                int sent = puck.WriteResult ?? report.Length;
                owner.Steps.Add(new(HidReplayOperation.Write) { Request = report.ToArray(), Result = sent }); return sent;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.FeatureReads++;
                Assert.Equal("attackshark_r5", owner.providerName); Assert.Equal((0, 65), ((int)reportId, length));
                var response = Take(); owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = response }); return response.ToArray();
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.InputReads++;
                switch (owner.providerName)
                {
                    case "alienware": Assert.Equal((65, 250), (length, timeoutMilliseconds)); break;
                    case "astro": Assert.Equal((64, 300), (length, timeoutMilliseconds)); break;
                    case "aula": Assert.Equal((33, 100), (length, timeoutMilliseconds)); break;
                    case "coolermaster": Assert.Equal((64, 250), (length, timeoutMilliseconds)); break;
                    case "gs3075t": Assert.Equal((32, 100), (length, timeoutMilliseconds)); break;
                    case "hyperx_alpha2": Assert.Equal(64, length); Assert.Contains(timeoutMilliseconds, new[] { 5, 150 }); if (timeoutMilliseconds == 5) owner.DrainReads++; else owner.QueryReads++; break;
                    case "logitech_g325": Assert.Equal((64, 1500), (length, timeoutMilliseconds)); break;
                    default: throw new InvalidOperationException("This source fixture has no input read.");
                }
                if (puck.ReadError)
                {
                    var failure = new GoldenTransportException("OSError");
                    owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Failure = failure }); throw failure;
                }
                var response = Take();
                // Deadline-based source fakes use real clocks. Advance a deterministic
                // clock by blocking silence; queued vendor noise is effectively immediate.
                if (owner.providerName is "aula" or "coolermaster" or "gs3075t" or "hyperx_alpha2")
                    owner.Clock.Now += response.Length == 0 ? timeoutMilliseconds / 1000.0 : 0.001;
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = response }); return response.ToArray();
            }
            private byte[] Take() => puck.Responses.TryDequeue(out var response) ? response.ToArray() : puck.Repeat?.ToArray() ?? [];
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public void SetNonBlocking(bool nonBlocking)
            {
                Assert.Equal("attackshark_r5", owner.providerName); Assert.False(nonBlocking);
                owner.Steps.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = nonBlocking });
            }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor query.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Metadata must not open a data handle.");
        }
    }
}
