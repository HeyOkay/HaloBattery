using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class PulsarAdapters
{
    // Clock DEPENDENCY replay, not an exact replay of the nondeterministic Windows API.
    // Source providers/pulsar.py@761a1f2a me5_awake_seconds: QueryUnbiasedInterruptTime
    // returns 100 ns ticks, divided by 10_000_000. These integer samples are the exact
    // inverse of the eight frozen nested-helper returns in tests/golden/pulsar.json.
    // Keep them independent of the adapter's expected result. The actual provider
    // must consume each once through its existing awakeSeconds injection, while the
    // original fixture's wire, names, levels and timestamped tracker state all agree.
    private static readonly IReadOnlyDictionary<string, ulong[]> RecordedAwakeTicks = new Dictionary<string, ulong[]>(StringComparer.Ordinal)
    {
        ["test_device_pr350_pulsar.PulsarTest.test_every_claimed_id_answers_the_same_request"] = [233707762376, 233707792390],
        ["test_pulsar.PulsarTest.test_every_claimed_id_answers_the_same_request"] = [233967421753, 233967446805],
        ["test_pulsar.PulsarTest.test_me5_cable_and_receiver_share_one_icon"] = [233967606905],
        ["test_pulsar.PulsarTest.test_me5_uses_voltage_while_charging"] = [233968564895],
        ["test_pulsar_models.PulsarModelTest.test_the_led_8k_dongle_is_read_and_named_like_the_8k_dongle"] = [233970885096],
        ["test_pulsar_models.PulsarModelTest.test_the_led_8k_dongle_keeps_a_generic_name_without_a_model_reply"] = [233970895135],
    };

    private static async Task<IEnumerable<string>> ReplayClockDependencyScenarioAsync(string sourceTest)
    {
        ulong[] ticks = RecordedAwakeTicks[sourceTest];
        var actual = new List<string>();
        int consumed = 0;
        double? ReadAwake()
        {
            Assert.True(consumed < ticks.Length, "Unrecorded awake-clock read in " + sourceTest);
            double seconds = ticks[consumed++] / 10_000_000.0;
            actual.Add(StateKey("me5_awake_seconds", JsonSerializer.SerializeToElement(new { }), JsonSerializer.SerializeToElement(seconds)));
            return seconds;
        }
        PulsarProvider Provider(ClockReplayBus bus) => new(bus, bus, bus, monotonic: () => 1000, awakeSeconds: ReadAwake);
        double Seconds(int index) => ticks[index] / 10_000_000.0;
        static void Status(DeviceStatus status, string key, string name, int level, bool charging, bool online = true)
        {
            Assert.Equal((key, name, (int?)level, charging, online, "pulsar", "mouse"),
                (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Source, status.Kind));
        }
        static void Battery(PulsarProvider provider, double now, int level)
        {
            var state = Assert.IsType<PulsarTrackerState>(provider.SnapshotState().Trackers);
            Assert.Equal(FormattableString.Invariant($"{now:R}/{level}"), Assert.Single(state.Anchors).Value);
            Assert.Equal(FormattableString.Invariant($"battery({level},{now + 10:R},False,{now:R})"), Assert.Single(state.Batteries).Value);
            Assert.Empty(state.Charges);
        }
        static void Charge(PulsarProvider provider, double now, int level)
        {
            var state = Assert.IsType<PulsarTrackerState>(provider.SnapshotState().Trackers);
            Assert.Equal(FormattableString.Invariant($"None charge({level},{now + 10:R},300)"), state.Me5);
            Assert.Empty(state.Anchors); Assert.Empty(state.Batteries); Assert.Empty(state.Charges);
        }
        string test = sourceTest.Split('.').Last();
        switch (test)
        {
            case "test_every_claimed_id_answers_the_same_request":
                // tests/test_pulsar.py and identical test_device_pr350_pulsar.py:
                // fresh provider per PIDS subtest, reply(33), output_length=None.
                // Only these two ids call the clock (PULSAR_SMOOTHED); other ids'
                // helper observations remain covered by their existing adapters.
                foreach (ushort pid in new ushort[] { 0x5502, 0x3524 })
                {
                    int sample = consumed;
                    var bus = new ClockReplayBus(); bus.Plug(0x3710, pid, fullShape: true);
                    bus.Expect(pid, PowerRequest, Reply(33)); bus.Expect(pid, ModelRequest, []);
                    var provider = Provider(bus);
                    Status(Assert.Single(await provider.PollAsync()), "pulsar:37105502",
                        pid == 0x5502 ? "Pulsar mouse (LED 8K Dongle)" : "Pulsar X2 CrazyLight Medium (wired)", 33, false);
                    Assert.Equal(sample + 1, consumed); Battery(provider, Seconds(sample), 33); bus.AssertComplete();
                }
                break;
            case "test_me5_uses_voltage_while_charging":
            {
                // tests/test_pulsar.py: original 95%, charging, 4201 mV frame.
                var bus = new ClockReplayBus(); bus.Plug(0x3554, 0xfb2d, fullShape: true);
                bus.Expect(0xfb2d, PowerRequest, Convert.FromHexString("0804000000025F0110690000000000006E"));
                var provider = Provider(bus);
                Status(Assert.Single(await provider.PollAsync()), "pulsar:3554f5bc", "Dark Project ME5 Pro (wired)", 99, true);
                Assert.Contains("  HID 95%, 4201 mV, displayed 99%", provider.Diagnostics);
                Charge(provider, Seconds(0), 99); bus.AssertComplete();
                break;
            }
            case "test_me5_cable_and_receiver_share_one_icon":
            {
                // tests/test_pulsar.py: cable wins, silent cable, unplug, replug,
                // fresh receiver, remove. Only the first poll reads the awake clock.
                var bus = new ClockReplayBus(); bus.Plug(0x3554, 0xf5bc, fullShape: true); bus.Plug(0x3554, 0xfb2d, fullShape: true);
                bus.Expect(0xfb2d, PowerRequest, Convert.FromHexString("0804000000025F010FF8000000000000E0"));
                bus.Expect(0xf5bc, PowerRequest, Reply(25, 0, 3658));
                var provider = Provider(bus);
                const string key = "pulsar:3554f5bc", receiverName = "Dark Project ME5 Pro (8K receiver)";
                Status(Assert.Single(await provider.PollAsync()), key, "Dark Project ME5 Pro (wired)", 96, true);
                Charge(provider, Seconds(0), 96); bus.AssertComplete();
                bus.Present(0xfb2d); bus.Expect(0xfb2d, PowerRequest, []);
                Status(Assert.Single(await provider.PollAsync()), key, "Dark Project ME5 Pro (wired)", 96, false, false); bus.AssertComplete();
                bus.Present(0xf5bc); bus.Expect(0xf5bc, PowerRequest, []);
                Status(Assert.Single(await provider.PollAsync()), key, receiverName, 96, false, false); bus.AssertComplete();
                bus.Present(0xf5bc, 0xfb2d); bus.Expect(0xfb2d, PowerRequest, []); bus.Expect(0xf5bc, PowerRequest, []);
                Status(Assert.Single(await provider.PollAsync()), key, receiverName, 96, false, false); bus.AssertComplete();
                bus.Present(0xf5bc); bus.Expect(0xf5bc, PowerRequest, Reply(94, 0, 4020));
                Status(Assert.Single(await provider.PollAsync()), key, receiverName, 94, false); bus.AssertComplete();
                bus.Present(); Assert.Empty(await provider.PollAsync()); bus.AssertComplete();
                break;
            }
            case "test_the_led_8k_dongle_is_read_and_named_like_the_8k_dongle":
            case "test_the_led_8k_dongle_keeps_a_generic_name_without_a_model_reply":
            {
                // tests/test_pulsar_models.py FakeDongle: one control collection,
                // output_length=17; POWER is its independent 40%, 3804 mV capture.
                bool named = test == "test_the_led_8k_dongle_is_read_and_named_like_the_8k_dongle";
                var bus = new ClockReplayBus { OutputLength = 17 }; bus.Plug(0x3710, 0x5502);
                bus.Expect(0x5502, PowerRequest, Convert.FromHexString("08040000000228000EDC00000000000035"));
                byte[] model = [8, 0x10, 0, 0, 0, 3, 87, 27, .. new byte[8], 0];
                model[16] = (byte)((0x55 - model[..16].Sum(value => value)) & 255);
                bus.Expect(0x5502, ModelRequest, named ? model : []);
                var provider = Provider(bus);
                Status(Assert.Single(await provider.PollAsync()), "pulsar:37105502",
                    named ? "Pulsar X2 CrazyLight Medium (2.4 GHz)" : "Pulsar mouse (LED 8K Dongle)", 41, false);
                Battery(provider, Seconds(0), 41); bus.AssertComplete();
                break;
            }
            default: throw new InvalidDataException("Unreconstructed clock context: " + sourceTest);
        }
        Assert.Equal(ticks.Length, consumed);
        return actual;
    }

    private static readonly byte[] PowerRequest = Convert.FromHexString("0804000000000000000000000000000049");
    private static readonly byte[] ModelRequest = Convert.FromHexString("081000000000000000000000000000003D");

    /// <summary>Source fake USB tree with a strict, independent exchange script. Every
    /// open, drain, complete write, reply and close is checked; no real native I/O.</summary>
    private sealed class ClockReplayBus : IHidTransport, IGenericHidReportCaps, IClock
    {
        private readonly List<HidDeviceInfo> infos = [];
        private readonly HashSet<ushort> present = [];
        private readonly Queue<(ushort Pid, byte[] Request, byte[] Reply)> exchanges = new();
        private int opened, closed;
        public int? OutputLength;
        public double UnixSeconds => 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
        public HidReportLengths? Get(byte[] path) => OutputLength is int length ? new(length, length, 0) : null;
        public void Plug(ushort vid, ushort pid, bool fullShape = false)
        {
            present.Add(pid);
            var shape = fullShape ? Shape : [(1, 0xff02, 2)];
            for (int index = 0; index < shape.Length; index++)
            {
                var (iface, page, usage) = shape[index];
                int column = fullShape ? index : 5;
                infos.Add(new(Encoding.ASCII.GetBytes($@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}#col{column:00}"), vid, pid,
                    null, 0, null, null, (ushort)page, (ushort)usage, iface));
            }
        }
        public void Present(params ushort[] pids) { present.Clear(); present.UnionWith(pids); }
        public void Expect(ushort pid, byte[] request, byte[] reply) => exchanges.Enqueue((pid, request, reply));
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        { Assert.Equal(0, productId); return infos.Where(info => info.VendorId == vendorId && present.Contains(info.ProductId)).ToArray(); }
        public IHidDevice OpenPath(byte[] path)
        {
            var info = Assert.Single(infos, item => item.Path.SequenceEqual(path));
            Assert.Contains(info.ProductId, present);
            Assert.Equal((1, (ushort)0xff02, (ushort)2), (info.InterfaceNumber, info.UsagePage, info.Usage));
            Assert.NotEmpty(exchanges); var exchange = exchanges.Dequeue(); Assert.Equal(exchange.Pid, info.ProductId);
            opened++; return new Device(this, exchange.Request, exchange.Reply);
        }
        public void AssertComplete() { Assert.Empty(exchanges); Assert.Equal(opened, closed); }
        private sealed class Device(ClockReplayBus owner, byte[] request, byte[] reply) : IHidDevice
        {
            private int step;
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Assert.Equal(17, length);
                if (step == 0) { Assert.Equal(30, timeoutMilliseconds); step++; return []; }
                Assert.Equal(2, step); Assert.Equal(250, timeoutMilliseconds); step++; return reply.ToArray();
            }
            public int Write(ReadOnlySpan<byte> report) { Assert.Equal(1, step); Assert.Equal(request, report.ToArray()); step++; return report.Length; }
            public void Dispose() { Assert.Equal(3, step); step++; owner.closed++; }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No source feature write.");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No source feature read.");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("No source nonblocking-mode call.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No source descriptor read.");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Metadata belongs to the source fixture.");
        }
    }
}
