using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class GoldenReplayTests(ITestOutputHelper output)
{
    private static readonly Lazy<GoldenCorpus> Frozen = new(() => GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), RepositoryRoot()));
    [Fact]
    public void EveryFrozenRecordHasValidSchemaTypedPayloadAndSourceProvenance()
    {
        var corpus = Frozen.Value;
        Assert.Equal(GoldenIndex.VectorCount, corpus.Observations.Count);
        Assert.Equal(GoldenIndex.ProviderCounts.Count, corpus.ProviderCounts.Count);
        Assert.Equal(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "golden"), "*.json").Length - 1, corpus.ProviderCounts.Count);
        Assert.Equal(GoldenIndex.TestSourceCount, corpus.TestSourceCount);
        Assert.Equal(corpus.Observations.Count, corpus.ProviderCounts.Values.Sum());
        output.WriteLine($"Validated {corpus.Observations.Count} records across {corpus.ProviderCounts.Count} provider files and {corpus.TestSourceCount} test-source hashes; index SHA256={corpus.IndexSha256}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PythonSourceProvenanceSurvivesCheckoutEolButRejectsChangedLogic(bool frozenUsesCrlf)
    {
        var directory = Path.Combine(Path.GetTempPath(), "halo-golden-eol-" + Guid.NewGuid().ToString("N"));
        var golden = Path.Combine(directory, "golden");
        Directory.CreateDirectory(golden);
        try
        {
            const string providerLf = "def battery():\n    return '日本語 🎮', 55\n";
            const string testLf = "assert battery()[1] == 55\n";
            string FrozenText(string text) => frozenUsesCrlf ? text.Replace("\n", "\r\n") : text;
            string CheckoutText(string text) => frozenUsesCrlf ? text : text.Replace("\n", "\r\n");
            string FrozenHash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FrozenText(text)))).ToLowerInvariant();
            const string providerPath = "providers/fixture.py"; // Historical labels, not files.
            const string testPath = "tests/test_fixture.py";
            Assert.True(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(CheckoutText(providerLf)), FrozenHash(providerLf)));
            Assert.True(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(CheckoutText(testLf)), FrozenHash(testLf)));
            var providerDocument = new
            {
                provider = "fixture",
                schema_version = 1,
                source_sha256 = FrozenHash(providerLf),
                vectors = Array.Empty<object>()
            };
            var index = new
            {
                schema_version = 1,
                test_framework = "unittest",
                tests_errors = 0,
                tests_failed = 0,
                provider_counts = new Dictionary<string, int> { ["fixture"] = 0 },
                test_source_sha256 = new Dictionary<string, string> { ["test_fixture.py"] = FrozenHash(testLf) },
                vector_count = 0
            };
            var providerJsonPath = Path.Combine(golden, "fixture.json");
            var providerJson = JsonSerializer.SerializeToUtf8Bytes(providerDocument);
            File.WriteAllBytes(providerJsonPath, providerJson);
            var indexJson = JsonSerializer.SerializeToUtf8Bytes(index);
            File.WriteAllBytes(Path.Combine(golden, "index.json"), indexJson);
            var provenancePath = Path.Combine(directory, "provenance.json");
            string WriteProvenance(string providerSha, string testSha)
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    schema_version = 1,
                    vector_count = 0,
                    golden_files = new Dictionary<string, string>
                    {
                        ["fixture.json"] = Convert.ToHexStringLower(SHA256.HashData(providerJson)),
                        ["index.json"] = Convert.ToHexStringLower(SHA256.HashData(indexJson))
                    },
                    provider_source_sha256 = new Dictionary<string, string> { ["fixture"] = providerSha },
                    test_source_sha256 = new Dictionary<string, string> { ["test_fixture.py"] = testSha }
                });
                File.WriteAllBytes(provenancePath, bytes);
                return Convert.ToHexStringLower(SHA256.HashData(bytes));
            }
            string provenanceSha = WriteProvenance(FrozenHash(providerLf), FrozenHash(testLf));

            var corpus = GoldenCorpus.LoadWithProvenance(golden, provenancePath, provenanceSha);
            Assert.Equal(1, corpus.TestSourceCount);
            Assert.Single(corpus.ProviderCounts);
            Assert.Equal(providerJson, File.ReadAllBytes(providerJsonPath));

            Assert.False(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(CheckoutText(providerLf.Replace("55", "56"))), FrozenHash(providerLf)));
            string changedSha = WriteProvenance(FrozenHash(providerLf.Replace("55", "56")), FrozenHash(testLf));
            Assert.Throws<InvalidDataException>(() => GoldenCorpus.LoadWithProvenance(golden, provenancePath, provenanceSha));
            Assert.Contains(providerPath, Assert.Throws<InvalidDataException>(() => GoldenCorpus.LoadWithProvenance(golden, provenancePath, changedSha)).Message);
            Assert.False(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(CheckoutText(testLf.Replace("55", "56"))), FrozenHash(testLf)));
            changedSha = WriteProvenance(FrozenHash(providerLf), FrozenHash(testLf.Replace("55", "56")));
            Assert.Contains(testPath, Assert.Throws<InvalidDataException>(() => GoldenCorpus.LoadWithProvenance(golden, provenancePath, changedSha)).Message);

            provenanceSha = WriteProvenance(FrozenHash(providerLf), FrozenHash(testLf));
            File.WriteAllBytes(providerJsonPath, [.. providerJson, (byte)' ']);
            Assert.Contains(providerJsonPath, Assert.Throws<InvalidDataException>(() => GoldenCorpus.LoadWithProvenance(golden, provenancePath, provenanceSha)).Message);
            File.WriteAllBytes(providerJsonPath, providerJson);
            File.WriteAllBytes(Path.Combine(golden, "index.json"), [.. indexJson, (byte)' ']);
            Assert.Contains("index.json", Assert.Throws<InvalidDataException>(() => GoldenCorpus.LoadWithProvenance(golden, provenancePath, provenanceSha)).Message);

            Assert.False(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(providerLf.TrimEnd('\n')), FrozenHash(providerLf)));
            Assert.False(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(providerLf + " "), FrozenHash(providerLf)));
            Assert.False(GoldenCorpus.SourceMatches(Encoding.UTF8.GetBytes(providerLf.Replace("\n", "\r\r\n")), FrozenHash(providerLf)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExistingCoreFunctionsReplayTheirActualFrozenInputsAndExpectedReturns()
    {
        var summary = await new GoldenReplayRunner(GoldenAdapterRegistry.PhaseOne()).ReplayAsync(Frozen.Value.Observations);
        string[] adapters = ["base.is_coarse_reading", "bluetooth.mac_of", "bluetooth._battery_level", "bluetooth.kind_from_class", "wgi.capacity_level"];
        Assert.Equal(adapters.Order(StringComparer.Ordinal), summary.ReplayedByAdapter.Keys.Order(StringComparer.Ordinal));
        foreach (var adapter in adapters) Assert.Equal(GoldenExpectations.ReplayedByAdapter[adapter], summary.ReplayedByAdapter[adapter]);
        Assert.Equal(adapters.Sum(adapter => GoldenExpectations.ReplayedByAdapter[adapter]), summary.Replayed);
        Assert.Equal(GoldenIndex.VectorCount, summary.Total);
        Assert.Equal(summary.Total, summary.Replayed + summary.Pending + summary.Listed);
        output.WriteLine(summary.ToString());
        foreach (var pair in summary.ReplayedByAdapter.OrderBy(pair => pair.Key))
        {
            output.WriteLine($"  REPLAYED {pair.Key}: {pair.Value}");
        }

        output.WriteLine($"PENDING: {summary.PendingByCallable.Count} distinct callables require explicit implementation/scenario adapters; no vendor-port or whole-corpus parity is claimed.");
    }

    [Fact]
    public async Task UnportedObservationIsExplicitPendingRatherThanAnAssumedPassOrBlanketSkip()
    {
        var observation = Frozen.Value.Observations.First(item => item.Provider == "razer" && item.Record.GetProperty("transport").GetArrayLength() > 0 && !GoldenPending.IsPending(item));
        var summary = await new GoldenReplayRunner(GoldenAdapterRegistry.PhaseOne()).ReplayAsync([observation]);
        Assert.Equal(0, summary.Replayed);
        Assert.Equal(1, summary.Pending);
        Assert.Equal(1, summary.PendingByCallable[observation.Provider + "." + observation.Callable]);
    }

    [Fact]
    public void ActualFrozenTranscriptNormalizesWithExplicitParameterBindingsAndReplaysBytes()
    {
        var observation = Frozen.Value.Observations.First(item => item.Provider == "ajazz" && item.Callable == "AjazzProvider.poll" && item.Test == "test_device_pr246_ajazz.PollTest.test_the_output_length_probe_puts_the_answering_channel_first" && item.Record.GetProperty("transport").EnumerateArray().Select(step => step.GetProperty("operation").GetString()).SequenceEqual(new[]
        {
            "open_path",
            "write",
            "read",
            "close"
        }));
        var transcript = observation.Record.GetProperty("transport");
        var steps = GoldenHidTranscript.Normalize(transcript, new("path", "data", "n", "timeout", "report_id", "on"));
        var mock = new MockHidTransport(steps);
        var path = GoldenValues.DecodeBytes(transcript[0].GetProperty("arguments").GetProperty("values").GetProperty("path")).Bytes;
        var request = GoldenValues.DecodeBytes(transcript[1].GetProperty("arguments").GetProperty("values").GetProperty("data")).Bytes;
        Assert.Equal(0, request[0]);
        using (var device = mock.OpenPath(path))
        {
            Assert.Equal(33, device.Write(request));
            Assert.Equal(GoldenValues.DecodeBytes(transcript[2].GetProperty("result")).Bytes, device.Read(33, 250));
        }

        mock.AssertComplete();
    // This verifies the scripted I/O boundary, not a C# Ajazz provider (deferred to Phase 3).
    }

    [Fact]
    public void ByteCodecPreservesContainerTypeEmptyBytesAndGarbageArrays()
    {
        var bytes = (GoldenBytes)GoldenValues.Decode(Json("{\"hex\":\"00 ff 80\",\"length\":3,\"python_type\":\"list\"}"))!;
        Assert.Equal("list", bytes.PythonType);
        Assert.Equal(new byte[]
        {
            0,
            255,
            128
        }, bytes.Bytes);
        Assert.Empty(((GoldenBytes)GoldenValues.Decode(Json("{\"hex\":\"\",\"length\":0,\"python_type\":\"bytes\"}"))!).Bytes);
        Assert.IsType<object? []>(GoldenValues.Decode(Json("[true,-1,256]")));
        Assert.IsType<GoldenTuple>(GoldenValues.Decode(Json("{\"tuple\":[1,null]}")));
        Assert.IsType<GoldenSet>(GoldenValues.Decode(Json("{\"set\":[1,2]}")));
        Assert.IsType<GoldenMap>(GoldenValues.Decode(Json("{\"map\":[[1,\"one\"]]}")));
        Assert.True(double.IsNaN((double)GoldenValues.Decode(Json("{\"float\":\"nan\"}"))!));
    }

    [Theory]
    [InlineData("{\"hex\":\"00 ff\",\"length\":1,\"python_type\":\"bytes\"}")]
    [InlineData("{\"hex\":\"0\",\"length\":1,\"python_type\":\"bytes\"}")]
    [InlineData("{\"hex\":\"gg\",\"length\":1,\"python_type\":\"bytes\"}")]
    [InlineData("{\"hex\":\"00\",\"length\":1,\"python_type\":\"unknown\"}")]
    public void MalformedHexCannotSilentlyBecomeAValidPacket(string json) => Assert.Throws<InvalidDataException>(() => GoldenValues.DecodeBytes(Json(json)));
    [Fact]
    public void StrictMockChecksEveryByteOrderAndReportIdWithoutConsumingMismatches()
    {
        var original = new byte[]
        {
            0,
            16,
            255
        };
        var mock = new MockHidTransport([
            Open(),
            new(HidReplayOperation.Write)
        {
            Request = original,
            Result = 1
        },
            new(HidReplayOperation.GetFeatureReport)
        {
            ReportId = 0,
            Length = 4,
            Response = [0, 128]
        },
            Close()
        ]);
        original[1] = 99; // Constructor must own the frozen requests.
        var device = mock.OpenPath([1]);
        Assert.Throws<InvalidOperationException>(() => device.Write([16, 255]));
        Assert.Equal(1, mock.Consumed);
        Assert.Equal(1, device.Write([0, 16, 255])); // Short write stays short.
        Assert.Throws<InvalidOperationException>(() => device.GetFeatureReport(1, 4));
        Assert.Equal(new byte[]
        {
            0,
            128
        }, device.GetFeatureReport(0, 4));
        device.Dispose();
        device.Dispose(); // Native Dispose is idempotent.
        Assert.Throws<ObjectDisposedException>(() => device.Read(4, 0));
        mock.AssertComplete();
    }

    [Fact]
    public void StrictMockPreservesTimeoutsRecordedErrorsAndCleanup()
    {
        var failure = new GoldenTransportException("OSError");
        var mock = new MockHidTransport([
            Open(),
            new(HidReplayOperation.SendFeatureReport)
        {
            Request = [0, 9],
            Failure = failure
        },
            new(HidReplayOperation.Read)
        {
            Length = 64,
            TimeoutMilliseconds = 250,
            Response = []
        },
            new(HidReplayOperation.SetNonBlocking) { NonBlocking = true },
            Close()
        ]);
        var device = mock.OpenPath([1]);
        Assert.Same(failure, Assert.Throws<GoldenTransportException>(() => device.SendFeatureReport([0, 9])));
        Assert.Throws<InvalidOperationException>(() => device.Read(64, 0));
        Assert.Empty(device.Read(64, 250));
        device.SetNonBlocking(true);
        Assert.Throws<InvalidOperationException>(mock.AssertComplete);
        device.Dispose();
        mock.AssertComplete();
    }

    [Fact]
    public void StrictMockTracksMultipleHandlesGloballyAndSnapshotsEnumeration()
    {
        var info = new HidDeviceInfo([10], 0x1234, 0x5678, null, 0, null, "Fake", 1, 2, 3);
        var mock = new MockHidTransport([
            new(HidReplayOperation.Enumerate)
        {
            VendorId = 0x1234,
            Devices = [info]
        },
            Open()with { DeviceId = "a" },
            Open()with { DeviceId = "b", Request = [2] },
            Close()with { DeviceId = "b" },
            Close()with { DeviceId = "a" }
        ]);
        var found = mock.Enumerate(0x1234);
        found[0].Path[0] = 99;
        Assert.Equal(10, info.Path[0]);
        var first = mock.OpenPath([1]);
        var second = mock.OpenPath([2]);
        Assert.Throws<InvalidOperationException>(() => first.Dispose());
        second.Dispose();
        first.Dispose();
        mock.AssertComplete();
    }

    [Fact]
    public async Task StatefulAdapterInitializesCachesAndIoBeforeItsInvocation()
    {
        var observation = new GoldenObservation(Json("{\"provider\":\"scenario\",\"callable\":\"poll\",\"test\":\"offline-scaffold\",\"expected\":{\"return\":true}}"));
        var context = new GoldenScenarioContext(observation, new MockHidTransport([]));
        await GoldenReplayRunner.ReplayOneAsync(new InitializedScenario(), context);
        Assert.Equal(4, context.Transport.Consumed);
    }

    private sealed class InitializedScenario : IGoldenScenarioAdapter
    {
        public string Name => "offline-scaffold";

        public bool Supports(GoldenObservation observation) => observation.Provider == "scenario";
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            context.State["cached"] = 42;
            context.ConfigureTransport([
                Open(),
                new(HidReplayOperation.Write)
            {
                Request = [0, 42],
                Result = 2
            },
                new(HidReplayOperation.Read)
            {
                Length = 3,
                TimeoutMilliseconds = 0,
                Response = [0, 42]
            },
                Close()
            ]);
            return ValueTask.CompletedTask;
        }

        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            using var device = context.Transport.OpenPath([1]);
            var cached = (int)context.State["cached"]!;
            var written = device.Write([0, (byte)cached]);
            return ValueTask.FromResult(GoldenResult.Returned(written == 2 && device.Read(3, 0).SequenceEqual(new byte[]
            {
                0,
                42
            })));
        }
    }

    private static HidReplayStep Open() => new(HidReplayOperation.OpenPath)
    {
        Request = [1]
    };
    private static HidReplayStep Close() => new(HidReplayOperation.Close);
    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static string RepositoryRoot([CallerFilePath] string sourceFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, "..", ".."));
}
