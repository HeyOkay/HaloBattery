using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Providers.Generic;

namespace HaloBattery.Tests;

/// <summary>Fail-closed contracts for the new typed links/retention capabilities.
/// The fixture is parsed only and does not authorize or open any hardware.</summary>
public sealed class LinksRetentionSchemaTests
{
    private const string Definition = """
        {"schemaVersion":1,"name":"links-fixture","sources":["test-only typed schema fixture"],"vendorIds":[14000],"groups":[{"key":"fixture","name":"Fixture","bindings":[{"pid":12290,"exchange":"status","filter":{"page":65376,"usage":97,"interface":1}}]}],"exchanges":[{"id":"status","packet":{"prefix":"00 08 00 07","length":33},"sendKind":"output","readKind":"input","readLength":33,"readTimeoutMs":250,"parser":"reply"}],"parsers":[{"id":"reply","cases":[{"minLength":32,"level":{"offset":3,"min":0,"max":100}}]}]}
        """;

    [Fact]
    public void NewOptionalDefaultsLeavePreviousSixteenDefinitionsInert()
    {
        var model = ProtocolJson.Deserialize(Definition); var group = Assert.Single(model.Groups); var exchange = Assert.Single(model.Exchanges);
        Assert.Null(model.ProviderName); Assert.Empty(model.Curves); Assert.False(model.GroupOrderByEnumeration);
        Assert.Null(group.Sequence); Assert.Null(group.NamePolicy); Assert.Null(group.MaxCandidatesPerPid);
        Assert.False(group.FirstSuccessPerPid); Assert.False(group.PreferSuccessfulPath); Assert.False(group.CacheLastAnswer);
        Assert.False(group.ClearOnNoIdentity); Assert.False(group.ClearOnNoCollection); Assert.False(group.ClearOnExpiry);
        Assert.False(group.ClearOnPathChange); Assert.False(group.MarkRetainedAsleep); Assert.False(group.MarkRetainedStale);
        Assert.False(group.PreserveOfflineChargingKnown); Assert.False(group.WakeOnlyOffline); Assert.False(group.CacheName);
        Assert.Empty(group.DonglePids); Assert.Equal(HidReadingChoice.First, group.Choose);
        Assert.False(Assert.Single(group.Bindings).AnyPid); Assert.Empty(Assert.Single(group.Bindings).Filter.Pages);
        Assert.Empty(exchange.AlternativeReadLengths); Assert.False(exchange.RequireExactWrite); Assert.False(exchange.CapsInputOutput);
        Assert.False(exchange.Packet.UseFeatureReportLength); Assert.Equal(0, exchange.InvalidReplyDelayMs); Assert.False(exchange.TraceReplies); Assert.False(exchange.TraceOutcome); Assert.Null(exchange.IgnoredReplyChecks);
        var rule = Assert.Single(Assert.Single(model.Parsers).Cases); Assert.Empty(rule.NumericChecks); Assert.Null(rule.Temperature);
        Assert.False(rule.Level!.BigEndian); Assert.False(rule.Level.Signed); Assert.Equal(65535, rule.Level.Mask); Assert.Equal(1, rule.Level.Scale); Assert.Null(rule.Level.Curve);
    }

    [Theory]
    [InlineData("attempts", "0")]
    [InlineData("attempts", "65")]
    [InlineData("attempts", "null")]
    [InlineData("retryDelayMs", "-1")]
    [InlineData("retryDelayMs", "60001")]
    [InlineData("output", "1")]
    [InlineData("output", "\"invented\"")]
    [InlineData("requireCharging", "null")]
    [InlineData("chargingKnownOnMissing", "0")]
    public void QuerySequenceRejectsInvalidBudgetsTypesAndOutputModes(string member, string json)
    {
        Reject(root => { Group(root)["sequence"] = Sequence(); Group(root)["sequence"]![member] = JsonNode.Parse(json); });
    }

    [Theory]
    [InlineData("exchange", "\"missing\"")]
    [InlineData("exchange", "null")]
    [InlineData("role", "0")]
    [InlineData("role", "\"writeConfig\"")]
    [InlineData("onMissing", "\"keepReadingForever\"")]
    [InlineData("onMissing", "0")]
    [InlineData("onDisconnected", "null")]
    [InlineData("onSendFailure", "4")]
    [InlineData("onReadFailure", "\"execute\"")]
    public void QueryStepCannotReferenceAnUnknownExchangeRoleOrUnboundedAction(string member, string json)
    {
        Reject(root => { Group(root)["sequence"] = Sequence(); Group(root)["sequence"]!["steps"]![0]![member] = JsonNode.Parse(json); });
    }

