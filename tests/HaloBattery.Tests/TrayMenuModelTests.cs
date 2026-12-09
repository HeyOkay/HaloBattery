using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Tests;

public sealed class TrayMenuModelTests
{
    private readonly Localizer localizer = new();
    private DeviceStatus? device = new("mouse:1", "Mouse", 75);
    private readonly List<string> calls = [];
    private TrayMenuActions Actions() => new((key, page) => calls.Add($"settings:{key}:{page}"),
        () => calls.Add("refresh"), () => calls.Add("diagnostics"), () => calls.Add("exit"),
        (key, value) => calls.Add($"low:{key}:{value?.ToString() ?? "default"}"),
        key => calls.Add("hide:" + key), (key, name) => calls.Add($"rename:{key}:{name}"));
    private IReadOnlyList<TrayMenuEntry> Build(JsonObject? config = null, TrayMenuActions? actions = null, string language = "en") =>
        TrayMenuModel.Build(localizer, language, config ?? new JsonObject(), "1.18.0", () => device, "75%, about 5 h of use left", actions ?? Actions());

    [Fact]
    public void ExactNormalOrderAllElevenLocalesAndNoTrailingEllipses()
    {
        Assert.Equal(12, localizer.Languages.Count);
        foreach (string language in localizer.Languages.Keys)
        {
            var menu = Build(language: language);
            Assert.Equal(new[] { "header", "this-device", "settings", "refresh", "diagnostics", "exit" }, menu.Select(e => e.Id));
            Assert.Equal(new[] { "hide", "low", "device-settings" }, menu[1].Children.Select(e => e.Id));
            Assert.True(menu[0].IsHeader); Assert.True(menu[0].DividerAfter);
            Assert.True(menu[2].IsDefault);
            foreach (var entry in menu.Skip(1).Concat(menu[1].Children))
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.Label));
                Assert.False(entry.Label.EndsWith('…')); Assert.False(entry.Label.EndsWith("...", StringComparison.Ordinal));
            }
            Assert.All(menu.Skip(1), e => Assert.False(e.DividerAfter));
        }
    }

    [Fact]
    public void DefaultAndExplicitOffRemainDistinctAndExactlyOneRadioIsChecked()
    {
        foreach (int? selection in new int?[] { null, 0, 5, 10, 15, 20, 25, 30 })
        {
            var lows = new JsonObject(); if (selection is not null) lows["mouse:1"] = selection;
            var choices = Build(new JsonObject { ["low"] = 20, ["lows"] = lows })[1].Children[1].Children;
            Assert.Equal(new[] { "low:default", "low:0", "low:5", "low:10", "low:15", "low:20", "low:25", "low:30" }, choices.Select(e => e.Id));
            Assert.All(choices, e => Assert.True(e.IsRadio)); Assert.Single(choices, e => e.IsChecked);
            Assert.Equal("low:" + (selection?.ToString() ?? "default"), choices.Single(e => e.IsChecked).Id);
            choices.Single(e => e.IsChecked).Invoke!();
            Assert.Equal($"low:mouse:1:{selection?.ToString() ?? "default"}", calls.Last());
        }
        Assert.Equal("Default (off)", Build(new JsonObject { ["low"] = 0 })[1].Children[1].Children[0].Label);
    }

    [Theory]
    [InlineData(-1)] [InlineData(101)]
    public void InvalidSavedDeviceThresholdFollowsGlobalDefault(int threshold)
    {
        var choices=Build(new JsonObject { ["lows"]=new JsonObject{["mouse:1"]=threshold} })[1].Children[1].Children;
        Assert.True(choices[0].IsChecked);Assert.Single(choices,c=>c.IsChecked);
    }

    [Fact]
    public void ActionsResolveCurrentDeviceAndIgnoreRetiredDevice()
    {
        var menu = Build(); device = device! with { Key = "current" };
        menu[1].Children[2].Invoke!(); Assert.Equal("settings:current:devices", calls.Last());
        Assert.False(menu[0].Rename!("Renamed"));
        device = null; int before = calls.Count;
        foreach (var entry in menu[1].Children.Where(e => e.Invoke is not null)) entry.Invoke!();
        foreach (var choice in menu[1].Children[1].Children) choice.Invoke!();
        Assert.Equal(before, calls.Count);
        var placeholder = Build();
        Assert.Equal(new[] { "header", "settings", "refresh", "diagnostics", "exit" }, placeholder.Select(e => e.Id));
        Assert.Null(placeholder[0].Rename); Assert.Equal("", placeholder[0].Detail);
        placeholder[1].Invoke!(); Assert.Equal("settings::general", calls.Last());
    }

    [Fact]
    public void OptionalItemsRequireRealActionsAndFallbackEntries()
    {
        var preferences = new[] { new TrayMenuEntry("language", "Language") { Invoke = () => calls.Add("language") } };
        var actions = Actions() with { UpdateLabel = "Install v2...", Update = () => calls.Add("update"), SettingsFallback = true, Preferences = preferences };
        var menu = Build(actions: actions);
        Assert.Equal(new[] { "header", "this-device", "settings", "refresh", "update", "preferences", "diagnostics", "exit" }, menu.Select(e => e.Id));
        menu[4].Invoke!(); menu[5].Children[0].Invoke!(); Assert.Equal(new[] { "update", "language" }, calls);
        Assert.DoesNotContain(Build(actions: actions with { Update = null, Preferences = [] }), e => e.Id is "update" or "preferences");
    }

    [Theory]
    [InlineData("   Mouse  ", "Mouse")]
    [InlineData("Work... mouse…", "Work... mouse…")]
    public void RenameNormalizesAndInvokes(string value, string expected)
    {
        var header = Build()[0]; Assert.True(header.Rename!(value));
        Assert.Equal("rename:mouse:1:" + expected, calls.Single());
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("   ")] [InlineData("a\nb")]
    [InlineData("a\u007fb")] [InlineData("a\u0085b")] [InlineData("a\u2028b")] [InlineData("a\u2029b")]
    public void RenameRejectsInvalidInput(string? value) => Assert.False(TrayMenuModel.TryNormalizeName(value, out _));

    [Fact]
    public void RenameLimitUsesSixtyUnicodeScalarsRatherThanUtf16Units()
    {
        string name = string.Concat(Enumerable.Repeat("😀", 65));
        Assert.True(TrayMenuModel.TryNormalizeName(name, out string normalized));
        Assert.Equal(string.Concat(Enumerable.Repeat("😀", 60)), normalized);
        Assert.Equal("Settings", TrayMenuModel.CleanLabel("Settings...… "));
    }
}
