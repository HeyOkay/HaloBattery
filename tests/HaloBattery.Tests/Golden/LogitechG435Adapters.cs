using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Poll observations are deduplicated across unrecorded clocks/state. Rebuild
// every original named Python scenario, including its assertions, before
// comparing deduplicated (actual I/O, actual return) sets with the corpus.
public static class LogitechG435Adapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(record => record.Provider == "logitech_g435_rtk" && record.Callable == "LogitechG435RtkProvider.poll").ToArray();
        await GoldenGroups.ReplayAsync(records, record => record.Test, async group =>
            {
                var fixture = new Fixture();
                var provider = new LogitechG435RtkProvider(fixture, fixture.Clock);
                var actual = new HashSet<string>(StringComparer.Ordinal);
                async Task<DeviceStatus?> Poll(params byte[][] replies)
                {
                    fixture.Replies = new(replies);
                    fixture.Steps.Clear();
                    var statuses = await provider.PollAsync();
                    Assert.Equal(fixture.SuccessfulOpens, fixture.Closes);
                    actual.Add(ObservationKey(fixture.Steps, JsonSerializer.SerializeToElement(statuses.Select(VendorWaveOneAdapters.Status).ToArray())));
                    return statuses.SingleOrDefault();
                }
                var test = group.Key.Split('.').Last();
                switch (test)
                {
                    case "test_a_reading_becomes_an_approximate_level":
                        var status = (await Poll([], Good))!;
                        Assert.Equal("logitech:0acb", status.Key); Assert.Equal(56, status.Level);
                        Assert.Equal("about 56%", status.Approx); Assert.True(status.Online);
                        Assert.False(status.Charging); Assert.False(status.ChargingKnown); Assert.Equal("headset", status.Kind);
                        break;
                    case "test_a_silent_headset_is_offline_and_keeps_the_last_level":
                        await Poll([], Good); fixture.Clock.Now += 901;
                        var silent = (await Poll([], []))!;
                        Assert.Equal(56, silent.Level); Assert.False(silent.Online);
                        break;
                    case "test_without_a_previous_level_a_silent_headset_has_none":
                        fixture.Clock.Now += 901;
                        var empty = (await Poll([], []))!;
                        Assert.Null(empty.Level); Assert.False(empty.Online);
                        break;
                    case "test_the_cache_avoids_a_second_bootloader_session":
                        await Poll([], Good); var opens = fixture.OpenAttempts;
                        fixture.Clock.Now += 60; await Poll([], Good);
                        Assert.Equal(opens, fixture.OpenAttempts);
                        break;
                    case "test_the_cache_expires_after_fifteen_minutes":
                        await Poll([], Good); var before = fixture.OpenAttempts;
                        fixture.Clock.Now += 899; await Poll([], Good); Assert.Equal(before, fixture.OpenAttempts);
                        fixture.Clock.Now += 2; await Poll([], Good); Assert.Equal(before + 1, fixture.OpenAttempts);
                        break;
                    case "test_a_changed_receiver_path_drops_the_cache":
                        await Poll([], Good); var previous = fixture.OpenAttempts;
                        fixture.Entries = [Info("receiver-2")]; fixture.Clock.Now += 10;
                        await Poll([], Good); Assert.Equal(previous + 1, fixture.OpenAttempts);
                        break;
                    case "test_a_missing_receiver_returns_nothing_and_forgets_the_level":
                        await Poll([], Good); fixture.Entries = []; Assert.Null(await Poll());
                        fixture.Entries = [Info("receiver-1", "G435")]; fixture.Clock.Now += 5;
                        Assert.Equal(56, (await Poll([], Good))!.Level); Assert.Equal(2, fixture.OpenAttempts);
                        break;
                    case "test_bootloader_is_exited_and_remote_mode_is_left":
                        await Poll([], Good); AssertRestored(fixture);
                        break;
                    case "test_a_failed_read_still_leaves_remote_mode_and_bootloader":
                        await Poll([], Garbage); AssertRestored(fixture);
                        break;
                    case "test_a_failed_open_does_not_arm_the_cache":
                        fixture.FailOpen = true;
                        var failed = (await Poll([], Good))!; Assert.Null(failed.Level); Assert.False(failed.Online);
                        fixture.FailOpen = false; fixture.Clock.Now += 60;
                        Assert.Equal(56, (await Poll([], Good))!.Level); Assert.Equal(2, fixture.OpenAttempts);
                        break;
                    case "test_exit_bootloader_is_retried_when_the_first_write_fails":
                        fixture.ExitFailures = 1; await Poll([], Good);
                        Assert.Equal(2, fixture.ExitAttempts);
                        Assert.Single(fixture.Sent, frame => frame[1] == 8);
                        break;
                    default: throw new InvalidDataException("G435 poll scenario not explicitly reconstructed: " + test);
                }
                // Expected is consulted only after every source step/assertion ran.
                return actual;
            },
            record => ObservationKey(RecordedSteps(record), record.Expected.GetProperty("return")), distinctRecords: false);
        return records;
    }

    private static void AssertRestored(Fixture fixture)
    {
        Assert.Equal(1, fixture.Sent[0][1]); Assert.Equal(8, fixture.Sent[^1][1]);
        Assert.Contains(fixture.Sent, frame => frame[1] == 4 && frame[10] == 0xe1 && frame[11] == 0);
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "logitech-g435-pure";
        public bool Supports(GoldenObservation observation) => observation.Provider == "logitech_g435_rtk" && observation.Callable != "LogitechG435RtkProvider.poll";
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            var record = context.Observation; var input = record.Inputs;
            object? actual = record.Callable switch
            {
                "parse_mv" => LogitechG435RtkProvider.ParseMillivolts(Bytes(input.GetProperty("frame"))),
                "volts_to_percent" => LogitechG435RtkProvider.VoltsToPercent(input.GetProperty("mv").GetInt32()),
                "pick" => Pick(input.GetProperty("infos")),
                _ => throw new NotSupportedException(record.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(actual));
        }
        private static object? Pick(JsonElement values)
        {
            var originals = values.EnumerateArray().ToArray();
            var infos = originals.Select(VendorWaveOneAdapters.Info).ToArray();
            var selected = LogitechG435RtkProvider.Pick(infos);
            return selected is null ? null : originals[Array.IndexOf(infos, selected)];
        }
    }
    private static IReadOnlyList<HidReplayStep> RecordedSteps(GoldenObservation record)
    {
        var enumeration = record.Record.GetProperty("enumeration");
        var infos = enumeration.GetArrayLength() == 0 ? [] : enumeration[0].EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray();
        return [new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = infos }, ..GoldenHidTranscript.Normalize(record.Record.GetProperty("transport"), new("path", "data", "length", "timeout", "report_id", "nonblocking"))];
    }
    private static byte[] Bytes(JsonElement value) => value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(item => (byte)item.GetInt32()).ToArray() : GoldenValues.DecodeBytes(value).Bytes;
    private static string ObservationKey(IEnumerable<HidReplayStep> steps, JsonElement result)
    {
        var io = JsonSerializer.SerializeToElement(steps.Select(step => new
        {
            operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.ReportId, step.VendorId, step.ProductId,
            devices = step.Devices.Select(info => new { info.Path, info.ProductId, info.Product, info.UsagePage, info.Usage, info.InterfaceNumber }),
            failure = step.Failure is null ? null : "OSError"
        }));
        return Canonical(io) + "|" + Canonical(result);
    }
    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
        _ => element.GetRawText()
    };
    internal static readonly byte[] Good = [6, 6, 0x80, 0, 0, 0x0f, 0, 0];
    internal static readonly byte[] Garbage = [6, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77];
    internal static HidDeviceInfo Info(string path = "receiver-1", string product = "G435 Wireless Gaming Headset") => new(Encoding.ASCII.GetBytes(path), 0, 0x0acb, null, 0, null, product, 0xffc0, 1, 3);
    internal sealed class Clock : IClock
    {
        public double Now = 1000;
        public Action<TimeSpan>? OnDelay;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            OnDelay?.Invoke(delay); cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }
    internal sealed class Fixture : IHidTransport
    {
        public Clock Clock = new();
        public HidDeviceInfo[] Entries = [Info()];
        public Queue<byte[]> Replies = new();
        public List<HidReplayStep> Steps = [];
        public List<byte[]> Sent = [];
        public bool FailOpen, FailEnumeration;
        public int OpenAttempts, SuccessfulOpens, Closes, ExitAttempts, ExitFailures;
        public Func<byte[], int?>? SendResult;
        public Func<byte[], Exception?>? SendFailure;
        public Func<int, Exception?>? ReadFailure;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x046d, vendorId); Assert.Equal(0, productId);
            Steps.Add(new(HidReplayOperation.Enumerate) { VendorId = vendorId, Devices = Entries });
            if (FailEnumeration) throw new IOException("enumerate failed");
            return Entries;
        }
        public IHidDevice OpenPath(byte[] path)
        {
            OpenAttempts++;
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray(), Failure = FailOpen ? new IOException("device busy") : null });
            if (FailOpen) throw new IOException("device busy");
            SuccessfulOpens++;
            return new Device(this);
        }
        private sealed class Device(Fixture owner) : IHidDevice
        {
            private int reads;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                var bytes = report.ToArray(); Assert.Equal(64, bytes.Length); Assert.Equal(6, bytes[0]);
                Exception? failure = owner.SendFailure?.Invoke(bytes);
                if (bytes[1] == 8) { owner.ExitAttempts++; if (owner.ExitFailures-- > 0) failure = new IOException("write failed"); }
                var result = failure is null ? owner.SendResult?.Invoke(bytes) ?? bytes.Length : (int?)null;
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = bytes, Result = result, Failure = failure });
                if (failure is not null) throw failure;
                owner.Sent.Add(bytes); return result!.Value;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                Assert.Equal(6, reportId); Assert.Equal(64, length);
                var failure = owner.ReadFailure?.Invoke(reads++);
                var result = failure is null ? owner.Replies.Count == 0 ? [] : owner.Replies.Dequeue() : null;
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = result, Failure = failure });
                if (failure is not null) throw failure;
                return result!;
            }
            public void Dispose() { owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("G435 must use features only");
            public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException("G435 has no passive battery channel");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("Not in the sourced protocol");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Not in the sourced protocol");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Not in the sourced protocol");
        }
    }
}