    [Fact]
    public void SequenceStepsCannotBeMissingEmptyNullOrContainNullEntries()
    {
        Reject(root => Group(root)["sequence"] = new JsonObject());
        Reject(root => Group(root)["sequence"] = new JsonObject { ["steps"] = null });
        Reject(root => Group(root)["sequence"] = new JsonObject { ["steps"] = new JsonArray() });
        Reject(root => Group(root)["sequence"] = new JsonObject { ["steps"] = new JsonArray((JsonNode?)null) });
        var valid = Parse(root => Group(root)["sequence"] = Sequence());
        Assert.Equal(HidQueryRole.Battery, Assert.Single(Assert.Single(valid.Groups).Sequence!.Steps).Role);
    }

    [Fact]
    public void NewNestedMembersRemainStrictAboutUnknownAndDuplicateProperties()
    {
        Reject(root => { Group(root)["sequence"] = Sequence(); Group(root)["sequence"]!["execute"] = "arbitrary"; });
        Reject(root => { Group(root)["sequence"] = Sequence(); Group(root)["sequence"]!["steps"]![0]!["execute"] = "arbitrary"; });
        var duplicate = Definition.Replace("\"readLength\":33", "\"alternativeReadLengths\":[33],\"alternativeReadLengths\":[33],\"readLength\":33", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize(duplicate));
        var duplicateAction = Definition.Replace("\"key\":\"fixture\"", "\"sequence\":{\"steps\":[{\"exchange\":\"status\",\"role\":\"battery\",\"onMissing\":\"continue\",\"onMissing\":\"retry\"}]},\"key\":\"fixture\"", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize(duplicateAction));
    }

    [Theory]
    [InlineData("[0]")]
    [InlineData("[32769]")]
    [InlineData("[null]")]
    [InlineData("[\"64\"]")]
    public void AlternativeReadLengthsMustBeFiniteValidReportSizes(string json)
    {
        Reject(root => Exchange(root)["alternativeReadLengths"] = JsonNode.Parse(json));
    }

    [Theory]
    [InlineData("invalidReplyDelayMs", "-1")]
    [InlineData("invalidReplyDelayMs", "60001")]
    [InlineData("requireExactWrite", "1")]
    [InlineData("capsInputOutput", "null")]
    [InlineData("traceOutcome", "1")]
    [InlineData("traceOutcome", "null")]
    public void NewTransportControlsRejectInvalidTypesAndDelays(string member, string json)
    {
        Reject(root => Exchange(root)[member] = JsonNode.Parse(json));
    }

    /// <summary>#854 review: a kept reading is shown either asleep or as last known with the query
    /// unavailable, never both; each alone is accepted.</summary>
    [Fact]
    public void AKeptReadingIsEitherAsleepOrStaleNotBoth()
    {
        Reject(root => { Group(root)["markRetainedAsleep"] = true; Group(root)["markRetainedStale"] = true; });
        Reject(root => Group(root)["markRetainedStale"] = 1);
        Reject(root => Group(root)["clearOnPathChange"] = "yes");
        Assert.True(Assert.Single(Parse(root => Group(root)["markRetainedStale"] = true).Groups).MarkRetainedStale);
        Assert.True(Assert.Single(Parse(root => Group(root)["markRetainedAsleep"] = true).Groups).MarkRetainedAsleep);
        Assert.True(Assert.Single(Parse(root => Group(root)["clearOnPathChange"] = true).Groups).ClearOnPathChange);
    }

    [Fact]
    public void FeatureLengthPaddingRequiresAFeatureSendAndDoesNotConflictWithOutputPadding()
    {
        Reject(root => Packet(root)["useFeatureReportLength"] = true);
        Reject(root => { Exchange(root)["sendKind"] = "setFeature"; Packet(root)["useFeatureReportLength"] = true; Packet(root)["useOutputReportLength"] = true; });
        var valid = Parse(root => { Exchange(root)["sendKind"] = "setFeature"; Packet(root)["useFeatureReportLength"] = true; });
        Assert.True(Assert.Single(valid.Exchanges).Packet.UseFeatureReportLength);
    }

