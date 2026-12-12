using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

/// <summary>Edge cases of the any-language Phone Link reader (Python 76812ee7, 5eb85a4f, f429396b,
/// bcd34784) that the golden corpus does not pin: bounds, garbage icons and code-point indices.</summary>
public sealed class PhoneLinkAnyLanguageTests
{
    [Theory]
    [InlineData("Akku 0 % verbleibend", 0)]
    [InlineData("Akku 100 % verbleibend", 100)]
    [InlineData("Akku 101 % verbleibend", null)]
    [InlineData("Akku 999 % verbleibend", null)]
    [InlineData("Akku 05 % verbleibend", null)]
    [InlineData("Akku 52%", 52)]
    [InlineData("%52 Akku", 52)]
    [InlineData("Akku 52", null)]
    [InlineData("Akku 5 2 %", null)]
    [InlineData("Akku -\u200f5 %", null)]
    [InlineData("Akku \u2013% 5", null)]
    [InlineData("Akku-Stand 52 %", 52)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void LevelAnyLanguageBounds(string? label, int? expected) => Assert.Equal(expected, PhoneLinkProvider.LevelAnyLanguage(label));

    [Fact]
    public void LevelAnyLanguageRefusesOverlongAndControlText()
    {
        Assert.Null(PhoneLinkProvider.LevelAnyLanguage(new string('x', 96) + " 52 %"));
        Assert.Null(PhoneLinkProvider.LevelAnyLanguage("Akku\n52 %"));
    }

    [Fact]
    public void AstralDigitsAreOneScriptAndIndicesAreCodePoints()
    {
        // MATHEMATICAL BOLD DIGIT FIVE and TWO (U+1D7D3, U+1D7D0): one script, read as 52. Python
        // indexes code points, so the emoji before the number counts once in negative(index).
        string label = "\U0001F50B \U0001D7D3\U0001D7D0 %";
        var calls = new List<(string, object, bool)>();
        Assert.Equal(52, PhoneLinkProvider.LevelAnyLanguage(label, (name, argument, result) => calls.Add((name, argument, result))));
        Assert.Contains(("negative", (object)2, false), calls);
        // Mixed scripts (ASCII 5 and Arabic-Indic 2) are refused.
        Assert.Null(PhoneLinkProvider.LevelAnyLanguage("Akku 5\u0662 %"));
    }

    [Fact]
    public void SignAcceptsOnePercentAfterOneRegionalSpace()
    {
        Assert.True(PhoneLinkProvider.Sign("%"));
        Assert.True(PhoneLinkProvider.Sign("\u202f\uff05 x"));
        Assert.False(PhoneLinkProvider.Sign("  %"));
        Assert.False(PhoneLinkProvider.Sign(""));
        Assert.False(PhoneLinkProvider.Sign(" "));
    }

    private static JsonElement Card(string url) =>
        JsonSerializer.SerializeToElement(PhoneLinkWaveOneFixtures.Localized("Akku: 52 % verbleibend", "52 %", icon: url));

    [Fact]
    public void GreenDiscIsAConfirmationAndOtherIconsAreNot()
    {
        Assert.True(PhoneLinkProvider.ConnectedIcon(Card(PhoneLinkWaveOneFixtures.StatusIcon())));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card(PhoneLinkWaveOneFixtures.StatusIcon(108, 108, 108))));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card(PhoneLinkWaveOneFixtures.StatusIcon(size: 7))));
        Assert.True(PhoneLinkProvider.ConnectedIcon(Card(PhoneLinkWaveOneFixtures.StatusIcon(size: 128))));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card(PhoneLinkWaveOneFixtures.StatusIcon(size: 129))));
    }

    [Fact]
    public void GarbageTruncatedOrOversizedIconsAreNotAConfirmation()
    {
        string good = PhoneLinkWaveOneFixtures.StatusIcon();
        string payload = good["data:image/png;base64,".Length..];
        byte[] png = Convert.FromBase64String(payload);
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card("data:image/png;base64," + Convert.ToBase64String(png[..(png.Length / 2)]))));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card("data:image/png;base64," + payload[..8] + " " + payload[8..])));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card("data:image/jpeg;base64," + payload)));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card("data:image/png;base64," + new string('A', PhoneLinkProvider.IconMaxBytes * 2))));
        Assert.False(PhoneLinkProvider.ConnectedIcon(Card("data:image/png;base64," + Convert.ToBase64String(new byte[64]))));
        Assert.False(PhoneLinkProvider.ConnectedIcon(JsonSerializer.SerializeToElement(new { body = "not a list" })));
        Assert.False(PhoneLinkProvider.ConnectedIcon(default));
    }

    [Fact]
    public void AnyIconDecodeFailureIsUnconfirmedButOutOfMemoryPropagates()
    {
        // SkiaSharp failing to load or decode must not fail the provider poll.
        Assert.False(PhoneLinkProvider.UnconfirmedOnFailure(() => throw new DllNotFoundException("libSkiaSharp")));
        Assert.False(PhoneLinkProvider.UnconfirmedOnFailure(() => throw new TypeInitializationException("SkiaSharp.SKData", null)));
        Assert.False(PhoneLinkProvider.UnconfirmedOnFailure(() => throw new EntryPointNotFoundException()));
        Assert.False(PhoneLinkProvider.UnconfirmedOnFailure(() => throw new IndexOutOfRangeException()));
        Assert.False(PhoneLinkProvider.UnconfirmedOnFailure(() => throw new ArgumentException()));
        Assert.True(PhoneLinkProvider.UnconfirmedOnFailure(() => true));
        Assert.Throws<OutOfMemoryException>(() => PhoneLinkProvider.UnconfirmedOnFailure(() => throw new OutOfMemoryException()));
    }

    [Fact]
    public void AnyLanguageShapeErrorsMapToPythonLookups()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PhoneLinkProvider.BatteryAnyLanguage(JsonSerializer.SerializeToElement(new object[] { 1, 2 })));
        Assert.Throws<KeyNotFoundException>(() => PhoneLinkProvider.BatteryAnyLanguage(JsonSerializer.SerializeToElement(new { a = 1 })));
        Assert.Throws<InvalidCastException>(() => PhoneLinkProvider.BatteryAnyLanguage(JsonSerializer.SerializeToElement(4)));
        var card = PhoneLinkWaveOneFixtures.Localized("Akku: 52 % verbleibend", "52 %");
        card["body"]![5]!["columns"]![6]!["items"]![0]!.AsObject().Remove("items");
        Assert.Null(PhoneLinkProvider.BatteryFromCard(JsonSerializer.SerializeToElement(card), english: false));
    }
}
