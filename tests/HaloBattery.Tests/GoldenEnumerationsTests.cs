using System.Text.Json;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

public sealed class GoldenEnumerationsTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void AFilteredRepeatOfAnEarlierListIsDroppedAndANewDeviceIsKept()
    {
        var a = "{\"product_id\":1,\"path\":\"a\"}"; var b = "{\"product_id\":1,\"path\":\"b\"}"; var c = "{\"product_id\":2,\"path\":\"c\"}";
        var normalized = GoldenEnumerations.Normalize(Json($"[[{a},{b}],[{b}],[{b},{a}],[{b},{c}]]"));
        Assert.Equal(GoldenGroups.Canonical(Json($"[[{a},{b}],[{b},{c}]]")), GoldenGroups.Canonical(normalized));
    }

    [Fact]
    public void InputDevicesCountAsSeen()
    {
        var a = "{\"product_id\":1,\"path\":\"a\"}";
        Assert.Equal(0, GoldenEnumerations.Normalize(Json($"[[{a}]]"), Json($"{{\"ifaces\":[{a}]}}")).GetArrayLength());
        Assert.Equal(1, GoldenEnumerations.Normalize(Json($"[[{a}]]")).GetArrayLength());
    }

    [Fact]
    public void AnEscapedLoneSurrogateSurvives()
    {
        var normalized = GoldenEnumerations.Normalize(Json("[[{\"product_id\":1,\"product_string\":\"\\udc80\"}]]"));
        Assert.Contains("\\udc80", normalized.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }
}
