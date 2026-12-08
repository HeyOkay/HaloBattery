using System.Collections;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Tests.Golden;

public static class BaseWaveOneAdapters
{
    public static IGoldenScenarioAdapter[] Create() =>
        [new Adapter("hexdump"), new Adapter("is_coarse_reading"), new Adapter("Provider.legacy_key_aliases")];

    private sealed class Adapter(string callable) : IGoldenScenarioAdapter
    {
        public string Name => "base." + callable;
        public bool Supports(GoldenObservation observation) => observation.Provider == "base" && observation.Callable == callable;
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.Observation.Record.GetProperty("transport").GetArrayLength() != 0 ||
                context.Observation.Record.GetProperty("enumeration").GetArrayLength() != 0)
                throw new InvalidOperationException("Base helpers cannot consume HID fixtures.");
            context.State["provider"] = new EmptyProvider();
            return ValueTask.CompletedTask;
        }

        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = context.Observation.Inputs;
            object? actual;
            try
            {
                actual = callable switch
                {
                    "hexdump" => ProviderFormatting.Hexdump(Sequence(GoldenValues.Decode(input.GetProperty("data"))),
                        input.GetProperty("limit").GetInt32()),
                    "is_coarse_reading" => GoldenValues.DeviceStatus(input.GetProperty("st")).IsCoarseReading,
                    "Provider.legacy_key_aliases" => ((IDeviceProvider)context.State["provider"]!).LegacyKeyAliases,
                    _ => throw new InvalidOperationException(callable)
                };
            }
            catch (FormatException) { return ValueTask.FromResult(GoldenResult.Raised("ValueError")); }
            return ValueTask.FromResult(GoldenResult.Returned(actual));
        }

        private static IEnumerable? Sequence(object? value) => value switch
        {
            null => null,
            GoldenBytes bytes => bytes.Bytes,
            IEnumerable items => items,
            _ => throw new InvalidDataException("Hexdump input is not a recorded sequence.")
        };
    }

    private sealed class EmptyProvider : IDeviceProvider
    {
        public string Name => "base";
        public IReadOnlyList<string> Diagnostics => [];
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The Python base provider is abstract.");
    }
}