    [Fact]
    public void InputOutputCapsPolicyCannotAccidentallyAuthorizeFeatureTraffic()
    {
        Reject(root => { Exchange(root)["capsInputOutput"] = true; Exchange(root)["sendKind"] = "setFeature"; });
        Reject(root => { Exchange(root)["capsInputOutput"] = true; Exchange(root)["readKind"] = "getFeature"; });
        Reject(root => Exchange(root)["ignoredReplyChecks"] = JsonNode.Parse("{\"minLength\":0,\"checks\":[{\"offset\":0,\"allowedValues\":[78]}]}"));
        Reject(root => Exchange(root)["ignoredReplyChecks"] = JsonNode.Parse("{\"minLength\":2,\"checks\":[]}"));
    }

    [Theory]
    [InlineData("scale", "0")]
    [InlineData("scale", "-1")]
    [InlineData("scale", "65536")]
    [InlineData("mask", "-1")]
    [InlineData("mask", "65536")]
    [InlineData("bigEndian", "1")]
    [InlineData("signed", "null")]
    [InlineData("curve", "\"undefined\"")]
    public void NewNumericTransformCannotOverflowOrSelectUnknownCurves(string member, string json)
    {
        Reject(root => Level(root)[member] = JsonNode.Parse(json));
    }

    [Fact]
    public void NumericChecksNeedAFieldOrderedBoundsAndNoNullArrayMembers()
    {
        Reject(root => Rule(root)["numericChecks"] = new JsonArray((JsonNode?)null));
        Reject(root => Rule(root)["numericChecks"] = JsonNode.Parse("[{\"min\":0}]"));
        Reject(root => Rule(root)["numericChecks"] = JsonNode.Parse("[{\"field\":null,\"min\":0}]"));
        Reject(root => Rule(root)["numericChecks"] = JsonNode.Parse("[{\"field\":{\"offset\":3},\"min\":101,\"max\":100}]"));
        var valid = Parse(root => Rule(root)["numericChecks"] = JsonNode.Parse("[{\"field\":{\"offset\":3,\"size\":2,\"bigEndian\":true,\"max\":65535},\"min\":4108}]"));
        Assert.True(Assert.Single(Assert.Single(Assert.Single(valid.Parsers).Cases).NumericChecks).Field.BigEndian);
    }

