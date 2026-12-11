using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class SingleModelReadersAdapters
{
    /// <summary>Rebuilds one Python test whose poll observations are in the corpus and returns a
    /// snapshot per poll, in source order. Fixture values are the test's own (cited per test).</summary>
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last();
        return module switch
        {
            "alienware_aw920h" => await AlienwareAsync(test),
            "atk_n9" => await AtkN9Async(test),
            "aula_a7pro" => await AulaAsync(test),
            "compx_mice" => await CompxMiceAsync(test),
            "endorfy" => await EndorfyAsync(test),
            "evision" => await EvisionAsync(test),
            _ => throw new InvalidDataException(module + ": " + sourceTest)
        };
    }

    private static Dictionary<string, object?> Entry(string path, params (string Key, object? Value)[] fields)
    {
        var row = new Dictionary<string, object?> { ["path"] = EncodedBytes(Encoding.ASCII.GetBytes(path)) };
        foreach (var (key, value) in fields) row[key] = value;
        return row;
    }
    private static async Task<IReadOnlyList<DeviceStatus>> PollAsync(Rig rig, IDeviceProvider provider, List<Snapshot> snapshots, bool oracle = true)
    {
        rig.Steps.Clear(); rig.FirstEnumeration = null;
        var result = await provider.PollAsync();
        snapshots.Add(new(rig.Steps.ToArray(), result.Select(VendorWaveOneAdapters.Status).ToArray(), rig.FirstEnumeration, oracle));
        return result;
    }

    // tests/test_bh_batch4.py AlienwareTest: hid.device returns one FakeHid, hidlist.enumerate the
    // infos for any VID, time.monotonic reads clock[0] and time.sleep advances it.
    private static async Task<IReadOnlyList<Snapshot>> AlienwareAsync(string test)
    {
        Assert.Equal("test_silent_headset_keeps_last_reading_then_drops", test);
        var rig = new Rig(); var snapshots = new List<Snapshot>(); rig.Clock.SleepAdvances = true;
        var infos = new[] { Entry("w", ("product_id", 0xa515), ("interface_number", 5), ("usage_page", 0xff13), ("usage", 1), ("input_report_byte_length", 62), ("output_report_byte_length", 62)) };
        rig.Rows = _ => infos;
        var provider = new AlienwareAw920hProvider(rig, rig.Clock, rig, rig, () => rig.Clock.Now);
        Task<IReadOnlyList<DeviceStatus>> Poll(FakeHid fake) { rig.NextDevice = () => fake; return PollAsync(rig, provider, snapshots); }
        static byte[] Reply(int level, bool charging)
        {   // alienware_reply(level, charging)
            var b = new byte[62]; b[0] = 0x07; b[1] = 0xc0; b[2] = 0x0a; b[3] = 0x09; b[5] = 1; b[6] = (byte)level; b[7] = charging ? (byte)1 : (byte)0;
            b[9] = 0x1c; b[10] = 0x10; b[11] = (byte)level; b[12] = 0x02; for (int i = 3; i < 13; i++) b[13] ^= b[i]; return b;
        }
        var fresh = Assert.Single(await Poll(new FakeHid([Reply(70, true)], readSize: "size", readTimeout: "timeout")));
        Assert.False(fresh.PollingStale);
        rig.Clock.Now += 30;
        var held = Assert.Single(await Poll(new FakeHid(readSize: "size", readTimeout: "timeout")));
        Assert.Equal((70, true, false, false), (held.Level!.Value, held.PollingStale, held.Charging, held.ChargingKnown));
        rig.Clock.Now += AlienwareAw920hProvider.HoldSeconds;
        Assert.Empty(await Poll(new FakeHid(readSize: "size", readTimeout: "timeout")));
        return snapshots;
    }

    // tests/test_bh_batch4.py AulaTest.test_a700_is_not_claimed.
    private static async Task<IReadOnlyList<Snapshot>> AulaAsync(string test)
    {
        Assert.Equal("test_a700_is_not_claimed", test);
        var rig = new Rig(); var snapshots = new List<Snapshot>();
        var infos = new[] { Entry("u", ("product_id", 1), ("product_string", "AULA-A700"), ("interface_number", 0), ("usage_page", 0xff90), ("usage", 1), ("input_report_byte_length", 64), ("output_report_byte_length", 64)) };
        rig.Rows = _ => infos; rig.NextDevice = () => new FakeHid();
        Assert.Empty(await PollAsync(rig, new AulaA7ProProvider(rig, rig.Clock, rig), snapshots));
        Assert.Empty(rig.Steps);
        return snapshots;
    }

    // tests/test_device_endorfy.py PollTest: entries(pid, iface=3, 62/62) behind a mocked enumerate.
    private static async Task<IReadOnlyList<Snapshot>> EndorfyAsync(string test)
    {
        var rig = new Rig(); var snapshots = new List<Snapshot>();
        Dictionary<string, object?> Viro(int pid = EndorfyProvider.ProductId, int page = 0xff13) =>
            Entry("viro", ("product_id", pid), ("interface_number", 3), ("usage_page", page), ("usage", 1), ("input_report_byte_length", 62), ("output_report_byte_length", 62));
        var infos = test switch
        {
            "test_another_device_on_the_vendor_id_is_left_alone" => new[] { Viro(pid: 0x00bb) },
            "test_another_collection_is_not_opened" => [Viro(page: 0xff00)],
            _ => throw new InvalidDataException(test)
        };
        rig.Rows = _ => infos; rig.NextDevice = () => new FakeHid();
        Assert.Empty(await PollAsync(rig, new EndorfyProvider(rig, rig.Clock, rig.Lengths), snapshots));
        Assert.Empty(rig.Steps);
        return snapshots;
    }

    // tests/test_redragon_atk_n9.py AtkN9Tests: comports() returns SimpleNamespace ports (no dicts,
    // so no enumeration is recorded); serial.Serial returns the FakePort.
    private static async Task<IReadOnlyList<Snapshot>> AtkN9Async(string test)
    {
        var serial = new SerialRig(); var snapshots = new List<Snapshot>();
        var provider = new AtkN9Provider(serial, new SourceClock());
        var com3 = new AtkN9SerialPort("COM3", AtkN9Provider.VendorId, AtkN9Provider.ProductId, "unit");
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle = true)
        {
            serial.Steps.Clear();
            var result = await provider.PollAsync();
            snapshots.Add(new(serial.Steps.ToArray(), result.Select(VendorWaveOneAdapters.Status).ToArray(), null, oracle));
            return result;
        }
        switch (test)
        {
            case "test_unplug_during_query_closes_port":
            {
                var port = new FakePort(fail: true); serial.PortList = [com3]; serial.Opened.Enqueue(port);
                Assert.Empty(await Poll()); Assert.True(port.Closed);
                Assert.Equal(("COM3", 9600, 100, 500), Assert.Single(serial.Opens));
                break;
            }
            case "test_unrelated_device_is_never_opened":
                serial.PortList = [com3 with { Pid = 0x1204 }]; serial.Opened.Enqueue(new FakePort());
                Assert.Empty(await Poll()); Assert.Empty(serial.Opens);
                break;
            case "test_power_cycle_recovers_with_same_identity":
            {
                // The first three polls read real time.monotonic in _query, so the exporter
                // rejected them; they still run here, without a golden oracle.
                serial.PortList = [com3];
                foreach (var port in new[] { new FakePort(), new FakePort(connected: 0), new FakePort(battery: 49) }) serial.Opened.Enqueue(port);
                var readings = new List<DeviceStatus>();
                for (int i = 0; i < 3; i++) readings.Add(Assert.Single(await Poll(oracle: false)));
                Assert.Equal(new[] { true, false, true }, readings.Select(s => s.Online));
                Assert.Equal(new int?[] { 50, null, 49 }, readings.Select(s => s.Level));
                Assert.Single(readings.Select(s => s.Key).Distinct());
                Assert.Equal(AtkN9Provider.Refresh, provider.RefreshInterval);
                serial.PortList = [];
                Assert.Empty(await Poll());
                Assert.Null(provider.RefreshInterval);
                break;
            }
            default: throw new InvalidDataException(test);
        }
        return snapshots;
    }

    // tests/test_device_compx_mice.py PollTest: one provider per test, time.monotonic adds 0.2
    // per call, enumerate returns list(infos) for any VID, hid.device() walks the given fakes.
    private static async Task<IReadOnlyList<Snapshot>> CompxMiceAsync(string test)
    {
        var rig = new Rig(); var snapshots = new List<Snapshot>(); rig.Clock.Step = 0.2;
        var provider = new CompxMiceProvider(rig, rig.Clock, rig.Lengths);
        static Dictionary<string, object?>[] Entries(int pid, bool feature = true)
        {
            string path = $"p-{pid:x4}-{(feature ? "True" : "False")}";
            (string, object?)[] Base(int page, int usage) => [("vendor_id", (int)CompxMiceProvider.VendorId), ("product_id", pid), ("interface_number", 1), ("product_string", "2.4G Receiver"), ("usage_page", page), ("usage", usage)];
            if (feature)
                return [Entry(path, [.. Base(0xff02, 2), ("feature_report_byte_length", 17)]), Entry("rep", [.. Base(0xff01, 0), ("input_report_byte_length", 17)])];
            return [Entry(path, [.. Base(0xff02, 2), ("input_report_byte_length", 17), ("output_report_byte_length", 17)])];
        }
        static byte[] Reply09(int level = 63, int charging = 0) { var r = new byte[17]; r[0] = 0x09; r[1] = 0x04; r[6] = (byte)level; r[7] = (byte)charging; return r; }
        static byte[] Reply08(int level = 71, int charging = 1)
        {
            var r = new byte[17]; r[0] = 0x08; r[1] = 0x04; r[6] = (byte)level; r[7] = (byte)charging; r[8] = 0x0f; r[9] = 0xa0;
            int sum = 0; for (int i = 0; i < 16; i++) sum += r[i]; r[16] = (byte)((0x55 - sum) & 0xff); return r;
        }
        Task<IReadOnlyList<DeviceStatus>> Poll(Dictionary<string, object?>[] infos, params FakeHid[] devices)
        {
            var queue = new Queue<FakeHid>(devices); rig.Rows = _ => infos.ToArray(); rig.NextDevice = queue.Dequeue;
            return PollAsync(rig, provider, snapshots);
        }
        var zenith = Entries(CompxMiceProvider.ZenithReceiverPid, feature: false);
        switch (test)
        {
            case "test_the_sharkoon_is_read_through_its_feature_report":
            {
                FakeHid cmd = new(), rep = new([Reply09(63, 0)]);
                var s = Assert.Single(await Poll(Entries(CompxMiceProvider.SharkoonPid), cmd, rep));
                Assert.Equal(("compx:1125", "Sharkoon Skiller SGM50W", 63, false), (s.Key, s.Name, s.Level!.Value, s.Charging));
                Assert.Equal(new byte[] { 0x08, 0x04 }, cmd.SentFeature[0][..2]); Assert.Equal(17, cmd.SentFeature[0].Length);
                break;
            }
            case "test_the_zenith_reply_must_carry_the_sum":
            {
                var dev = new FakeHid([Reply08(71, 1)]);
                var s = Assert.Single(await Poll(zenith, dev));
                Assert.Equal(("compx:zenith", "Zenith Pro", 71, true), (s.Key, s.Name, s.Level!.Value, s.Charging));
                var bad = Reply08(); bad[16] ^= 1;
                provider.ForgetLastReadings();   // self.provider._last.clear()
                Assert.Empty(await Poll(zenith, new FakeHid([bad])));
                break;
            }
            case "test_the_zenith_cable_wins_and_is_read_once":
            {
                FakeHid cable = new([Reply08(80, 1)]), receiver = new([Reply08(75, 0)]);
                var s = Assert.Single(await Poll([.. Entries(CompxMiceProvider.ZenithCablePid, feature: false), .. zenith], cable, receiver));
                Assert.Equal((80, true), (s.Level!.Value, s.Charging)); Assert.Empty(receiver.Sent);
                break;
            }
            case "test_ambiguous_collections_are_not_opened":
                Assert.Empty(await Poll([.. Entries(CompxMiceProvider.SharkoonPid), .. Entries(CompxMiceProvider.SharkoonPid)], new FakeHid(), new FakeHid([Reply09()])));
                break;
            case "test_another_pid_is_left_alone":
                Assert.Empty(await Poll(Entries(0x1074), new FakeHid()));
                break;
            case "test_silence_keeps_the_last_level_greyed":
            {
                var first = Assert.Single(await Poll(zenith, new FakeHid([Reply08(64, 0)])));
                Assert.Equal((64, true), (first.Level!.Value, first.Online));
                var late = Assert.Single(await Poll(zenith, new FakeHid()));
                Assert.Equal((64, false), (late.Level!.Value, late.Online));
                rig.Clock.Now += CompxMiceProvider.AsleepKeepSeconds + 1;
                Assert.Empty(await Poll(zenith, new FakeHid()));
                break;
            }
            default: throw new InvalidDataException(test);
        }
        return snapshots;
    }

    // tests/test_device_evision.py PollTest: time.monotonic adds 0.2 per call, sleep is a no-op,
    // enumerate filters the entries by vendor_id, hid.device returns the test's FakeDevice.
    private static async Task<IReadOnlyList<Snapshot>> EvisionAsync(string test)
    {
        var rig = new Rig(); var snapshots = new List<Snapshot>(); rig.Clock.Step = 0.2;
        static Dictionary<string, object?> E(int vid, int pid, int iface = 1, int inLen = 64, int outLen = 64, int page = 0xff1c, int usage = 0x0092) =>
            Entry($"path-{vid:x4}-{pid:x4}", ("vendor_id", vid), ("product_id", pid), ("interface_number", iface), ("usage_page", page), ("usage", usage),
                ("input_report_byte_length", inLen), ("output_report_byte_length", outLen), ("product_string", "receiver"));
        static byte[] SeqReply(int sequence, int level = 97, int state = 0)
        { var r = new byte[64]; r[0] = 0x04; r[1] = (byte)(sequence & 0xff); r[2] = (byte)((sequence >> 8) & 0xff); r[3] = 0x1a; r[4] = 0x02; r[8] = (byte)level; r[9] = (byte)state; return r; }
        static byte[] SumReply(int level = 74, int state = 1) { var r = new byte[64]; r[0] = 0x04; r[3] = 0x1a; r[8] = (byte)level; r[9] = (byte)state; return r; }
        void Use(params Dictionary<string, object?>[] infos) => rig.Rows = vid => infos.Where(e => (int)e["vendor_id"]! == vid).ToArray();
        Task<IReadOnlyList<DeviceStatus>> Poll(Dictionary<string, object?> info, FakeHid dev)
        { Use(info); rig.NextDevice = () => dev; return PollAsync(rig, new EvisionProvider(rig, rig.Clock, rig.Lengths), snapshots); }
        switch (test)
        {
            case "test_the_redragon_receiver_is_named_as_a_mouse":
            {
                var dev = new FakeHid([SeqReply(1, 97, 0)]);
                var s = Assert.Single(await Poll(E(0x320f, 0x226f, iface: 0, inLen: 32, outLen: 32), dev));
                Assert.Equal(("evision:320f:226f", "Redragon wireless mouse", 97, false, "mouse"), (s.Key, s.Name, s.Level!.Value, s.Charging, s.Kind));
                Assert.Equal(new byte[] { 0x04, 0x01, 0x00, 0x1a, 0x02 }, dev.Sent[0][..5]); Assert.Equal(32, dev.Sent[0].Length);
                break;
            }
            case "test_the_ak992_is_a_keyboard_and_uses_flag_zero":
            {
                var dev = new FakeHid([SeqReply(1, 80, 1)]);
                var s = Assert.Single(await Poll(E(0x320f, 0x50c3, iface: 1), dev));
                Assert.Equal(("AJAZZ AK992", 80, true, "keyboard"), (s.Name, s.Level!.Value, s.Charging, s.Kind)); Assert.Equal(0, dev.Sent[0][4]);
                break;
            }
            case "test_the_akko_receivers_use_the_checksum_frame":
                foreach (var (pid, name) in new[] { (0x000c, "Akko V9 Dash Pro"), (0x000f, "Akko Dash V9 Ultra") })
                {
                    var dev = new FakeHid([SumReply(66, 0)]);
                    var s = Assert.Single(await Poll(E(0x38ee, pid), dev));
                    Assert.Equal(($"akko:38ee:{pid:x4}", name, 66, "mouse"), (s.Key, s.Name, s.Level!.Value, s.Kind));
                    Assert.Equal(new byte[] { 0x1a, 0x03, 0x00, 0x00, 0x55 }, dev.Sent[0][3..8]);
                }
                break;
            case "test_another_collection_is_not_opened":
            {
                var dev = new FakeHid();
                Assert.Empty(await Poll(E(0x320f, 0x226f, page: 0xff00), dev)); Assert.Empty(dev.Sent);
                break;
            }
            case "test_silence_keeps_the_last_level_greyed_then_drops_it":
            {
                var provider = new EvisionProvider(rig, rig.Clock, rig.Lengths);
                Use(E(0x320f, 0x226f, iface: 0, inLen: 32, outLen: 32));
                rig.NextDevice = () => new FakeHid([SeqReply(1, 55, 0)]);
                var first = Assert.Single(await PollAsync(rig, provider, snapshots));
                Assert.Equal((55, true), (first.Level!.Value, first.Online));
                rig.NextDevice = () => new FakeHid();
                var late = Assert.Single(await PollAsync(rig, provider, snapshots));
                Assert.Equal((55, false), (late.Level!.Value, late.Online));
                rig.Clock.Now += EvisionProvider.AsleepKeepSeconds + 1;
                Assert.Empty(await PollAsync(rig, provider, snapshots));
                break;
            }
            default: throw new InvalidDataException(test);
        }
        return snapshots;
    }
}
