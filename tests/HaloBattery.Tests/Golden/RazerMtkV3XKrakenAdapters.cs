using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Rebuild the named source fixtures, never caches/returns inferred from Expected.
public static class RazerMtkV3XKrakenAdapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    internal static bool Owns(GoldenObservation observation) => observation.Provider is "blackshark_mtk" or "blackshark_v3x" or "kraken_v4";
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(record => Owns(record) && record.Callable.EndsWith(".poll", StringComparison.Ordinal)).ToArray();
        await GoldenGroups.ReplayAsync(records, record => (record.Provider, record.Test), async group =>
            {
                // These seven frozen boundary records each have exactly one source
                // invocation; multi-poll caches are independently covered by tests.
                Assert.Single(group);
                var record = group.Single();
                var fixture = new Fixture();
                var name = record.Test.Split('.').Last();
                switch ((record.Provider, name))
                {
                    case ("blackshark_mtk", "test_an_impossible_percent_is_refused"):
                        fixture.Entries = [MtkInfo(0x0565)]; fixture.Battery = 250; break;
                    case ("kraken_v4", "test_an_impossible_percent_is_refused"):
                        fixture.Entries = [MtkInfo(0x056c, true)]; fixture.Battery = 250; break;
                    case ("blackshark_mtk", "test_no_device_reports_nothing"):
                    case ("kraken_v4", "test_no_device_reports_nothing"):
                    case ("blackshark_v3x", "test_no_receiver_is_harmless"):
                        fixture.Entries = []; break;
                    case ("blackshark_v3x", "test_no_ff82_collection_means_nothing_is_sent"):
                        fixture.Entries = [V3Info(0x057d, "ff90", 0xff90),
                            V3Info(0x057d, "rx-000c", 12), V3Info(0x057d, "rx-000b", 11),
                            V3Info(0x057c, "cable-000c", 12), V3Info(0x057c, "cable-000b", 11)]; break;
                    case ("blackshark_v3x", "test_ff82_on_another_interface_is_not_written"):
                        fixture.Entries = [V3Info(0x057d, "ff82") with { InterfaceNumber = 1 }]; break;
                    default: throw new InvalidDataException("Unreconstructed Razer source scenario: " + record.Identity);
                }
                var provider = Provider(record.Provider, fixture);
                var statuses = await provider.PollAsync();
                if (record.Provider == "blackshark_v3x" && fixture.Entries.Length != 0)
                {
                    var status = Assert.Single(statuses); Assert.Null(status.Level); Assert.False(status.Online); Assert.False(status.ChargingKnown);
                    Assert.Equal(0, fixture.Opens);
                }
                else Assert.Empty(statuses);
                Assert.Equal(fixture.Opens, fixture.Closes);
                var actual = JsonSerializer.SerializeToElement(statuses.Select(VendorWaveOneAdapters.Status).ToArray());
                // The whole named source assertion completes before expectations are consulted.
                var enumeration = record.Record.GetProperty("enumeration");
                // The extractor omitted empty enumeration returns. The named no-
                // device source fixtures still perform enumerate(1532), returning [].
                if (fixture.Entries.Length == 0) Assert.Empty(enumeration.EnumerateArray()); else Assert.Single(enumeration.EnumerateArray());
                var enumerated = enumeration.GetArrayLength() == 0 ? [] : enumeration[0].EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray();
                var expectedSteps = new HidReplayStep[] { new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = enumerated } }
                    .Concat(GoldenHidTranscript.Normalize(record.Record.GetProperty("transport"), new("path", "data", "size", "timeout_ms", "rid", "nonblocking")));
                Assert.Equal(Key(expectedSteps), Key(fixture.Steps));
                return [GoldenGroups.Canonical(actual)];
            },
            record => GoldenGroups.Canonical(record.Expected.GetProperty("return")), key => key.Provider + "." + key.Test);
        return records;
    }
    internal static IDeviceProvider Provider(string provider, Fixture fixture) => provider switch
    {
        "blackshark_mtk" => new BlackSharkMtkProvider(fixture, fixture.Clock),
        "blackshark_v3x" => new BlackSharkV3XProvider(fixture, fixture.Clock),
        "kraken_v4" => new KrakenV4Provider(fixture, fixture.Clock),
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "razer-mtk-v3x-kraken-pure";
        public bool Supports(GoldenObservation observation) => Owns(observation) && !observation.Callable.EndsWith(".poll", StringComparison.Ordinal);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            if (context.Observation.Callable != "candidates") Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            Assert.Empty(context.Observation.Record.GetProperty("input").GetProperty("unsupported").EnumerateArray());
            context.State["initialized"] = true;
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); Assert.True((bool)context.State["initialized"]!);
            try
            {
            var record = context.Observation; var input = record.Inputs;
            int N(string key) => input.GetProperty(key).GetInt32();
            object? actual;
            if (record.Provider == "blackshark_v3x") actual = record.Callable switch
            {
                "checksum" => BlackSharkV3XProvider.Checksum(Bytes(input.GetProperty("frame"))),
                "make_query" => Encoded(BlackSharkV3XProvider.MakeQuery(N("transaction"), N("command")), "bytes"),
                "parse_reply" => BlackSharkV3XProvider.ParseReply(Bytes(input.GetProperty("data")), N("command")),
                "is_command_collection" => BlackSharkV3XProvider.IsCommandCollection(VendorWaveOneAdapters.Info(input.GetProperty("d"))),
                "candidates" => Select(input.GetProperty("infos"), true),
                // d1d25187 / 22e18f40: the headset identity helpers.
                "group" => (int)BlackSharkV3XProvider.Group(N("pid")),
                "key_for" => BlackSharkV3XProvider.KeyFor(N("pid")),
                "display_name" => BlackSharkV3XProvider.DisplayName(N("pid")),
                _ => throw new InvalidDataException(record.Identity)
            };
            else actual = record.Callable switch
            {
                "make_frame" => Encoded(BlackSharkMtkProvider.MakeFrame(N("seq"), N("domain"), N("cmd")), "list"),
                "parse_reply" => BlackSharkMtkProvider.ParseReply(Bytes(input.GetProperty("frame")), N("seq"), N("domain"), N("cmd")),
                "reply_checksum_ok" => BlackSharkMtkProvider.ReplyChecksumOk(Bytes(input.GetProperty("payload"))),
                "pick" => Select(input.GetProperty("infos"), false),
                _ => throw new InvalidDataException(record.Identity)
            };
            if (record.Callable == "candidates")
            {
                // export_golden_vectors.py traces every nonempty returned list
                // of device dictionaries as enumeration, including candidates'
                // own pure return and (Python 3.11 frames) its comprehension
                // filters of the input. Validate that observation against actual
                // computation; it is not transport I/O or fixture input.
                var enumerations = record.Record.GetProperty("enumeration");
                var computed = JsonSerializer.SerializeToElement(actual);
                if (computed.GetArrayLength() == 0) Assert.Empty(enumerations.EnumerateArray());
                else Assert.True(enumerations.EnumerateArray().Any(list => JsonElement.DeepEquals(list, computed)), record.Identity);
            }
            return ValueTask.FromResult(GoldenResult.Returned(actual));
            }
            catch (IndexOutOfRangeException) { return ValueTask.FromResult(GoldenResult.Raised("IndexError")); }
        }
        private static object? Select(JsonElement input, bool candidates)
        {
            var originals = input.EnumerateArray().ToArray(); var infos = originals.Select(VendorWaveOneAdapters.Info).ToArray();
            if (candidates) return BlackSharkV3XProvider.Candidates(infos).Select(info => originals[Array.IndexOf(infos, info)]).ToArray();
            var picked = BlackSharkMtkProvider.Pick(infos); return picked is null ? null : originals[Array.IndexOf(infos, picked)];
        }
    }
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(element => (byte)element.GetInt32()).ToArray(),
        _ => GoldenValues.DecodeBytes(value).Bytes
    };
    private static object Encoded(byte[] bytes, string type) => new { hex = string.Join(" ", bytes.Select(value => value.ToString("x2"))), length = bytes.Length, python_type = type };
    private static string Key(IEnumerable<HidReplayStep> steps) => JsonSerializer.Serialize(steps.Select(step => new
    {
        step.Operation, step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.VendorId, step.ProductId,
        Devices = step.Devices.Select(info => new { info.Path, info.ProductId, info.Product, info.UsagePage, info.Usage, info.InterfaceNumber })
    }));
    internal static HidDeviceInfo MtkInfo(ushort pid, bool kraken = false) => new(Encoding.ASCII.GetBytes($"{pid:x4}-ff14"), 0, pid, null, 0, null, kraken ? "Razer Kraken V4 2.4" : "Razer BlackShark V2 HS 2.4", 0xff14, 1, kraken ? 5 : 3);
    internal static HidDeviceInfo V3Info(ushort pid = 0x057d, string path = "ff82", ushort page = 0xff82) => new(Encoding.ASCII.GetBytes(path), 0, pid, null, 0, null, pid == 0x057c ? "BlackShark V3 X USB" : "BlackShark V3 X", page, 1, 0);
    internal static byte[] Reply(int seq, int domain, int command, int value)
    {
        var frame = new byte[64]; frame[0] = 2; frame[2] = (byte)(0x60 | (seq & 31)); frame[8] = 0x80;
        frame[9] = (byte)domain; frame[10] = (byte)command; frame[11] = 1; frame[12] = 1; frame[13] = (byte)value;
        for (var index = 1; index < 62; index++) frame[62] ^= frame[index]; return frame;
    }
    internal static byte[] V3Reply(int value, int command = 0x80, int status = 2)
    {
        var frame = new byte[64]; frame[0] = 7; frame[1] = (byte)status; frame[2] = 3; frame[6] = 2;
        frame[7] = 7; frame[8] = (byte)command; frame[10] = (byte)value; frame[62] = BlackSharkV3XProvider.Checksum(frame); return frame;
    }
    internal sealed class Clock : IClock
    {
        public double Now = 1000;
        public List<double> Delays = [];
        public Action? OnDelay;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            OnDelay?.Invoke(); cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalSeconds); Now += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }
    internal sealed class Fixture : IHidTransport
    {
        public readonly Clock Clock = new();
        public HidDeviceInfo[] Entries = [];
        public List<HidReplayStep> Steps = [];
        public List<byte[]> Sent = [];
        public Queue<byte[]>? FeatureReplies;
        public int? Battery = 47, Charging = 1;
        public int Opens, Closes;
        public bool FailOpen, FailEnumeration, FailRead, FailWrite, RefuseWrite;
        public Action? OnRead;
        public Func<byte[], byte[]?>? ReplyOverride;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x1532, vendorId); Assert.Equal(0, productId);
            if (FailEnumeration) throw new IOException("enumerate failed");
            Steps.Add(new(HidReplayOperation.Enumerate) { VendorId = vendorId, Devices = Entries }); return Entries;
        }
        public IHidDevice OpenPath(byte[] path)
        {
            if (FailOpen) throw new IOException("open failed");
            Opens++; Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray() }); return new Device(this);
        }
        private sealed class Device(Fixture owner) : IHidDevice
        {
            private byte[] frame = [];
            public int Write(ReadOnlySpan<byte> report) => Send(report, false);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => Send(report, true);
            private int Send(ReadOnlySpan<byte> report, bool feature)
            {
                if (owner.FailWrite) throw new IOException("write failed");
                frame = report.ToArray(); owner.Sent.Add(frame);
                var result = owner.RefuseWrite ? -1 : frame.Length;
                owner.Steps.Add(new(feature ? HidReplayOperation.SendFeatureReport : HidReplayOperation.Write) { Request = frame, Result = result }); return result;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Assert.Equal(64, length); Assert.Equal(200, timeoutMilliseconds);
                owner.OnRead?.Invoke(); if (owner.FailRead) throw new IOException("read failed");
                var value = frame[10] == 0x21 ? owner.Battery : owner.Charging;
                var data = owner.ReplyOverride is { } custom ? custom(frame) ?? [] : value is { } number ? Reply(frame[2], frame[9], frame[10], number) : [];
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = data }); return data;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                Assert.Equal(7, reportId); Assert.Equal(64, length);
                owner.OnRead?.Invoke(); if (owner.FailRead) throw new IOException("read failed");
                var value = frame[8] == 0x80 ? owner.Battery : owner.Charging;
                var data = owner.FeatureReplies is { } replies ? replies.Count > 0 ? replies.Dequeue() : [] : value is { } number ? V3Reply(number, frame[8]) : [];
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = data }); return data;
            }
            public void Dispose() { owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("Not in source protocol");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Not in source protocol");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Not in source protocol");
        }
    }
}
