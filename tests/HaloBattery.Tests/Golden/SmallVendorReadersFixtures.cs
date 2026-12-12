using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

// The named Python source tests, rebuilt literally: infos, replies and fake behaviour come
// from tests/test_hid_battery.py, test_bh_batch2-6.py, test_device_hyperx_haste.py,
// test_device_g321.py, test_waizowl.py and test_nuphy.py at pre-release 761a1f2a.
public static partial class SmallVendorReadersAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);

    private static string SnapshotKey(Snapshot s) =>
        PollKey(s.Steps, JsonSerializer.SerializeToElement(s.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), s.Enumerations);

    private static void Reset(PyFake fake)
    {
        fake.Replies.Clear(); fake.Features.Clear(); fake.Feature = []; fake.FeatureQueue = false; fake.Written = false;
        fake.WriteResult = null; fake.WriteReturnsNone = false; fake.OpenError = null; fake.ReadError = null; fake.ByCommand = null;
    }

    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last();
        var fake = new PyFake(); var snapshots = new List<Snapshot>();
        async Task<IReadOnlyList<DeviceStatus>> Run(IDeviceProvider provider, bool oracle = true)
        {
            fake.Steps.Clear(); fake.Enumerations.Clear();
            var result = await provider.PollAsync();
            Assert.Equal(fake.Opens - fake.FailedOpens, fake.Closes);
            snapshots.Add(new(fake.Steps.ToArray(), result.ToArray(), fake.EnumerationContext(), oracle));
            return result;
        }
        switch (module)
        {
            case "hid_battery": await HidBatteryAsync(); break;
            case "zebronics":
                Assert.Equal("test_poll_reports_unknown_charging", test);
                fake.Entries = [Entry(("path", "z"u8.ToArray()), ("product_id", 0xFC0A), ("usage_page", 0xFF02), ("usage", 2), ("feature_report_byte_length", 8))];
                fake.Feature = [6, 0, 2, 0, 0, 75, 0, 0];
                var zebronics = Assert.Single(await Run(new GenericHidProtocolProvider("zebronics", fake, fake.Clock, fake)));
                Assert.Equal((75, false), (zebronics.Level, zebronics.ChargingKnown));
                break;
            case "pressplay":
            {
                Assert.Equal("test_poll", test);
                fake.ReadNeedsWrite = true;
                fake.Entries = [Entry(("path", "p"u8.ToArray()), ("product_id", 0x6434), ("usage_page", 0xFFB2), ("usage", 1), ("input_report_byte_length", 64), ("output_report_byte_length", 64))];
                var reply = new byte[64]; reply[0] = 0x06; reply[1] = 0x05; reply[2] = 0x26; reply[13] = 64;
                fake.Replies.Enqueue(reply);
                var found = Assert.Single(await Run(new GenericHidProtocolProvider("pressplay", fake, fake.Clock, fake)));
                Assert.Equal((64, false), (found.Level, found.ChargingKnown));
                break;
            }
            case "semico":
            {
                Assert.Equal("test_asleep_keeps_last_reading_greyed", test);
                fake.ReadNeedsWrite = true;
                var infos = new[] { Entry(("path", "k"u8.ToArray()), ("product_id", 0x8FFF), ("interface_number", 0), ("usage_page", 0xFF02), ("usage", 2), ("input_report_byte_length", 65), ("output_report_byte_length", 65)) };
                var provider = new SemicoProvider(fake, fake.Clock, fake);
                byte[] Status(byte level, byte online) { var b = new byte[65]; new byte[] { 0xAA, 0x55, 0xCC, 0x33, 0x0E, level, online }.CopyTo(b, 0); return b; }
                // The first two polls read time.time(): the exporter keeps only the last one.
                Reset(fake); fake.Entries = infos; fake.Replies.Enqueue(Status(70, 1)); await Run(provider, false);
                Reset(fake); fake.Entries = infos; fake.Replies.Enqueue(Status(0, 0));
                var asleep = Assert.Single(await Run(provider, false));
                Assert.Equal((70, false, true, false), (asleep.Level, asleep.Online, asleep.WakeOnInput, asleep.ChargingKnown));
                Reset(fake); fake.Entries = [];
                Assert.Empty(await Run(provider));
                break;
            }
            case "maono":
            {
                Assert.Equal("test_silence_or_refused_write_is_offline", test);
                fake.Entries = [Entry(("path", "m"u8.ToArray()), ("product_id", 0x040E), ("interface_number", 3), ("usage_page", 0x000C), ("usage", 1))];
                // FakeHid() with TIMEOUT_S patched: a wall-clock read loop, not exported.
                var silent = Assert.Single(await Run(new MaonoProvider(fake, fake.Clock, fake), false));
                Assert.Equal((null, false, false), (silent.Level, silent.Online, silent.ChargingKnown));
                Reset(fake); fake.Replies.Enqueue([]); fake.Replies.Enqueue(MaonoReply(41)); fake.WriteResult = -1;
                var refused = Assert.Single(await Run(new MaonoProvider(fake, fake.Clock, fake)));
                Assert.Equal((null, false), (refused.Level, refused.Online));
                break;
            }
            case "roccat":
            {
                var infos = Entry(("path", "r"u8.ToArray()), ("product_id", 0x3A3F), ("interface_number", 0), ("usage_page", 0xFF00), ("usage", 1), ("input_report_byte_length", 64), ("output_report_byte_length", 64));
                if (test == "test_other_collections_are_not_opened")
                {
                    fake.HidDeviceMock = true;
                    fake.Entries = [With(infos, ("usage_page", 0x000C)), With(infos, ("product_id", 0x3A40))];
                    Assert.Empty(await Run(new RoccatProvider(fake, fake.Clock, fake)));
                    break;
                }
                Assert.Equal("test_silence_or_refused_write_is_offline", test);
                fake.Entries = [infos];
                var silent = Assert.Single(await Run(new RoccatProvider(fake, fake.Clock, fake), false));
                Assert.Equal((null, false), (silent.Level, silent.Online));
                Reset(fake); fake.Replies.Enqueue([]); fake.Replies.Enqueue(RoccatReply(3920)); fake.WriteResult = -1;
                var refused = Assert.Single(await Run(new RoccatProvider(fake, fake.Clock, fake)));
                Assert.Equal((null, false), (refused.Level, refused.Online));
                break;
            }
            case "mchose_v9pro2":
            {
                var infos = Entry(("path", "m"u8.ToArray()), ("product_id", 0x6011), ("usage_page", 0xFF07), ("usage", 0x0222));
                if (test == "test_poll")
                {
                    fake.Entries = [With(infos, ("input_report_byte_length", 64), ("output_report_byte_length", 64))];
                    fake.Replies.Enqueue([]); fake.Replies.Enqueue(MchoseReply([1, 0x80 | 88, 0]));
                    var found = Assert.Single(await Run(new MchoseV9Pro2Provider(fake, fake)));
                    Assert.Equal((88, true), (found.Level, found.Charging));
                    break;
                }
                Assert.Equal("test_poll_off_and_refused_write", test);
                fake.Entries = [infos];
                fake.Replies.Enqueue([]); fake.Replies.Enqueue(MchoseReply([0, 0, 0]));
                var off = Assert.Single(await Run(new MchoseV9Pro2Provider(fake, fake)));
                Assert.Equal((null, false), (off.Level, off.Online));
                Reset(fake); fake.Replies.Enqueue([]); fake.Replies.Enqueue(MchoseReply([1, 50, 0])); fake.WriteResult = -1;
                var provider = new MchoseV9Pro2Provider(fake, fake);
                Assert.Empty(await Run(provider));
                Assert.Contains(provider.Diagnostics, line => line.Contains("write refused", StringComparison.Ordinal));
                Assert.Single(fake.Replies);
                break;
            }
            case "vgn":
            {
                var infos = Entry(("path", "v"u8.ToArray()), ("product_id", 0x10BB), ("usage_page", 0x000C), ("usage", 0x0001));
                if (test == "test_poll")
                {
                    fake.Entries = [With(infos, ("input_report_byte_length", 32), ("output_report_byte_length", 64))];
                    fake.Replies.Enqueue([]); fake.Replies.Enqueue([0x55, 0x65, 64]);
                    var found = Assert.Single(await Run(new VgnProvider(fake, fake)));
                    Assert.Equal((64, false, false), (found.Level, found.ChargingKnown, found.Charging));
                    break;
                }
                Assert.Equal("test_garbage_and_refused_write", test);
                fake.Entries = [infos];
                fake.Replies.Enqueue([]); fake.Replies.Enqueue([0x55, 0x65, 64]); fake.WriteResult = -1;
                Assert.Empty(await Run(new VgnProvider(fake, fake)));
                Reset(fake); fake.Replies.Enqueue([0x55, 0x66, 9]);
                Assert.Empty(await Run(new VgnProvider(fake, fake)));
                Reset(fake); fake.Entries = [With(infos, ("product_id", 0x10BC)), With(infos, ("usage_page", 0xFF00))];
                fake.Replies.Enqueue([]); fake.Replies.Enqueue([0x55, 0x65, 64]);
                Assert.Empty(await Run(new VgnProvider(fake, fake)));
                break;
            }
            case "pslink": await PsLinkAsync(); break;
            case "hyperx_haste":
            {
                Assert.Equal("test_another_collection_or_pid_is_not_opened", test);
                Dictionary<string, object?> HasteEntry(int pid = HyperXHasteProvider.ReceiverPid, int page = HyperXHasteProvider.UsagePage, int usage = HyperXHasteProvider.Usage, int outLength = 65) =>
                    Entry(("vendor_id", 0x03F0), ("product_id", pid), ("interface_number", 2), ("usage_page", page), ("usage", usage),
                        ("output_report_byte_length", outLength), ("input_report_byte_length", outLength), ("path", "haste"u8.ToArray()), ("product_string", "HyperX Pulsefire Haste Wireless"));
                var provider = new HyperXHasteProvider(fake, fake.Clock, info => fake.Get(info.Path));
                foreach (var infos in new[] { HasteEntry(page: 0xFF13, usage: 0x0001), HasteEntry(pid: 0x0F98), HasteEntry(outLength: 64) })
                {
                    Reset(fake); fake.Entries = [infos];
                    Assert.Empty(await Run(provider));
                    Assert.DoesNotContain(fake.Steps, step => step.Op == "write");
                }
                break;
            }
            case "logitech_g321": await G321Async(); break;
            case "waizowl": await WaizowlAsync(); break;
            default: throw new InvalidDataException(module + "." + sourceTest);
        }
        return snapshots;

        async Task HidBatteryAsync()
        {
            // FakeHidp.read records (path, vendor_id) and answers from the test's readings dict.
            Dictionary<string, object?> Device(int page = 0x06, int usage = 0x20) =>
                Entry(("path", "p1"u8.ToArray()), ("usage_page", page), ("usage", usage), ("vendor_id", 0x05AC), ("product_id", 0x0265), ("product_string", "Magic Mouse"));
            var provider = new HidBatteryProvider(fake, fake);
            fake.HidDeviceMock = true;
            fake.HidpRead = (_, _) => null;
            switch (test)
            {
                case "test_standard_hid_fallback_skips_the_receiver":
                    fake.Entries = [Entry(("path", "m"u8.ToArray()), ("usage_page", 0x06), ("usage", 0x20), ("vendor_id", 0x352F), ("product_id", 0x040E), ("product_string", "PD200W"))];
                    Assert.Empty(await Run(provider)); Assert.Empty(fake.Steps); break;
                case "test_a_non_battery_collection_is_never_opened":
                    fake.Entries = [Device(0xFF42, 0x01), Device(0x0D, 0x02), Device(0x84, 0x04)];
                    Assert.Empty(await Run(provider)); Assert.Empty(fake.Steps); break;
                case "test_a_device_that_does_not_answer_is_skipped":
                    fake.Entries = [Device()];
                    Assert.Empty(await Run(provider)); break;
                case "test_nothing_is_read_off_windows_or_without_hid_dll":
                    fake.HidpAvailable = false; fake.Entries = [Device()];
                    Assert.Empty(await Run(provider)); Assert.Empty(fake.Steps); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }

        async Task PsLinkAsync()
        {
            static byte[] Reply(byte reportId, byte[] payload) { var b = new byte[64]; b[0] = reportId; payload.CopyTo(b, 1); return b; }
            byte[] LevelsReply(byte levels) { var b = Reply(PsLinkProvider.StatusId, []); b[PsLinkProvider.LevelsAt] = levels; return b; }
            fake.Entries = [Entry(("path", "p"u8.ToArray()), ("product_id", 0x0ECC), ("interface_number", 3), ("usage_page", 0xFF01), ("usage", 0x20), ("feature_report_byte_length", 64))];
            fake.FeatureQueue = true;
            void Queue(params byte[][] features) { foreach (var feature in features) fake.Features.Enqueue(feature); }
            switch (test)
            {
                case "test_poll":
                {
                    Queue(Reply(PsLinkProvider.LinkId, [1]), Reply(PsLinkProvider.NameId, Encoding.ASCII.GetBytes("PULSE Explore")), LevelsReply(0xAE));
                    var found = Assert.Single(await Run(new PsLinkProvider(fake, fake)));
                    Assert.Equal((67, false, ""), (found.Level, found.ChargingKnown, found.Approx));
                    break;
                }
                case "test_poll_name_with_trailing_bytes":
                    Queue(Reply(PsLinkProvider.LinkId, [1]), Reply(PsLinkProvider.NameId, Encoding.ASCII.GetBytes("PULSE Explore\0\u0001Q7")), LevelsReply(0xFF));
                    Assert.Equal(100, Assert.Single(await Run(new PsLinkProvider(fake, fake))).Level);
                    break;
                case "test_elite_does_not_need_earbud_report":
                {
                    Queue(Reply(PsLinkProvider.LinkId, [1, 0, 0x0F]), Reply(PsLinkProvider.NameId, Encoding.ASCII.GetBytes("PULSE Elite")));
                    var found = Assert.Single(await Run(new PsLinkProvider(fake, fake)));
                    Assert.Equal((PsLinkProvider.EliteKey, 100, false), (found.Key, found.Level, found.ChargingKnown));
                    Assert.False(fake.Written);
                    break;
                }
                case "test_elite_keeps_its_identity_on_disconnect":
                {
                    Queue(Reply(PsLinkProvider.LinkId, [1, 0, 9]), Reply(PsLinkProvider.NameId, Encoding.ASCII.GetBytes("PULSE Elite")), Reply(PsLinkProvider.LinkId, [0]));
                    var provider = new PsLinkProvider(fake, fake);
                    var online = Assert.Single(await Run(provider));
                    var offline = Assert.Single(await Run(provider));
                    Assert.Empty(await Run(provider));
                    Assert.Equal((PsLinkProvider.EliteKey, 60), (online.Key, online.Level));
                    Assert.Equal((PsLinkProvider.EliteKey, null, false, false), (offline.Key, offline.Level, offline.Online, offline.ChargingKnown));
                    break;
                }
                case "test_earbuds_off_is_offline":
                {
                    Queue(Reply(PsLinkProvider.LinkId, [0]));
                    var found = Assert.Single(await Run(new PsLinkProvider(fake, fake)));
                    Assert.Equal((null, false), (found.Level, found.Online));
                    break;
                }
                default: throw new InvalidDataException(sourceTest);
            }
        }

        async Task G321Async()
        {
            byte[] path = Encoding.ASCII.GetBytes(@"\\?\hid#vid_046d&pid_0b39&mi_03&col02#test");
            Dictionary<string, object?> G321Entry(int iface = LogitechG321Provider.Interface, int page = LogitechG321Provider.Page, int usage = LogitechG321Provider.UsageId) =>
                Entry(("path", path), ("product_id", 0x0B39), ("interface_number", iface), ("usage_page", page), ("usage", usage),
                    ("input_report_byte_length", 61), ("feature_report_byte_length", 67), ("product_string", "G321 LIGHTSPEED"));
            byte[] G321Reply(byte level)
            {
                var frame = new byte[61]; new byte[] { 0x27, 0x2B, 0x00, 0x0B, 0, 0, 0, 0, 0, 0, 1, 1, 1, 0, 0x4D }.CopyTo(frame, 0);
                frame[LogitechG321Provider.PercentAt] = level; return frame;
            }
            async Task ReadError()
            {
                // dev.send_feature_report = mock.Mock(side_effect=OSError(...))
                Reset(fake); fake.Entries = [G321Entry()]; fake.UntracedSendFeatureError = "OSError";
                var found = Assert.Single(await Run(new LogitechG321Provider(fake, fake.Clock, fake)));
                Assert.Equal((null, false), (found.Level, found.Online));
                fake.UntracedSendFeatureError = null;
            }
            switch (test)
            {
                case "test_a_receiver_without_the_collection_says_why":
                {
                    fake.Entries = [G321Entry(0, 0x000C, 1)];
                    var provider = new LogitechG321Provider(fake, fake.Clock, fake);
                    Assert.Empty(await Run(provider)); Assert.Equal(0, fake.Opens);
                    var line = Assert.Single(provider.Diagnostics);
                    Assert.Contains("present but no ff00:0212", line); Assert.Contains("if=0 000c:0001", line);
                    break;
                }
                case "test_no_receiver_means_no_status":
                    fake.Entries = [];
                    Assert.Empty(await Run(new LogitechG321Provider(fake, fake.Clock, fake)));
                    break;
                case "test_a_read_error_does_not_escape": await ReadError(); break;
                case "test_a_poll_test_leaves_no_fake_receiver_behind":
                {
                    // PollTests.test_the_g321_is_read_with_one_feature_report stores time.time(),
                    // so the exporter drops it; then PollTests.test_a_read_error_does_not_escape.
                    Reset(fake); fake.Entries = [G321Entry()]; fake.Replies.Enqueue(G321Reply(77));
                    Assert.Equal(77, Assert.Single(await Run(new LogitechG321Provider(fake, fake.Clock, fake), false)).Level);
                    await ReadError();
                    break;
                }
                default: throw new InvalidDataException(sourceTest);
            }
        }

        async Task WaizowlAsync()
        {
            static byte[] Framed(params byte[] head)
            {
                var body = new byte[64]; head.CopyTo(body, 0); int sum = 0;
                for (int index = 0; index < 63; index++) sum += body[index];
                body[63] = (byte)((0xA1 - sum) & 0xFF); return body;
            }
            byte[] dongleAwake = Framed(0x01, 0x00, 0x8C, 0x01, 0x0A, 0x15, 0x19, 0x28, 0x07, 0x06, 0x01, 0xF5, 0x07);
            byte[] notify46 = Framed(0x41, 0x00, 0x8C, 0x01, 0x00, 0x00, 0x2E, 0x00, 0x01, 0x03, 0x06);
            Dictionary<string, object?>[] Entries(int vid = 0x1915, int pid = 0x0728) =>
                new[] { (3, 0xFF0A, 0x0001), (2, 0x000C, 0x0001), (2, 0x0001, 0x0080), (1, 0x0001, 0x0006), (0, 0x0001, 0x0002) }
                    .Select(s => Entry(("vendor_id", vid), ("product_id", pid), ("interface_number", s.Item1), ("usage_page", s.Item2), ("usage", s.Item3),
                        ("path", Encoding.ASCII.GetBytes($"ogm-{s.Item1}-{s.Item2:x4}")), ("product_string", "OGM 8K"))).ToArray();
            WaizowlProvider Provider(Dictionary<string, object?>[] entries, Dictionary<byte, Queue<byte[]>>? replies = null)
            {
                // FakeReceiver(replies) and enumerate=lambda vid=0: [e for e in ents if e["vendor_id"] == vid]
                Reset(fake); fake.ByCommand = replies ?? [];
                fake.Enumerator = vid => entries.Where(e => (int)e["vendor_id"]! == vid).ToArray();
                return new WaizowlProvider(fake, fake.Clock);
            }
            Dictionary<byte, Queue<byte[]>> Replies() => new() { [0x01] = new([dongleAwake]), [0x41] = new([notify46]) };
            switch (test)
            {
                case "test_only_the_validated_collection_is_written":
                    foreach (var change in new (string, object?)[] { ("usage_page", 0xFF00), ("usage", 2), ("usage_page", null) })
                    {
                        var provider = Provider(Entries().Select(e => With(e, change)).ToArray(), Replies());
                        Assert.Empty(await Run(provider)); Assert.DoesNotContain(fake.Steps, step => step.Op == "write");
                    }
                    break;
                case "test_a_refused_or_short_write_reads_nothing":
                    foreach (int? result in new int?[] { -1, 0, 64, null })
                    {
                        var provider = Provider(Entries(), Replies());
                        fake.WriteResult = result; fake.WriteReturnsNone = result is null;
                        var found = Assert.Single(await Run(provider));
                        Assert.Equal((null, false), (found.Level, found.Online));
                        Assert.DoesNotContain(fake.Steps, step => step.Op == "read");
                    }
                    break;
                case "test_device_disappears_mid_poll":
                {
                    // fail_read raises inside the read loop: the exporter keeps the fail_open poll only.
                    var reading = Provider(Entries()); fake.ReadError = "OSError";
                    Assert.False(Assert.Single(await Run(reading, false)).Online);
                    var opening = Provider(Entries()); fake.OpenError = "OSError";
                    Assert.False(Assert.Single(await Run(opening)).Online);
                    break;
                }
                case "test_other_ids_are_left_alone":
                {
                    var replies = Replies();
                    Assert.Empty(await Run(Provider(Entries(pid: 0x0729), replies)));
                    Assert.Empty(await Run(Provider(Entries(vid: 0x1916), replies)));
                    Assert.DoesNotContain(fake.Steps, step => step.Op == "write");
                    break;
                }
                default: throw new InvalidDataException(sourceTest);
            }
        }
    }

    private static IEnumerable<string> Halo96Scenario(string sourceTest)
    {
        var keys = new List<string>();
        NuphyHalo96Frame frame = new();
        object? Consume(int usage, double now)
        {
            byte[] report = [0x03, (byte)(usage & 0xFF), (byte)(usage >> 8)];
            var result = frame.Consume(report, now);
            object? value = result is { } r ? Tuple(r.Level, r.Charging) : null;
            keys.Add(ConsumeKey(report, now, JsonSerializer.SerializeToElement(value)));
            return value;
        }
        object? Feed(params int[] usages)
        {
            frame = new(); object? output = null; double now = 0.0;
            foreach (int usage in usages) { output = Consume(usage, now); now += 0.05; }
            return output;
        }
        switch (sourceTest.Split('.').Last())
        {
            case "test_digits_without_charging": Assert.NotNull(Feed(0x07, 0x08 + 5, 0x10 + 9, 0x00)); break;
            case "test_charging_prefix": Assert.NotNull(Feed(0x0F, 0x07, 0x08 + 6, 0x10 + 4, 0x00)); break;
            case "test_incomplete_frame_is_ignored": Assert.Null(Feed(0x07, 0x08 + 5)); break;
            case "test_old_prefix_does_not_charge":
                frame = new();
                Consume(0x0F, 0.0); Consume(0x07, 1.0); Consume(0x08 + 5, 1.05); Consume(0x10 + 0, 1.10);
                Assert.NotNull(Consume(0x00, 1.15));
                break;
            default: throw new InvalidDataException(sourceTest);
        }
        return keys;
    }

    // test_bh_batch6.maono_reply / roccat_reply and test_bh_batch5.mchose_reply.
    private static byte[] MaonoReply(byte value)
    {
        var b = new byte[11]; b[0] = 0xC4; b[1] = 11; b[4] = 0x04; b[5] = 0x42; b[6] = 0x00; b[7] = value; b[8] = 0x00;
        int check = MaonoProvider.Checksum(b.AsSpan(0, 9)); b[9] = (byte)(check & 0xFF); b[10] = (byte)(check >> 8); return b;
    }
    private static byte[] RoccatReply(int mv, bool charging = false)
    {
        var b = new byte[64]; new byte[] { 0x8A, 0x83, 0x06, 0x02 }.CopyTo(b, 0); b[4] = 4; b[5] = 0;
        b[6] = (byte)(mv & 0xFF); b[7] = (byte)(mv >> 8); b[8] = (byte)(mv & 0xFF); b[9] = (byte)(mv >> 8); b[10] = charging ? (byte)1 : (byte)0; return b;
    }
    private static byte[] MchoseReply(int[] body, bool notify = false)
    {
        var f = new List<int> { 0xAA, 0x01, 0x01, 1 + body.Length, 0x00, notify ? 0x04 : 0x01, notify ? 0x22 : 0x0B };
        f.AddRange(body);
        int check = f[2] ^ f[3] ^ f[4] ^ f[5];
        for (int index = 0; index < f[3]; index++) check ^= f[6 + index];
        var b = new List<int> { 0x55 }; b.AddRange(f); b.Add(check);
        return b.Concat(Enumerable.Repeat(0, 64 - b.Count)).Select(v => (byte)v).ToArray();
    }
}
