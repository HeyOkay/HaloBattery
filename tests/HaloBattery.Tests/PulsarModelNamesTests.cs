using HaloBattery.Core.Providers.Vendors.Pulsar;
using Xunit;

namespace HaloBattery.Tests;

public sealed class PulsarModelNamesTests
{
    [Theory]
    [InlineData(1, "Pulsar X2 CrazyLight Mini")] [InlineData(132, "Pulsar X2 CrazyLight Mini")]
    [InlineData(26, "Pulsar X2N CrazyLight Mini")] [InlineData(105, "Pulsar X2N CrazyLight Mini")]
    [InlineData(102, "Pulsar X3 CrazyLight Mini")] [InlineData(103, "Pulsar X3 CrazyLight Medium")]
    [InlineData(116, "Pulsar Xlite CrazyLight Mini")] [InlineData(118, "Pulsar Xlite CrazyLight Medium")]
    [InlineData(117, "Pulsar X2H CrazyLight Mini")] [InlineData(119, "Pulsar X2H CrazyLight Medium")]
    [InlineData(137, "Pulsar X2N CrazyLight 2 Mini")] [InlineData(150, "Pulsar X2N CrazyLight 2 Medium")]
    [InlineData(151, "Pulsar X2N CrazyLight 2 Medium")] [InlineData(11, "Pulsar X VSPO!")]
    [InlineData(66, "Pulsar X VSPO!")] [InlineData(0, null)] [InlineData(111, null)] [InlineData(255, null)]
    public void CustomerEightySevenUsesCapturedModelIdAndFoldsPublishedColourways(int model, string? expected)
    {
        Assert.Equal(expected, PulsarModelNames.ModelName(87, model)); Assert.Null(PulsarModelNames.ModelName(86, model));
    }
    [Fact]
    public void SharedReceiverPidAndOtherCustomerNeverInventAModel()
    { Assert.Null(PulsarModelNames.ModelName(87, 0x5406)); Assert.Null(PulsarModelNames.ModelName(0x3710, 26)); }
    [Fact]
    public void TableHasNoAmbiguousIdsAndKeepsSourceOrderedGroups()
    {
        var flattened = PulsarModelNames.ModelGroups.SelectMany(g => g.Models.Select(mid => (mid, g.Name))).ToArray();
        Assert.Equal(flattened.Length, flattened.Select(r => r.mid).Distinct().Count()); Assert.Equal(flattened.Length, PulsarModelNames.Names.Count);
        Assert.Equal("Pulsar X2 CrazyLight Mini", PulsarModelNames.ModelGroups[0].Name);
        Assert.Equal("Pulsar X VSPO!", PulsarModelNames.ModelGroups[^1].Name);
        Assert.All(flattened, r => { Assert.InRange(r.mid, 1, 255); Assert.StartsWith("Pulsar ", r.Name); Assert.All(r.Name, c => Assert.InRange((int)c, 0, 127)); });
    }
}
