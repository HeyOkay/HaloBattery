using System.Text.Json;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

public sealed class GoldenEnumerationsTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private const string A = "{\"product_id\":1,\"path\":\"a\"}", B = "{\"product_id\":1,\"path\":\"b\"}", C = "{\"product_id\":2,\"path\":\"c\"}";
    private static string Normalized(string enumerations, string? inputs = null) =>
        GoldenGroups.Canonical(GoldenEnumerations.Normalize(Json(enumerations), inputs is null ? null : Json(inputs)));

    [Fact]
    public void AFilterOfTheListBeforeItIsDroppedAndANewDeviceIsKept() =>
        Assert.Equal(Normalized($"[[{A},{B}],[{B},{C}]]"), Normalized($"[[{A},{B}],[{B}],[{B},{C}]]"));

    [Fact]
    public void SiblingFiltersOfOneEnumerationAndFiltersOfFiltersAreDropped()
    {
        // corsair/nzxt/turtlebeach: one hid.enumerate, then [d for d in infos if pid == ...] per pid.
        Assert.Equal(Normalized($"[[{A},{B},{C}]]"), Normalized($"[[{A},{B},{C}],[{A},{B}],[{C}],[{A},{C}]]"));
        Assert.Equal(Normalized($"[[{A},{B},{C}]]"), Normalized($"[[{A},{B},{C}],[{A},{B}],[{B}]]"));
    }

    [Fact]
    public void ARealReEnumerationAfterAnotherListIsKept()
    {
        // Every device was seen before, but this list is no filter of the list before it or
        // of the enumeration being filtered: it is I/O and must stay visible on both sides.
        Assert.Equal(3, GoldenEnumerations.Normalize(Json($"[[{A}],[{C}],[{A}]]")).GetArrayLength());
        // Known limit: repeating the enumeration being filtered looks exactly like an all-pass
        // sibling filter, so that one is dropped.
        Assert.Equal(1, GoldenEnumerations.Normalize(Json($"[[{A},{C}],[{C}],[{A},{C}]]")).GetArrayLength());
    }

    [Fact]
    public void AReorderedOrMergedListIsKept()
    {
        Assert.Equal(2, GoldenEnumerations.Normalize(Json($"[[{A},{B}],[{B},{A}]]")).GetArrayLength());
        Assert.Equal(3, GoldenEnumerations.Normalize(Json($"[[{A}],[{C}],[{A},{C}]]")).GetArrayLength());
    }

    [Fact]
    public void OnlyTheFirstListCanBeAFilterOfAnInputList()
    {
        Assert.Equal(0, GoldenEnumerations.Normalize(Json($"[[{A}]]"), Json($"{{\"ifaces\":[{A},{B}]}}")).GetArrayLength());
        Assert.Equal(1, GoldenEnumerations.Normalize(Json($"[[{A}]]")).GetArrayLength());
        // A device object that is not inside a device list is no source.
        Assert.Equal(1, GoldenEnumerations.Normalize(Json($"[[{A}]]"), Json($"{{\"info\":{A}}}")).GetArrayLength());
        Assert.Equal(2, GoldenEnumerations.Normalize(Json($"[[{C}],[{A}]]"), Json($"{{\"ifaces\":[{A}]}}")).GetArrayLength());
    }

    [Fact]
    public void AnEscapedLoneSurrogateSurvives()
    {
        var normalized = GoldenEnumerations.Normalize(Json("[[{\"product_id\":1,\"product_string\":\"\\udc80\"}]]"));
        Assert.Contains("\\udc80", normalized.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }
}