    [Fact]
    public void CurveIdsReferencesSegmentsAndTablesCannotBeMissingOrAmbiguous()
    {
        Reject(root => root["curves"] = new JsonArray((JsonNode?)null));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[]}]"));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[null]}]"));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[{\"kind\":\"script\"}]}]"));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[{\"kind\":1}]}]"));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[{\"kind\":\"constant\",\"value\":100}]},{\"id\":\"level\",\"segments\":[{\"kind\":\"constant\",\"value\":0}]}]"));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[{\"kind\":\"constant\",\"through\":0,\"value\":0},{\"kind\":\"table\",\"start\":1,\"through\":2,\"values\":[1]},{\"kind\":\"constant\",\"value\":100}]}]"));
        Reject(root => root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[{\"kind\":\"constant\",\"through\":0,\"value\":0},{\"kind\":\"table\",\"start\":1,\"through\":2,\"values\":[1,65536]},{\"kind\":\"constant\",\"value\":100}]}]"));
        var valid = Parse(root => { root["curves"] = JsonNode.Parse("[{\"id\":\"level\",\"segments\":[{\"kind\":\"constant\",\"value\":100}]}]"); Level(root)["curve"] = "level"; });
        Assert.Equal("level", Assert.Single(valid.Curves).Id);
    }

    [Fact]
    public void PagesAndDongleIdentitiesKeepUsbBoundsAndRejectDuplicates()
    {
        Reject(root => Filter(root)["pages"] = JsonNode.Parse("[65536]"));
        Reject(root => Filter(root)["pages"] = JsonNode.Parse("[65376,65376]"));
        Reject(root => Group(root)["donglePids"] = JsonNode.Parse("[-1]"));
        Reject(root => Group(root)["donglePids"] = JsonNode.Parse("[8193,8193]"));
        Reject(root => Group(root)["maxCandidatesPerPid"] = 0);
        Reject(root => Group(root)["choose"] = "mergeUnbounded");
    }

    [Fact]
    public void SequenceRequiresExactlyOneBatteryAndAtMostOneChargingRole()
    {
        Reject(root => Group(root)["sequence"] = JsonNode.Parse("{\"steps\":[{\"exchange\":\"status\",\"role\":\"link\"}]}"));
        Reject(root => Group(root)["sequence"] = JsonNode.Parse("{\"steps\":[{\"exchange\":\"status\",\"role\":\"battery\"},{\"exchange\":\"status\",\"role\":\"battery\"}]}"));
        Reject(root => Group(root)["sequence"] = JsonNode.Parse("{\"requireCharging\":true,\"steps\":[{\"exchange\":\"status\",\"role\":\"battery\"}]}"));
        Reject(root => Group(root)["sequence"] = JsonNode.Parse("{\"steps\":[{\"exchange\":\"status\",\"role\":\"battery\"},{\"exchange\":\"status\",\"role\":\"charging\"},{\"exchange\":\"status\",\"role\":\"charging\"}]}"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(400, 0)]
    [InlineData(1200, 2)]
    [InlineData(2000, 2)]
    [InlineData(2800, 4)]
    [InlineData(3648, 5)]
    public void FlightLowVoltageLinearSegmentUsesPythonRoundToEven(int input, int expected)
    {
        var curve = new HidValueCurve { Id = "low-flight", Segments = [new() { Kind = HidCurveKind.Linear, Scale = 0.00125 }] };
        Assert.Equal(expected, HidValueCurves.Evaluate(curve, input));
    }

    [Fact]
    public void CurveTablesUseExactIntegerSamplesAndExplicitFinalSegment()
    {
        var model = Parse(root => root["curves"] = JsonNode.Parse("[{\"id\":\"samples\",\"segments\":[{\"kind\":\"constant\",\"through\":3648,\"value\":5},{\"kind\":\"table\",\"start\":3649,\"through\":3651,\"values\":[5,7,6]},{\"kind\":\"constant\",\"value\":100}]}]"));
        var curve = Assert.Single(model.Curves);
        Assert.Equal(5, HidValueCurves.Evaluate(curve, 3649)); Assert.Equal(7, HidValueCurves.Evaluate(curve, 3650));
        Assert.Equal(6, HidValueCurves.Evaluate(curve, 3651)); Assert.Equal(100, HidValueCurves.Evaluate(curve, 3652));
    }

    [Fact]
    public void SignedTemperatureBigEndianVoltageAndScaledLevelRemainDistinctNumericFields()
    {
        var parser = new HidReplyParserDefinition
        {
            Id = "independent-fields", Cases = [new()
            {
                MinLength = 5, Level = new() { Offset = 0, Min = 0, Max = 20, Scale = 5 },
                Voltage = new() { Offset = 1, Size = 2, BigEndian = true, Min = 0, Max = 65535 },
                Temperature = new() { Offset = 3, Size = 2, Signed = true, Min = -32768, Max = 32767 }
            }]
        };
        var reading = HidReplyDecoder.Parse(parser, [17, 0x0f, 0x3c, 0xfb, 0xff]);
        Assert.Equal(85, reading?.Level); Assert.Equal(3900, reading?.Voltage); Assert.Equal(-5, reading?.Temperature);
        Assert.Null(HidReplyDecoder.Parse(parser, [21, 0x0f, 0x3c, 0xfb, 0xff]));
        Assert.Null(HidReplyDecoder.Parse(parser, [17, 0x0f, 0x3c, 0xfb]));
    }
    private static JsonObject Sequence() => JsonNode.Parse("{\"steps\":[{\"exchange\":\"status\",\"role\":\"battery\"}]}")!.AsObject();
    private static JsonNode Group(JsonObject root) => root["groups"]![0]!;
    private static JsonNode Exchange(JsonObject root) => root["exchanges"]![0]!;
    private static JsonNode Packet(JsonObject root) => Exchange(root)["packet"]!;
    private static JsonNode Filter(JsonObject root) => Group(root)["bindings"]![0]!["filter"]!;
    private static JsonNode Rule(JsonObject root) => root["parsers"]![0]!["cases"]![0]!;
    private static JsonNode Level(JsonObject root) => Rule(root)["level"]!;
    private static HidProtocolDefinition Parse(Action<JsonObject> mutate) { var root = JsonNode.Parse(Definition)!.AsObject(); mutate(root); return ProtocolJson.Deserialize(root.ToJsonString()); }
    private static void Reject(Action<JsonObject> mutate) => Assert.Throws<JsonException>(() => Parse(mutate));
}

