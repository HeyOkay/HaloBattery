using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class TrayTooltipCacheTests
{
    private static string Direct(Localizer localizer, DeviceStatus status, string name, string left, string language) =>
        Localizer.Tooltip(localizer.Describe(status, name, left, language));

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void OutputAndEveryPresentationInputMatchUncachedTranslation(string language)
    {
        var localizer = new Localizer();
        var cache = new TrayTooltipCache();
        var original = new DeviceStatus("device", "Original", 65);
        var variants = new[]
        {
            original, original with { Name = "Renamed" }, original with { Level = 0 },
            original with { Level = 100 }, original with { Level = null },
            original with { Charging = true }, original with { Online = false },
            original with { Source = "phone_link", UiMessage = "state.phone_link_last_reported" },
            original with { Approx = "about half" }, original with { ChargingKnown = false },
            original with { PollingPaused = true }, original with { PollingStale = true },
            original with { UiMessage = "state.phone_link_last_reported" },
            // These fields are not read by Describe/DeviceState.
            original with { Kind = "headset", Via = "bluetooth", WakeOnInput = true }
        };
        foreach (var status in variants)
        {
            foreach (string name in new[] { "", "Custom Name" })
            foreach (string left in new[] { "", "12 h" })
            {
                string expected = Direct(localizer, status, name, left, language);
                Assert.Equal(expected, cache.Get(localizer, status, name, left, language));
                Assert.Same(cache.Get(localizer, status, name, left, language), cache.Get(localizer, status, name, left, language));
            }
        }
        // Long/supplementary names exercise the original 127 UTF-16-unit tooltip boundary.
        string longName = new('x', 126);
        Assert.Equal(Direct(localizer, original, longName + "😀", "", language), cache.Get(localizer, original, longName + "😀", "", language));
    }

    [Fact]
    public void LanguageNameEtaAndTranslatorIdentityInvalidateTheCachedText()
    {
        var cache = new TrayTooltipCache();
        var first = new Localizer(); var second = new Localizer();
        var status = new DeviceStatus("a", "Mouse", 65);
        string initial = cache.Get(first, status, "Mouse", "", "en");
        Assert.Same(initial, cache.Get(first, status, "Mouse", "", "en"));
        foreach (var row in new[] { ("Name", "", "en"), ("Name", "7 h", "en"), ("Name", "7 h", "ru") })
            Assert.Equal(Direct(first, status, row.Item1, row.Item2, row.Item3), cache.Get(first, status, row.Item1, row.Item2, row.Item3));
        string fromFirst = cache.Get(first, status, "Mouse", "", "en");
        string fromSecond = cache.Get(second, status, "Mouse", "", "en");
        Assert.Equal(fromFirst, fromSecond);
        Assert.NotSame(fromFirst, fromSecond);
    }

    [Fact]
    public void MutableApproximateParametersAlwaysBypassCache()
    {
        var localizer = new Localizer(); var cache = new TrayTooltipCache();
        var parameters = new Dictionary<string, object?> { ["level"] = 25 };
        var status = new DeviceStatus("a", "Mouse", 25, Approx: "about a quarter", UiMessage: "state.level", UiParams: parameters);
        string first = cache.Get(localizer, status, "Mouse", "", "ru");
        parameters["level"] = 75;
        string second = cache.Get(localizer, status, "Mouse", "", "ru");
        Assert.NotEqual(first, second);
        Assert.Equal(Direct(localizer, status, "Mouse", "", "ru"), second);
        Assert.Equal(0, cache.Count);
        // English reads Approx verbatim; mutations in its unused UiParams cannot matter.
        string english = cache.Get(localizer, status, "Mouse", "", "en");
        parameters["level"] = 100;
        Assert.Same(english, cache.Get(localizer, status, "Mouse", "", "en"));
    }

    [Fact]
    public void CacheRemainsBoundedAndRemoveAndClearReleaseEntries()
    {
        var cache = new TrayTooltipCache(); var localizer = new Localizer();
        var status = new DeviceStatus("first", "Mouse", 65);
        string first = cache.Get(localizer, status, "Mouse", "", "en");
        for (int i = 0; i < 140; i++)
        {
            cache.Get(localizer, status with { Key = "device-" + i }, "Mouse", "", "en");
            Assert.InRange(cache.Count, 1, 128);
        }
        Assert.NotSame(first, cache.Get(localizer, status, "Mouse", "", "en"));
        string beforeRemove = cache.Get(localizer, status, "Mouse", "", "en");
        cache.Remove(status.Key); cache.Remove("missing");
        Assert.NotSame(beforeRemove, cache.Get(localizer, status, "Mouse", "", "en"));
        cache.Clear(); Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void EtaGateFollowsAllEarlyReturnsAndChargingConnectivityRules()
    {
        var ordinary = new DeviceStatus("a", "Mouse", 65);
        Assert.True(TrayTooltipCache.UsesEta(ordinary));
        foreach (var status in new[]
        {
            ordinary with { Level = null }, ordinary with { Online = false }, ordinary with { Charging = true },
            ordinary with { ChargingKnown = false }, ordinary with { PollingPaused = true }, ordinary with { PollingStale = true },
            ordinary with { Approx = "about half" }, ordinary with { Source = "phone_link", UiMessage = "state.phone_link_last_reported" },
            ordinary with { Source = "phone_link", UiMessage = "state.phone_link_last_reported", Level = 0 },
            ordinary with { Source = "phone_link", UiMessage = "state.phone_link_last_reported", Level = 100 }
        }) Assert.False(TrayTooltipCache.UsesEta(status));
        Assert.True(TrayTooltipCache.UsesEta(ordinary with { Level = 0 }));
        Assert.True(TrayTooltipCache.UsesEta(ordinary with { Level = 100 }));
        Assert.True(TrayTooltipCache.UsesEta(ordinary with { Source = "phone_link", UiMessage = "other" }));
        Assert.True(TrayTooltipCache.UsesEta(ordinary with { Source = "other", UiMessage = "state.phone_link_last_reported" }));
        Assert.True(TrayTooltipCache.UsesEta(ordinary with { Source = "phone_link", UiMessage = "state.phone_link_last_reported", Level = -1 }));
        Assert.True(TrayTooltipCache.UsesEta(ordinary with { Source = "phone_link", UiMessage = "state.phone_link_last_reported", Level = 101 }));
    }
}
