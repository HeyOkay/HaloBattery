using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class FeatureStatusAdapters
{
    internal sealed record Snapshot(IReadOnlyList<HidReplayStep> Steps, JsonElement Entries, IReadOnlyList<DeviceStatus> Statuses);

    /// <summary>Named Python fixtures and explicitly labeled source edges supply inputs, never a golden observation.</summary>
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
            Assert.Equal(fixture.Opens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), JsonSerializer.SerializeToElement(fixture.Entries), result));
            return result;
        }
        void Set(IEnumerable<Dictionary<string, object?>> entries) => fixture.Entries = entries.ToArray();
        void Empty(IReadOnlyList<DeviceStatus> result) { Assert.Empty(result); Assert.Equal(0, fixture.Opens); }

        switch (name, test)
        {
            // test_am_infinity.PollTest: every poll starts from the source's six-collection fixture.
            case ("am_infinity", "test_missing_collection_sends_nothing"):
                Set(AmEntries().Where(entry => (int)entry["usage_page"]! != 0xffff)); Empty(await Poll()); break;
            case ("am_infinity", "test_other_pids_are_ignored"):
                Set(AmEntries(0x5008)); Empty(await Poll()); break;
            case ("am_infinity", "test_junk_frame_is_refused"):
                Set(AmEntries()); fixture.Add("am-2-ffff-02", Pad([5, 0xad, 4, 99, 1, 1, 1, 2]), Pad([5, 0xad, 4, 99, 1, 1, 1, 2]));
                Assert.Empty(await Poll()); Assert.Equal(2, fixture.FeatureReads); break;
            case ("am_infinity", "test_out_of_range_charge_is_refused"):
                Set(AmEntries());
                foreach (byte value in new byte[] { 101, 255 })
                {
                    fixture.Add("am-2-ffff-02", Pad([5, 0, 0, value, 1, 1, 1, 2]), Pad([5, 0, 0, value, 1, 1, 1, 2]));
                    Assert.Empty(await Poll());
                }
                break;
            case ("am_infinity", "test_zero_charge_is_unknown_not_0"):
                Set(AmEntries()); fixture.Add("am-2-ffff-02", new byte[65], new byte[65]); Assert.Empty(await Poll()); break;
            case ("am_infinity", "test_receiver_reports_the_windows_frame"):
                Set(AmEntries()); fixture.Add("am-2-ffff-02", Pad([5, 0, 0, 100, 1, 1, 1, 2]));
                Reading(await Poll(), "am_infinity", 100, false, true); Assert.Equal(1, fixture.Opens); break;
            case ("am_infinity", "test_second_buffer_length_is_tried"):
                Set(AmEntries()); fixture.Add("am-2-ffff-02", Pad([5, 0xad, 4, 99, 1, 1, 1, 2]), Pad([5, 0, 0, 100, 1, 1, 1, 2]));
                Reading(await Poll(), "am_infinity", 100, false, true);
                Assert.Equal(new[] { 65, 67 }, fixture.Steps.Where(step => step.Operation == HidReplayOperation.SendFeatureReport).Select(step => step.Request!.Length)); break;

            // test_device_wdbm_arbiter: report-length metadata is deliberately absent from the golden identity.
            case ("arbiter", "test_missing_feature_is_not_opened"):
                Set([ArbiterEntry(0x000a)]); fixture.Caps["arb-000a"] = new(0, 0, 64); Empty(await Poll()); break;
            case ("arbiter", "test_receiver"):
                Set([ArbiterEntry(0x000a)]); fixture.Caps["arb-000a"] = new(0, 0, 65); fixture.Add("arb-000a", ArbiterReply());
                Reading(await Poll(), "arbiter:000a", 72, false, true); break;

            // test_gwolves.py and test_gwolves_models.py replace feature_length(path), before opening any data handle.
            case ("gwolves", "test_no_such_collection_sends_nothing"):
                Set(GwolvesEntries());
                for (int index = 0; index < fixture.Entries.Length; index++) fixture.Caps[PathOf(fixture.Entries[index])] = new(0, 0, index % 2 == 0 ? 9 : 0);
                Empty(await Poll()); break;
            case ("gwolves", "test_no_64_byte_feature_report_sends_nothing"):
                Set(GwolvesModelEntries()); foreach (var entry in fixture.Entries) fixture.Caps[PathOf(entry)] = new(0, 0, 9);
                Empty(await Poll()); break;
            case ("gwolves", "test_other_vendors_ids_are_ignored"):
                var unknown = GwolvesEntries()[5]; unknown["product_id"] = 0x3899; Set([unknown]); fixture.Caps[PathOf(unknown)] = new(0, 0, 65);
                Empty(await Poll()); break;
            case ("gwolves", "test_receiver_issue_82"):
                Set(GwolvesEntries());
                for (int index = 0; index < fixture.Entries.Length; index++) fixture.Caps[PathOf(fixture.Entries[index])] = new(0, 0, index % 2 == 0 ? 9 : 0);
                fixture.Caps[PathOf(fixture.Entries[5])] = new(0, 0, 65);
                fixture.Add(PathOf(fixture.Entries[5]), Pad([0, 0xa1, 0, 2, 2, 0, 0x83, 0, 77]));
                Reading(await Poll(), "gwolves", 77, false, true); break;
            case ("gwolves", "test_hsk_pro_ace_issue_105"):
                Set(GwolvesModelEntries()); foreach (var entry in fixture.Entries) fixture.Caps[PathOf(entry)] = new(0, 0, 9);
                fixture.Caps["rx-6"] = new(0, 0, 65); fixture.Add("rx-6", Pad([0, 0xa1, 2, 0x8f, 1, 0, 64]));
                Reading(await Poll(), "gwolves:5803", 64, false, true); break;

            case ("machenike", "test_non_l7_product_is_not_claimed"):
                Set([MachenikeEntry(0xff4c, "AJAZZ keyboard")]); fixture.Caps["mac-ff4c"] = new(33, 33, 0); Empty(await Poll()); break;
            case ("machenike", "test_receiver_reading"):
                Set([MachenikeEntry(0xff4c)]); fixture.Caps["mac-ff4c"] = new(33, 33, 0); fixture.Add("mac-ff4c", MachenikeReply());
                Reading(await Poll(), "machenike:l7", 61, false, true); break;

            // SoraV3 FakeDev.answers is empty in both exported polls. Each accepted path exhausts exactly four battery queries.
            case ("ninjutso_sora_v3", "test_no_answer_is_offline_not_zero_percent"):
                Set(SoraEntries()); fixture.Add("main");
                var noAnswer = Assert.Single(await Poll()); Assert.Null(noAnswer.Level); Assert.False(noAnswer.Online); Assert.False(noAnswer.ChargingKnown);
                Assert.Equal(4, fixture.FeatureReads); Assert.Equal(new[] { "main" }, fixture.OpenedPaths); break;
            case ("ninjutso_sora_v3", "test_the_secure_ff00_collection_is_never_asked"):
                Set(SoraEntries().Concat(new[] { SoraEntry(0xe010, "wired-secure", 0xff00), SoraEntry(0xe010, "wired-main", 0xff01) }));
                fixture.Add("main"); fixture.Add("wired-main");
                var secure = Assert.Single(await Poll()); Assert.Null(secure.Level); Assert.False(secure.Online);
                Assert.Equal(new[] { "wired-main", "main" }, fixture.OpenedPaths); Assert.Equal(8, fixture.FeatureReads); break;
            case ("ninjutso_sora_v3", "test_battery_and_charging_are_read_with_two_commands"):
                Set(SoraEntries()); var sora = fixture.Add("main"); sora.Commands[0x12] = SoraReply(0x12, 83); sora.Commands[0x11] = SoraReply(0x11, 1);
                var soraReading = Reading(await Poll(), "ninjutso_sora_v3:eb02", 83, true, true); Assert.True(soraReading.ChargingKnown); break;
            case ("ninjutso_sora_v3", "test_a_missing_charge_reply_leaves_the_level_valid_but_unknown"):
                Set(SoraEntries()); fixture.Add("main").Commands[0x12] = SoraReply(0x12, 54);
                Assert.False(Reading(await Poll(), "ninjutso_sora_v3:eb02", 54, false, true).ChargingKnown); Assert.Equal(5, fixture.FeatureReads); break;
            // Additional source edge: _query returns a matching raw byte, then
            // _read rejects >100 immediately, before making a charging request.
            case ("ninjutso_sora_v3", "source_edge_out_of_range_battery"):
                Set(SoraEntries()); var invalidSora = fixture.Add("main");
                invalidSora.Commands[0x12] = SoraReply(0x12, 255); invalidSora.Commands[0x11] = SoraReply(0x11, 1);
                var invalidBattery = Assert.Single(await Poll()); Assert.Null(invalidBattery.Level); Assert.False(invalidBattery.Online);
                Assert.False(invalidBattery.Charging); Assert.False(invalidBattery.ChargingKnown);
                Assert.Equal(1, fixture.FeatureReads);
                Assert.Equal(new byte[] { 0x12 }, fixture.Steps.Where(step => step.Operation == HidReplayOperation.SendFeatureReport).Select(step => step.Request![1])); break;

            case ("ninjutso_sprime", "test_wrong_collection_not_opened"):
                Set([SprimeEntry(0xae1c)]); fixture.Caps["nj-ae1c"] = new(0, 0, 16); Empty(await Poll()); break;
            case ("ninjutso_sprime", "test_sora_receiver"):
                Set([SprimeEntry(0xae1c)]); fixture.Caps["nj-ae1c"] = new(0, 0, 32); fixture.Add("nj-ae1c", SprimeReply(55));
                Reading(await Poll(), "ninjutso:sora_v2", 55, false, true); break;
            case ("ninjutso_sprime", "test_sprime_cable"):
                Set([SprimeEntry(0xac11)]); fixture.Caps["nj-ac11"] = new(0, 0, 32); fixture.Add("nj-ac11", SprimeReply(70, 1));
                Reading(await Poll(), "sprime:pm1", 70, true, true); break;

            // RedSquare's clock, frame queue and provider lifetime are completely reconstructed from PollTest.
            case ("redsquare", "test_a_receiver_without_the_config_collection_is_not_opened"):
                Set([RedEntry(page: 0xff00, usage: 1)]); var noChannel = Assert.Single(await Poll()); Assert.Null(noChannel.Level); Assert.False(noChannel.Online); Assert.Equal(0, fixture.Opens); break;
            case ("redsquare", "test_another_product_string_is_not_queried"):
                Set([RedEntry(product: "RSQ_20056_2.4G")]); Empty(await Poll()); break;
            case ("redsquare", "test_no_receiver_reports_nothing"):
                Set([]); Empty(await Poll()); break;
            case ("redsquare", "test_the_keyboard_is_read_from_the_config_channel"):
                Set([RedEntry()]); fixture.Add("config", RedReply());
                var red = Reading(await Poll(), "redsquare:20055", 75, false, true); Assert.False(red.ChargingKnown); Assert.True(red.WakeOnInput); break;
            case ("redsquare", "test_silence_keeps_the_last_level_greyed_for_a_while"):
                Set([RedEntry()]); fixture.Add("config", RedReply());
                Reading(await Poll(), "redsquare:20055", 75, false, true);
                fixture.Add("config"); Reading(await Poll(), "redsquare:20055", 75, false, false);
                fixture.Clock.Now += 301; fixture.Add("config");
                var expired = Assert.Single(await Poll()); Assert.Null(expired.Level); Assert.False(expired.Online); break;

            case ("royal_kludge", "test_wrong_collection_shape_not_opened"):
                Set([RoyalKludgeEntry(0x00a6)]); fixture.Caps["rk-00a6"] = new(65, 64, 0); Empty(await Poll()); break;
            case ("royal_kludge", "test_receiver_reading"):
                Set([RoyalKludgeEntry(0x00a6)]); fixture.Caps["rk-00a6"] = new(65, 65, 0); fixture.Add("rk-00a6", RoyalKludgeReply());
                Reading(await Poll(), "rk:mg6", 64, false, true); break;
            case ("royal_kludge", "test_cable_is_charging"):
                Set([RoyalKludgeEntry(0x00a5)]); fixture.Caps["rk-00a5"] = new(65, 65, 0); fixture.Add("rk-00a5", RoyalKludgeReply(80));
                Reading(await Poll(), "rk:mg6", 80, true, true); break;
            default: throw new InvalidDataException("Unreconstructed feature-status Python fixture: " + name + "." + test);
        }
        int sourceQueries = (name, test) switch
        {
            ("am_infinity", "test_second_buffer_length_is_tried") => 2,
            ("ninjutso_sora_v3", "test_battery_and_charging_are_read_with_two_commands") => 2,
            ("ninjutso_sora_v3", "test_a_missing_charge_reply_leaves_the_level_valid_but_unknown") => 5,
            ("am_infinity", "test_receiver_reports_the_windows_frame") or
            ("arbiter", "test_receiver") or
            ("gwolves", "test_receiver_issue_82") or
            ("gwolves", "test_hsk_pro_ace_issue_105") or
            ("machenike", "test_receiver_reading") or
            ("ninjutso_sprime", "test_sora_receiver") or
            ("ninjutso_sprime", "test_sprime_cable") or
            ("redsquare", "test_the_keyboard_is_read_from_the_config_channel") or
            ("royal_kludge", "test_receiver_reading") or
            ("royal_kludge", "test_cable_is_charging") or
            ("ninjutso_sora_v3", "source_edge_out_of_range_battery") => 1,
            _ => 0
        };
        if (sourceQueries != 0)
        {
            // Success cases without a golden poll still assert the complete source
            // exchange, so extra work after a valid answer cannot silently pass.
            var snapshot = Assert.Single(snapshots);
            bool output = name is "redsquare" or "royal_kludge";
            var operations = new List<HidReplayOperation> { HidReplayOperation.OpenPath };
            for (int index = 0; index < sourceQueries; index++)
            {
                operations.Add(output ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport);
                operations.Add(output ? HidReplayOperation.Read : HidReplayOperation.GetFeatureReport);
            }
            operations.Add(HidReplayOperation.Close);
            Assert.Equal(operations, snapshot.Steps.Select(step => step.Operation));
        }
        return snapshots;
    }

    private static DeviceStatus Reading(IReadOnlyList<DeviceStatus> statuses, string key, int level, bool charging, bool online)
    {
        var status = Assert.Single(statuses); Assert.Equal(key, status.Key); Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal(online, status.Online);
        Assert.False(status.PollingStale); Assert.False(status.PollingPaused); return status;
    }
    private static byte[] Pad(byte[] bytes, int length = 65) { var result = new byte[length]; bytes.CopyTo(result, 0); return result; }
    private static string PathOf(Dictionary<string, object?> entry) => Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(entry["path"])));
    private static Dictionary<string, object?> Entry(int pid, string path, string product, int page, int usage, int? iface = null, int? vendor = null)
    {
        var result = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path), "bytes"), ["product_string"] = product, ["usage_page"] = page, ["usage"] = usage };
        if (iface is int number) result["interface_number"] = number;
        if (vendor is int id) result["vendor_id"] = id;
        return result;
    }
    private static Dictionary<string, object?>[] AmEntries(int pid = 0x5007) => new (int Iface, int Page, int Usage)[] { (0, 1, 2), (1, 0xc, 1), (1, 1, 0x80), (1, 0xffff, 1), (1, 1, 6), (2, 0xffff, 2) }
        .Select(shape => Entry(pid, $"am-{shape.Iface}-{shape.Page:x4}-{shape.Usage:x2}", "AM INFINITY 8K MOUSE", shape.Page, shape.Usage, shape.Iface)).ToArray();
    private static Dictionary<string, object?> ArbiterEntry(int pid) => Entry(pid, $"arb-{pid:x4}", "Akitsu", 0xffff, 0, vendor: 0x373e);
    private static Dictionary<string, object?>[] GwolvesEntries() => new (int Iface, int Page, int Usage)[] { (0, 1, 2), (1, 0xff05, 0), (1, 0xff03, 0), (1, 0xc, 1), (1, 1, 0x80), (1, 0xff02, 2), (1, 0xff04, 2), (1, 0xff06, 2), (1, 1, 2), (2, 1, 6) }
        .Select((shape, index) => Entry(0x3854, $"rx-{shape.Iface}-{shape.Page:x4}-{index}", "G-Wolves Receiver RS", shape.Page, shape.Usage, shape.Iface)).ToArray();
    private static Dictionary<string, object?>[] GwolvesModelEntries() => new (int Iface, int Page, int Usage)[] { (0, 1, 2), (1, 0xc, 1), (1, 1, 6), (1, 1, 0x80), (1, 0xffa0, 1), (1, 0xffff, 1), (2, 0xffff, 0) }
        .Select((shape, index) => Entry(0x5803, $"rx-{index}", "G-Wolves HSK Pro Receiver-N", shape.Page, shape.Usage, shape.Iface)).ToArray();
    private static Dictionary<string, object?> MachenikeEntry(int pid, string product = "L7 Mix") => Entry(pid, $"mac-{pid:x4}", product, 0x8c, 1, pid == 0xff4e ? 2 : 1, 0x248a);
    private static Dictionary<string, object?> SoraEntry(int pid, string path, int page) => Entry(pid, path, "Ninjutso Sora V3", page, 1, 2, 0x093a);
    private static Dictionary<string, object?>[] SoraEntries() => [SoraEntry(0xeb02, "secure", 0xff00), SoraEntry(0xeb02, "main", 0xff01)];
    private static Dictionary<string, object?> SprimeEntry(int pid) => Entry(pid, $"nj-{pid:x4}", "Ninjutso", 0xffa0, 1, vendor: 0x1915);
    private static Dictionary<string, object?> RedEntry(int page = 0xff60, int usage = 0x61, string product = "RSQ_20055_2.4G") => Entry(0xe411, "config", product, page, usage, 1);
    private static Dictionary<string, object?> RoyalKludgeEntry(int pid) => Entry(pid, $"rk-{pid:x4}", "RK MG6 Pro", pid == 0xa5 ? 0xfff2 : 0xff00, 1, vendor: 0x2e3c);
    private static byte[] ArbiterReply() { var bytes = new byte[32]; bytes[1] = 0xa1; bytes[4] = 2; bytes[6] = 0x83; bytes[8] = 72; return bytes; }
    private static byte[] MachenikeReply() { var bytes = new byte[21]; bytes[0] = 0x51; bytes[1] = 6; new byte[] { 0x8a, 0x24, 0x4e, 0xff }.CopyTo(bytes, 4); bytes[10] = 9; bytes[11] = 61; return bytes; }
    private static byte[] SoraReply(byte command, byte value) { var bytes = new byte[16]; bytes[0] = 6; bytes[1] = command; bytes[3] = 1; bytes[6] = 1; bytes[8] = value; return bytes; }
    private static byte[] SprimeReply(byte value, byte charging = 0) { var bytes = new byte[32]; bytes[0] = 5; bytes[1] = 0x15; bytes[9] = value; bytes[10] = charging; bytes[12] = 1; return bytes; }
    private static byte[] RedReply() => [7, 5, 0xa1, 1, 0xa, 7, 0x8b, 0, 0, 75, 1];
    private static byte[] RoyalKludgeReply(byte value = 64) { var bytes = new byte[36]; bytes[0] = 1; bytes[1] = 1; bytes[2] = 2; bytes[3] = 0x10; bytes[4] = 0x3c; bytes[5] = 0xf; bytes[6] = value; return bytes; }

    internal sealed class FixtureClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class Puck(IEnumerable<byte[]> responses)
    {
        public Queue<byte[]> Responses = new(responses);
        public Dictionary<byte, byte[]> Commands = [];
        public byte LastCommand;
    }
    private sealed class Fixture(string name) : IHidTransport, IGenericHidReportCaps
    {
        private readonly string providerName = name;
        public FixtureClock Clock = new();
        public Dictionary<string, object?>[] Entries = [];
        public Dictionary<string, HidReportLengths?> Caps = new(StringComparer.Ordinal);
        public List<HidReplayStep> Steps = [];
        public List<string> OpenedPaths = [];
        public int Opens, Closes, FeatureReads, Enumerations;
        private readonly Dictionary<string, Puck> pucks = new(StringComparer.Ordinal);
        public Puck Add(string path, params byte[][] responses) { var puck = new Puck(responses); pucks[path] = puck; return puck; }
        public HidReportLengths? Get(byte[] path) => Caps.GetValueOrDefault(Encoding.ASCII.GetString(path));
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            ushort expectedVendor = providerName switch { "am_infinity" => 0x3151, "arbiter" => 0x373e, "gwolves" => 0x33e4, "machenike" => 0x248a, "ninjutso_sora_v3" => 0x093a, "ninjutso_sprime" => 0x1915, "redsquare" => 0x342d, "royal_kludge" => 0x2e3c, _ => throw new InvalidDataException(providerName) };
            Assert.Equal(expectedVendor, vendorId); Assert.Equal(0, productId); Enumerations++;
            return Entries.Select(entry => VendorWaveOneAdapters.Info(JsonSerializer.SerializeToElement(entry)) with { VendorId = expectedVendor }).ToArray();
        }
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.ASCII.GetString(path);
            // Record attempts before validation: an engine catching an assertion
            // must never turn an illegal data open into an invisible success.
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray() }); Opens++; OpenedPaths.Add(key);
            Assert.True(pucks.TryGetValue(key, out var puck), "Unexpected data open: " + key);
            return new Device(this, puck!);
        }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this); if (report.Length > 1) puck.LastCommand = report[1];
                var expected = owner.providerName switch
                {
                    "am_infinity" => Pad([0, 0xf7], report.Length),
                    "arbiter" => ArbiterRequest(),
                    "gwolves" => owner.Entries.Any(entry => (int)entry["product_id"]! == 0x5803) ? Pad([0, 0, 2, 0x8f, 1]) : Pad([0, 0, 0, 2, 2, 0, 0x83]),
                    "machenike" => Pad([0x51, 6], 21),
                    "ninjutso_sora_v3" => Pad([6, puck.LastCommand, 0, 0, 1], 16),
                    "ninjutso_sprime" => Pad([5, 0x15, 0, 0, 1], 32),
                    _ => throw new InvalidOperationException("This source fixture uses output writes, not feature writes.")
                };
                if (owner.providerName == "am_infinity") Assert.Contains(report.Length, new[] { 65, 67 });
                if (owner.providerName == "ninjutso_sora_v3") Assert.Contains(puck.LastCommand, new byte[] { 0x11, 0x12 });
                Assert.Equal(expected, report.ToArray());
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = report.ToArray(), Result = report.Length }); return report.Length;
            }
            public int Write(ReadOnlySpan<byte> report)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Assert.Equal(owner.providerName switch
                {
                    "redsquare" => Pad([7, 5, 1, 1, 0xa, 7, 0x8b], 33),
                    "royal_kludge" => Pad([0, 1, 1, 2, 1]),
                    _ => throw new InvalidOperationException("This source fixture uses feature writes, not output writes.")
                }, report.ToArray());
                owner.Steps.Add(new(HidReplayOperation.Write) { Request = report.ToArray(), Result = report.Length }); return report.Length;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                ObjectDisposedException.ThrowIf(disposed, this); owner.FeatureReads++;
                var expected = owner.providerName switch { "am_infinity" => (5, 65), "arbiter" or "gwolves" => (0, 65), "machenike" => (0x51, 21), "ninjutso_sora_v3" => (6, 16), "ninjutso_sprime" => (5, 32), _ => throw new InvalidOperationException("No feature reads in this source fixture.") };
                Assert.Equal(expected, ((int)reportId, length));
                var result = puck.Commands.TryGetValue(puck.LastCommand, out var command) ? command.ToArray() : puck.Responses.TryDequeue(out var response) ? response : [];
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = result.ToArray() }); return result.ToArray();
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Assert.Equal(owner.providerName == "redsquare" ? (33, 120) : (64, 250), (length, timeoutMilliseconds));
                var result = puck.Responses.TryDequeue(out var response) ? response : [];
                // RK's Python fake uses real time for silence. Deterministic native
                // time progresses with a blocking read without touching the real clock.
                if (owner.providerName == "royal_kludge") owner.Clock.Now += timeoutMilliseconds / 1000.0;
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = result.ToArray() }); return result.ToArray();
            }
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source feature-status fixture uses nonblocking mode.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No descriptor query in these source fixtures.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Report metadata must be queried before opening the data handle.");
            private static byte[] ArbiterRequest() { var bytes = new byte[65]; bytes[3] = 2; bytes[4] = 2; bytes[6] = 0x83; return bytes; }
        }
    }
}
