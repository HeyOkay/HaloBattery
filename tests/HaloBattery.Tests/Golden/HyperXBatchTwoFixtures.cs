using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class HyperXBatchTwoAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var snapshots = new List<Snapshot>();
        Dialect dialect = module switch { "hyperx" => sourceTest.Contains("OldRevisionTests", StringComparison.Ordinal) ? Dialect.Hp : Dialect.Kingston, "hyperx_cloud3" => Dialect.Cloud3, "hyperx_cloud3s" => Dialect.Cloud3S, "hyperx_cloud_core" => Dialect.Core, _ => throw new InvalidDataException(module) };
        var fixture = new Fixture(dialect);
        HyperXCloud3SProvider? cloud3s = dialect == Dialect.Cloud3S ? new(fixture, fixture.Clock, fixture) : null;
        async Task<IReadOnlyList<DeviceStatus>> Poll(Dongle dongle, Dictionary<string, object?>[] rows, ushort vid = 0x03f0)
        {
            fixture.Default = dongle; fixture.Entries = new() { [vid] = rows }; fixture.Steps.Clear(); fixture.Enumerations.Clear();
            IReadOnlyList<DeviceStatus> result = dialect switch
            {
                Dialect.Hp or Dialect.Kingston => await new HyperXProvider(fixture, fixture.Clock, fixture).PollAsync(),
                Dialect.Cloud3 => await new HyperXCloud3Provider(fixture, fixture.Clock, fixture).PollAsync(),
                Dialect.Cloud3S => await cloud3s!.PollAsync(),
                Dialect.Core => await new HyperXCloudCoreProvider(fixture, fixture.Clock, fixture, () => fixture.Clock.Now).PollAsync(),
                _ => throw new InvalidOperationException()
            };
            Assert.Equal(fixture.Opens - fixture.FailedOpens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(fixture.Enumerations), true)); return result;
        }
        if (dialect is Dialect.Hp or Dialect.Kingston)
        {
            var rows = dialect == Dialect.Hp ? new[] { Entry(0x0696, "hp-0", 0xff90, 0x303, "HyperX Cloud II Wireless", "s") } : KingstonEntries();
            async Task Run(byte[][] replies, bool hiddenNegative = false, bool prepareFails = false, Dictionary<string, object?>[]? entries = null)
            {
                var d = new Dongle { Pending = new(replies), HiddenNegativeWrite = hiddenNegative, PrepareFails = prepareFails };
                await Poll(d, entries ?? rows, dialect == Dialect.Hp ? (ushort)0x03f0 : (ushort)0x0951);
                Assert.Equal(dialect == Dialect.Kingston ? d.Writes : 0, d.Prepares);
                if (hiddenNegative) { Assert.Equal(1, d.Writes); Assert.Equal(0, d.Reads); }
            }
            switch (test)
            {
                case "test_a_failed_write_is_not_followed_by_a_read": await Run([], hiddenNegative: true); break;
                case "test_the_52_byte_exchange_still_works":
                    var level = new byte[20]; new byte[] { 6, 255, 187, 2, 0, 0x11, 0x2e, 66 }.CopyTo(level, 0);
                    var charge = new byte[20]; new byte[] { 6, 255, 187, 3, 1 }.CopyTo(charge, 0); await Run([level, charge]); break;
                case "test_an_unknown_product_id_is_not_talked_to": await Run([], entries: KingstonEntries(0x1234)); break;
                case "test_no_vendor_collection_gets_no_write": await Run([], entries: KingstonEntries(vendor: false)); break;
                case "test_a_level_above_100_is_refused": await Run([KingstonReply(2, 101)]); break;
                case "test_a_reply_that_is_not_the_answer_is_refused":
                    var wrongId = KingstonReply(2, 9); wrongId[0] = 7; var wrongMarker = KingstonReply(2, 9); wrongMarker[2] = 0;
                    foreach (var bad in new[] { wrongId, wrongMarker, KingstonReply(3, 9) }) await Run([bad]); break;
                case "test_100_and_0_are_levels": foreach (int value in new[] { 0, 100 }) await Run([KingstonReply(2, value), KingstonReply(3)]); break;
                case "test_charging_states": foreach (int value in new[] { 1, 2, 0 }) await Run([KingstonReply(2, 88), KingstonReply(3, charging: value)]); break;
                case "test_the_level_and_charging_are_read": await Run([KingstonReply(2, 57), KingstonReply(3)]); break;
                case "test_a_failed_prepare_read_is_ignored": await Run([KingstonReply(2, 44), KingstonReply(3)], prepareFails: true); break;
                case "test_prepare_read_before_every_write":
                case "test_the_request_is_the_references_frame_byte_for_byte": await Run([KingstonReply(2), KingstonReply(3)]); break;
                default: throw new InvalidDataException(sourceTest);
            }
            return snapshots;
        }
        if (dialect == Dialect.Cloud3)
        {
            if (sourceTest.Contains("WritePath", StringComparison.Ordinal))
            {
                var d = new Dongle();
                switch (test)
                {
                    case "test_write_accepted": break;
                    case "test_write_minus_one_then_feature_report_accepted": d.WriteMode = "-1"; break;
                    case "test_write_minus_one_and_feature_minus_one": d.WriteMode = d.FeatureMode = "-1"; break;
                    case "test_write_minus_one_other_error_no_fallback": d.WriteMode = "-1"; d.ErrorText = "WriteFile: (0x0000001F) A device attached to the system is not functioning."; break;
                    case "test_write_raises_incorrect_function_then_feature_report": d.WriteMode = "raise"; break;
                    case "test_write_raises_other_error_no_fallback": d.WriteMode = "raise"; d.ErrorText = "device disconnected"; break;
                    default: throw new InvalidDataException(sourceTest);
                }
                await Poll(d, [Entry(0x05b7, Cloud3Path, 0xff13, 1)]);
                Assert.Equal(d.WriteMode == "-1" ? (d.FeatureMode == "-1" ? 2 : d.Writes) : 0, d.Errors);
            }
            else if (sourceTest.Contains("AlternateCloud3Receiver", StringComparison.Ordinal))
            {
                switch (test)
                {
                    case "test_other_collections_are_never_opened": await Poll(new(), AlternateEntries()[..2]); break;
                    case "test_disconnected_receiver": await Poll(new() { OpenFails = true }, AlternateEntries()); break;
                    case "test_battery_boundaries": foreach (int value in new[] { 0, 100, 101 }) await Poll(new() { Level = value }, AlternateEntries()); break;
                    case "test_charging_reply_is_read": foreach (int value in new[] { 1, 2 }) await Poll(new() { Level = 48, Charge = value }, AlternateEntries()); break;
                    case "test_selects_vendor_and_keeps_receiver_identity": await Poll(new() { Level = 48, Charge = 0 }, AlternateEntries()); break;
                    default: throw new InvalidDataException(sourceTest);
                }
            }
            else
            {
                switch (test)
                {
                    case "test_the_core_dongle_is_read_on_its_vendor_collection": await Poll(new() { Level = 48, Charge = 0 }, Cloud2CoreEntries()); break;
                    case "test_the_second_mode_alone_keeps_the_shared_icon": await Poll(new() { Level = 48, Charge = 0 }, Cloud2CoreEntries(0x0795)); break;
                    case "test_the_cloud_iii_ids_share_one_icon_too": await Poll(new() { Level = 80, Charge = 0 }, [Entry(0x05b7, Cloud3Path, 0xff13, 1), Entry(0x0c9d, "other-path", 0xff13, 1)]); break;
                    case "test_both_modes_answering_at_once_share_one_icon":
                    case "test_the_charging_reading_wins_when_both_modes_answer":
                        string vendor = Cloud3Path.Replace("05b7", "0995", StringComparison.Ordinal).Replace("col01", "col02", StringComparison.Ordinal);
                        fixture.ByPath[vendor] = new() { Level = 49, Charge = 1 };
                        fixture.ByPath[vendor + "-cable"] = new() { Level = test == "test_both_modes_answering_at_once_share_one_icon" ? 49 : 40, Charge = test == "test_both_modes_answering_at_once_share_one_icon" ? 1 : 0 };
                        await Poll(new(), Cloud2CoreEntries().Concat(Cloud2CoreEntries(0x0795, "-cable")).ToArray()); break;
                    default: throw new InvalidDataException(sourceTest);
                }
            }
            return snapshots;
        }
        if (dialect == Dialect.Cloud3S)
        {
            async Task Run(Dongle? dongle = null, Dictionary<string, object?>[]? entries = null) => await Poll(dongle ?? new() { Level = 62, Charge = 0 }, entries ?? Cloud3SEntries());
            switch (test)
            {
                case "test_cloud_iii_ids_are_not_touched": await Run(entries: Cloud3SEntries(0x05b7)); break;
                case "test_issue_106": await Run(new() { Level = 90, Charge = 0 }); break;
                case "test_output_reports_only_never_feature_reports": var outputOnly = new Dongle { Level = 62, Charge = 0 }; await Run(outputOnly); await Run(outputOnly); break;
                case "test_the_answer_is_read_on_another_collection": await Run(new() { Takes = "ffc0:0202", AnswersOn = "ff13:0001", Level = 55, Charge = 0 }); break;
                case "test_a_refused_write_returns_minus_one_and_the_next_collection_is_tried":
                    foreach (string target in new[] { "ffc0:0202", "170f:0202", "000c:0001" }) { cloud3s = new(fixture, fixture.Clock, fixture); await Run(new() { Takes = target, AnswersOn = target, Level = 62, Charge = 0 }); } break;
                case "test_vendor_pages_first_and_the_collection_is_remembered": var cached = new Dongle { Takes = "ffc0:0202", AnswersOn = "ffc0:0202", Level = 62, Charge = 0 }; await Run(cached); await Run(cached); break;
                case "test_charging_and_fully_charged": foreach (int value in new[] { 0, 1, 2, 7 }) { cloud3s = new(fixture, fixture.Clock, fixture); await Run(new() { Level = 62, Charge = value }); } break;
                case "test_other_reports_before_the_reply_are_skipped":
                    var skipped = new Dongle { Level = 62, Charge = 0 }; skipped.Inbox["ff13:0001"] = new(new[] { Padded([15, 1]), Padded([5, 2]), Padded([12, 0, 0, 0, 0, 4, 1]) }); await Run(skipped); break;
                case "test_a_charging_reply_is_not_taken_for_the_battery":
                    var chargeFirst = new Dongle { Level = 62, Charge = 1 }; chargeFirst.Inbox["ff13:0001"] = new(new[] { Padded([12, 2, 3, 1, 0, 0x48, 1]), Padded([13, 0, 0, 0, 10, 1]) }); await Run(chargeFirst); break;
                default: throw new InvalidDataException(sourceTest);
            }
            return snapshots;
        }
        Assert.Equal("test_no_vendor_collection_writes_nothing", test);
        await Poll(new(), [Entry(0x173f, CorePath.Replace("col03", "col01", StringComparison.Ordinal), 12, 1), Entry(0x173f, CorePath.Replace("col03", "col02", StringComparison.Ordinal), 11, 1)], 0x0951);
        Assert.Empty(fixture.Steps); return snapshots;
    }
    private static byte[] Padded(byte[] prefix) { var result = new byte[64]; prefix.CopyTo(result, 0); return result; }
}
