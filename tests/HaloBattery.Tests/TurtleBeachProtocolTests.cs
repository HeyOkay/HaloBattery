using System.Text;
using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

public sealed class TurtleBeachProtocolTests
{
    private static JsonElement Doc(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.Clone(); }
    [Theory]
    [InlineData("0", 0)] [InlineData("100", 100)] [InlineData("101", null)] [InlineData("-1", null)]
    [InlineData("true", 1)] [InlineData("false", 0)] [InlineData("12.9", 12)] [InlineData("-0.9", 0)]
    [InlineData("1e2", 100)] [InlineData("\"  +1_0  \"", 10)] [InlineData("\"１２\"", 12)]
    [InlineData("\"١٢\"", 12)] [InlineData("\"1__0\"", null)] [InlineData("\"_10\"", null)]
    [InlineData("\"10_\"", null)] [InlineData("\"12.0\"", null)] [InlineData("\"1e2\"", null)]
    [InlineData("null", null)] [InlineData("[]", null)] [InlineData("{}", null)]
    [InlineData("123456789123456789123456789", null)]
    public void BatteryUsesPythonIntConversionRatherThanStrictPercentJsonType(string value, int? expected)
    {
        var r = TurtleBeachProvider.StatusFromDocuments([Doc("{\"OR\":\"GSI\",\"KVP\":{\"240\":" + value + "}}")]);
        Assert.Equal(expected, r.Level); Assert.Null(r.Name);
    }
    [Theory]
    [InlineData("\"1\"", true)] [InlineData("1", true)] [InlineData("1.0", false)] [InlineData("1e0", false)]
    [InlineData("true", false)] [InlineData("false", false)] [InlineData("0", false)] [InlineData("\"01\"", false)]
    [InlineData("[]", false)] [InlineData("{}", false)] [InlineData("null", null)]
    public void ChargingIsNewestNonNullValueWhosePythonStringIsExactlyOne(string value, bool? expected)
    {
        Assert.Equal(expected, TurtleBeachProvider.ChargingFromDocuments([Doc("{\"UP\":\"GSI\",\"KVP\":{\"250\":" + value + "}}"), Doc("{\"UP\":\"GSI\",\"KVP\":{\"290\":2}}") ]));
    }
    [Fact]
    public void PartialInvalidOrOtherRecordsPreserveIndependentLastGoodLevelNameAndCharge()
    {
        var docs = new[] { Doc("""{"OR":"GSI","KVP":{"240":"86","220":"Original","250":"1"}}"""),
            Doc("""{"UP":"GSI","KVP":{"240":"bad","220":"New"}}"""), Doc("""{"UP":"Other","OR":"GSI","KVP":{"240":1,"250":"0"}}"""),
            Doc("""{"UP":"GSI","KVP":{"220":"","250":null,"290":"2"}}""") };
        Assert.Equal(((int?)86, "New"), TurtleBeachProvider.StatusFromDocuments(docs)); Assert.True(TurtleBeachProvider.ChargingFromDocuments(docs));
    }
    [Theory]
    [InlineData("null")] [InlineData("false")] [InlineData("0")] [InlineData("\"\"")] [InlineData("[]")] [InlineData("{}")]
    public void FalsyUpdateTagFallsBackToOriginalRecordTag(string value)
    { Assert.Equal(42, TurtleBeachProvider.StatusFromDocuments([Doc("{\"UP\":" + value + ",\"OR\":\"GSI\",\"KVP\":{\"240\":42}}")]).Level); }
    [Fact]
    public void JsonScannerSkipsEnvelopeAndHonorsNestedBracesQuotesAndEscapes()
    {
        const string first = """{"OR":"GSI","KVP":{"240":"86","220":"a } { \"x\" \\ y","deep":{"n":[1,{"v":2}]}}}""";
        byte[] stream = [0, 0xff, 5, 0x5b, .. Encoding.ASCII.GetBytes(first), 0, 0xff, .. Encoding.ASCII.GetBytes("{\"UP\":\"GSI\",\"KVP\":{\"240\":77}}")];
        var docs = TurtleBeachProvider.JsonDocuments(stream); Assert.Equal(2, docs.Count);
        Assert.Equal(2, docs[0].Value.GetProperty("KVP").GetProperty("deep").GetProperty("n")[1].GetProperty("v").GetInt32());
        Assert.Equal(77, TurtleBeachProvider.StatusFromDocuments(docs).Level);
        Assert.Equal("a } { \"x\" \\ y", TurtleBeachProvider.StatusFromDocuments(docs).Name);
    }
    [Theory]
    [InlineData("{\"bad\":\u0000")] [InlineData("{\"bad\":\t")] [InlineData("{\"bad\":oops}")]
    [InlineData("{\"bad\":\"raw\u0001\"}")] [InlineData("{\"bad\":\"é\"}")]
    public void DamagedOrNonAsciiCandidateDoesNotPoisonNextObject(string malformed)
    {
        byte[] input = [.. Encoding.UTF8.GetBytes(malformed), .. Encoding.ASCII.GetBytes("{\"UP\":\"GSI\",\"KVP\":{\"240\":0}}")];
        var docs = TurtleBeachProvider.JsonDocuments(input); Assert.Single(docs); Assert.Equal(0, TurtleBeachProvider.StatusFromDocuments(docs).Level);
    }
    [Fact]
    public void ScannerRequiresBraceImmediatelyFollowedByQuoteAndReturnsOwnedClones()
    {
        Assert.Empty(TurtleBeachProvider.JsonDocuments("{} { \"x\":1}"u8));
        var docs = TurtleBeachProvider.JsonDocuments("{\"OR\":\"GSI\",\"KVP\":{\"240\":1,\"240\":100}}"u8);
        Assert.Equal(100, TurtleBeachProvider.StatusFromDocuments(docs).Level);
        Assert.Single(docs[0].Value.GetProperty("KVP").EnumerateObject());
    }
    [Fact]
    public void StripFramesUsesAvailablePayloadAndDeclaredLengthWithoutPaddingOrEnvelopeLeak()
    {
        byte[][] frames = [[], [7], [7, 9], [6, 2, 0, 65, 66], [7, 255, 0, 65, 66], [7, 1, 0xff, 67, 68], Frame([])];
        Assert.Equal("ABC"u8.ToArray(), TurtleBeachProvider.StripFrames(frames));
    }
    [Fact]
    public void FragmentedFramesAreReassembledBeforeScanningAndStatusRecordIsNotLimitedToGsi()
    {
        const string json = """{"OR":"GSI","KVP":{"220":"A long name containing { } braces","240":"100","250":"1"}}""";
        var frames = Frames(json); Assert.True(frames.Length > 1);
        Assert.Equal(((int?)100, "A long name containing { } braces"), TurtleBeachProvider.StatusFromDocuments(TurtleBeachProvider.JsonDocuments(TurtleBeachProvider.StripFrames(frames))));
        var other = Frames("""{"UP":"Other","KVP":{"240":"bad"}}""");
        var record = TurtleBeachProvider.StatusRecord([.. frames, .. other]); Assert.Equal("Other", record!.Value.GetProperty("UP").GetString());
    }
    [Fact]
    public void WireBuildersMatchCapturedRaceAndCoapBytesAndRejectNonAsciiPath()
    {
        Assert.Equal(new byte[] { 5, 0x5a, 2, 0, 0x42, 0x99 }, TurtleBeachProvider.RaceFrame(0x9942));
        Assert.Equal(new byte[] { 0x40, 1, 0, 1, 0xb3, 0x47, 0x53, 0x49 }, TurtleBeachProvider.CoapGet("GSI"));
        Assert.Equal(new byte[] { 5, 0x5a, 10, 0, 2, 0x99, 0x40, 1, 0, 1, 0xb3, 0x47, 0x53, 0x49 }, TurtleBeachProvider.RaceFrame(0x9902, [0x40, 1, 0, 1, 0xb3, 0x47, 0x53, 0x49]));
        Assert.Throws<ArgumentException>(() => TurtleBeachProvider.CoapGet("é"));
        var large = TurtleBeachProvider.RaceFrame(0x1234, new byte[254]); Assert.Equal(new byte[] { 5, 0x5a, 0, 1, 0x34, 0x12 }, large[..6]);
    }
    [Theory]
    [InlineData("NaN")] [InlineData("Infinity")] [InlineData("-Infinity")]
    public void PythonNonFiniteJsonInUnrelatedFieldsDoesNotDiscardValidStatus(string special)
    {
        var docs = TurtleBeachProvider.JsonDocuments(Encoding.ASCII.GetBytes("{\"OR\":\"GSI\",\"KVP\":{\"240\":42,\"unused\":" + special + ",\"250\":" + special + "}}"));
        Assert.Single(docs); Assert.Equal(42, TurtleBeachProvider.StatusFromDocuments(docs).Level); Assert.False(TurtleBeachProvider.ChargingFromDocuments(docs));
    }
    [Fact]
    public void NaNLevelPreservesPriorGoodLevelWhileUpdatingIndependentName()
    {
        var docs = TurtleBeachProvider.JsonDocuments("{\"OR\":\"GSI\",\"KVP\":{\"240\":86}}{\"UP\":\"GSI\",\"KVP\":{\"240\":NaN,\"220\":\"new\"}}"u8);
        Assert.Equal(((int?)86, "new"), TurtleBeachProvider.StatusFromDocuments(docs));
    }
    [Theory]
    [InlineData("Infinity")] [InlineData("-Infinity")]
    public void InfiniteLevelRetainsPythonUncaughtOverflowRatherThanTreatingAsMissing(string special)
    {
        var docs = TurtleBeachProvider.JsonDocuments(Encoding.ASCII.GetBytes("{\"UP\":\"GSI\",\"KVP\":{\"240\":" + special + "}}"));
        Assert.Throws<OverflowException>(() => TurtleBeachProvider.StatusFromDocuments(docs));
    }
    [Theory]
    [InlineData("NaN")] [InlineData("Infinity")] [InlineData("-Infinity")]
    public void DuplicateLaterOrdinaryNumberReplacesNonFiniteValueAndItsTypeMetadata(string special)
    {
        var docs = TurtleBeachProvider.JsonDocuments(Encoding.ASCII.GetBytes("{\"UP\":\"GSI\",\"KVP\":{\"240\":" + special + ",\"240\":42}}"));
        Assert.Equal(42, TurtleBeachProvider.StatusFromDocuments(docs).Level);
    }
    [Fact]
    public void LegitimateFloatMarkerObjectNeverBecomesNonFiniteNumber()
    {
        var docs = TurtleBeachProvider.JsonDocuments("{\"UP\":\"GSI\",\"KVP\":{\"240\":{\"float\":\"inf\"},\"250\":{\"float\":\"nan\"}}}"u8);
        Assert.Null(TurtleBeachProvider.StatusFromDocuments(docs).Level); Assert.False(TurtleBeachProvider.ChargingFromDocuments(docs));
    }
}
