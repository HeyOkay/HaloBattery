using HaloBattery.Core.Abstractions;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class ProviderContractTests(ITestOutputHelper output)
{
    [Fact]
    public void NullableLevelAndChargingKnowledgeAreIndependent()
    {
        Assert.True(new DeviceStatus("a", "a", ChargingKnown: true).ChargingKnown);
        Assert.False(new DeviceStatus("a", "a", 55, ChargingKnown: false).ChargingKnown);
        Assert.Empty(new DeviceStatus("a", "a").UiParams);
        Assert.False(new DeviceStatus("a", "a", Approx: "about 55% (medium)").IsCoarseReading);
        Assert.True(new DeviceStatus("a", "a", 55, Approx: "about 55% (medium)").IsCoarseReading);
        Assert.False(new DeviceStatus("a", "a", 55, Approx: "on cable, charging").IsCoarseReading);
    }

    [Fact]
    public void DiagnosticHexdumpPreservesPythonFormattingRatherThanMaskingBytes()
    {
        Assert.Equal("None", ProviderFormatting.Hexdump(null));
        Assert.Equal("00 0f 80 ff 100 -1 -10", ProviderFormatting.Hexdump(new object[] { 0, 15, 128, 255, 256, -1, -16 }));
        Assert.Equal("01", ProviderFormatting.Hexdump(new object[] { true, false }, -1));
        Assert.Throws<FormatException>(() => ProviderFormatting.Hexdump(new object[] { 1.0 }));
    }

    [Fact]
    public async Task EveryBaseObservationExecutesThePortedContract()
    {
        var root = FindRepository();
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), root);
        var observations = corpus.Observations.Where(item => item.Provider == "base").ToArray();
        var coverage = await new GoldenReplayRunner(new GoldenAdapterRegistry(BaseWaveOneAdapters.Create())).ReplayAsync(observations);
        Assert.Equal(GoldenIndex.Count("base"), coverage.Replayed + coverage.Listed);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(GoldenExpectations.ReplayedByAdapter["base.hexdump"], coverage.ReplayedByAdapter["base.hexdump"]);
        output.WriteLine(coverage.ToString());
    }

    internal static string FindRepository([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        for (var directory = new DirectoryInfo(Path.GetDirectoryName(sourceFile)!); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "HaloBattery.sln")) && File.Exists(Path.Combine(directory.FullName, "Directory.Build.props"))) return directory.FullName;
        throw new DirectoryNotFoundException("C# repository is required for source and asset contract checks.");
    }
}
