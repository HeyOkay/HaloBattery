using System.Text.Json;
using HaloBattery.Core.Providers;

namespace HaloBattery.Tests.Golden;

public sealed record GoldenResult(JsonElement? Return, string? Raises)
{
    public static GoldenResult Returned(object? value) => new(JsonSerializer.SerializeToElement(value), null);
    public static GoldenResult Raised(string pythonExceptionType) => new(null, pythonExceptionType);
}

public sealed class GoldenScenarioContext(GoldenObservation observation, MockHidTransport transport)
{
    public GoldenObservation Observation { get; } = observation;
    public MockHidTransport Transport { get; private set; } = transport;

    public void ConfigureTransport(IEnumerable<HidReplayStep> steps)
    {
        Transport.AssertComplete();
        Transport = new MockHidTransport(steps);
    }

    /// <summary>Adapter-owned initial caches/clocks/objects; never inferred from an observation.</summary>
    public Dictionary<string, object?> State { get; } = new(StringComparer.Ordinal);
}

/// <summary>Stateful ports must explicitly rebuild the named Python fixture before executing a callable.</summary>
public interface IGoldenScenarioAdapter
{
    string Name { get; }

    bool Supports(GoldenObservation observation);
    ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken);
    ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken);
}

public sealed class GoldenAdapterRegistry(IEnumerable<IGoldenScenarioAdapter> adapters)
{
    private readonly IGoldenScenarioAdapter[] adapters = adapters.ToArray();
    public IGoldenScenarioAdapter? Find(GoldenObservation observation)
    {
        var matches = adapters.Where(adapter => adapter.Supports(observation)).ToArray();
        if (matches.Length > 1)
        {
            throw new InvalidOperationException("Ambiguous golden adapters for " + observation.Identity);
        }

        return matches.SingleOrDefault();
    }

    public static GoldenAdapterRegistry PhaseOne() => new(new IGoldenScenarioAdapter[]
    {
        new PureFunctionAdapter("base", "is_coarse_reading", inputs => GoldenValues.DeviceStatus(inputs.GetProperty("st")).IsCoarseReading),
        new PureFunctionAdapter("bluetooth", "mac_of", inputs => BluetoothPnpProvider.MacOf(inputs.GetProperty("instance_id").GetString()!)),
        new PureFunctionAdapter("bluetooth", "_battery_level", inputs => BluetoothPnpProvider.BatteryLevel(GoldenValues.Decode(inputs.GetProperty("value")))),
        new PureFunctionAdapter("bluetooth", "kind_from_class", inputs => BluetoothPnpProvider.Kind(BluetoothClass(inputs.GetProperty("raw")), inputs.GetProperty("le").GetBoolean())),
        new PureFunctionAdapter("wgi", "capacity_level", inputs => ControllerProvider.CapacityLevel(GoldenValues.Decode(inputs.GetProperty("remaining")), GoldenValues.Decode(inputs.GetProperty("full"))))
    });

    public static GoldenAdapterRegistry WaveOne() => new(
        BaseWaveOneAdapters.Create().Concat(ControllerWaveOneAdapters.Create())
            .Concat(OsWaveOneAdapters.Create()).Concat(VendorWaveOneAdapters.Create()));
    private static uint? BluetoothClass(JsonElement raw)
    {
        // The frozen mapped cases are UInt32 classes, null, or a nonnumeric string.
        // Python int(non-numeric) catches ValueError and returns unknown, matching Kind(null).
        var value = GoldenValues.Decode(raw);
        return value switch
        {
            int integer when integer >= 0 => (uint)integer,
            null => null,
            string text when !long.TryParse(text, out _) => null,
            _ => throw new InvalidOperationException("This class input needs an explicit Python conversion adapter.")};
    }

    private sealed class PureFunctionAdapter(string provider, string callable, Func<JsonElement, object?> invoke) : IGoldenScenarioAdapter
    {
        public string Name => provider + "." + callable;

        public bool Supports(GoldenObservation observation) => observation.Provider == provider && observation.Callable == callable;
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.Observation.Record.GetProperty("transport").GetArrayLength() != 0 || context.Observation.Record.GetProperty("enumeration").GetArrayLength() != 0)
            {
                throw new InvalidOperationException("A pure adapter cannot silently ignore recorded I/O.");
            }

            context.State["initialized"] = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.State.GetValueOrDefault("initialized") is not true)
            {
                throw new InvalidOperationException("Scenario initialization must precede invocation.");
            }

            return ValueTask.FromResult(GoldenResult.Returned(invoke(context.Observation.Inputs)));
        }
    }
}

/// <summary>
/// Pending counts unlisted observations without an adapter; Listed counts observations in
/// golden-pending.json, each checked to still fail (or to have no adapter yet).
/// </summary>
public sealed record GoldenCoverage(int Total, int Replayed, int Pending, IReadOnlyDictionary<string, int> ReplayedByAdapter, IReadOnlyDictionary<string, int> PendingByCallable)
{
    public int Listed { get; init; }
    public override string ToString() => $"Corpus validated: {Total}; independently replayed Core observations: {Replayed}; pending explicit port/scenario adapter: {Pending}; listed in {GoldenPending.FileName}: {Listed}.";
}

public sealed class GoldenReplayRunner(GoldenAdapterRegistry registry)
{
    public async Task<GoldenCoverage> ReplayAsync(IEnumerable<GoldenObservation> observations, CancellationToken cancellationToken = default)
    {
        var replayed = new Dictionary<string, int>(StringComparer.Ordinal);
        var pending = new Dictionary<string, int>(StringComparer.Ordinal);
        var nowReplaying = new List<string>();
        var total = 0; var listed = 0;
        foreach (var observation in observations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            total++;
            var adapter = registry.Find(observation);
            if (GoldenPending.IsPending(observation))
            {
                // Listed in golden-pending.json: it must still fail, or have no adapter yet.
                listed++;
                if (adapter is null) continue;
                try { await ReplayOneAsync(adapter, new GoldenScenarioContext(observation, new MockHidTransport([])), cancellationToken); }
                catch (Exception error) when (error is not OperationCanceledException) { continue; }
                nowReplaying.Add(observation.Identity);
                continue;
            }
            if (adapter is null)
            {
                var key = observation.Provider + "." + observation.Callable;
                pending[key] = pending.GetValueOrDefault(key) + 1;
                continue;
            }

            var context = new GoldenScenarioContext(observation, new MockHidTransport([]));
            if (GoldenPending.Discovering)
            {
                try { await ReplayOneAsync(adapter, context, cancellationToken); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    GoldenPending.Discover(observation, adapter.Name + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(600, error.Message.Length)]);
                    listed++;
                    continue;
                }
            }
            else await ReplayOneAsync(adapter, context, cancellationToken);
            replayed[adapter.Name] = replayed.GetValueOrDefault(adapter.Name) + 1;
        }

        Assert.True(nowReplaying.Count == 0, $"{nowReplaying.Count} observation(s) listed in {GoldenPending.FileName} replay now; remove their lines:{Environment.NewLine}" + string.Join(Environment.NewLine, nowReplaying));
        GoldenPending.FailIfDiscovering();
        return new(total, replayed.Values.Sum(), pending.Values.Sum(), replayed, pending) { Listed = listed };
    }

    public static async Task ReplayOneAsync(IGoldenScenarioAdapter adapter, GoldenScenarioContext context, CancellationToken cancellationToken = default)
    {
        await adapter.InitializeAsync(context, cancellationToken);
        GoldenResult actual;
        try
        {
            actual = await adapter.InvokeAsync(context, cancellationToken);
        }
        catch (GoldenTransportException error)
        {
            actual = GoldenResult.Raised(error.PythonExceptionType);
        }

        var expected = context.Observation.Expected;
        bool matches = expected.TryGetProperty("return", out var expectedReturn) ? actual.Raises is null && actual.Return is JsonElement returned && JsonElement.DeepEquals(expectedReturn, returned) : actual.Return is null && actual.Raises == expected.GetProperty("raises").GetString();
        if (!matches)
        {
            throw new InvalidOperationException("Golden replay mismatch for " + context.Observation.Identity + "; expected " + expected.GetRawText() + "; actual " + actual);
        }

        context.Transport.AssertComplete();
    }
}
