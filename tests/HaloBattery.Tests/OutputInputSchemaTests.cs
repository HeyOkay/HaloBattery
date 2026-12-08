using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Providers.Generic;

namespace HaloBattery.Tests;

public sealed class OutputInputSchemaTests
{
    // Deliberately minimal parsed-only fixture. It never authorizes or opens a HID device.
    private const string Definition = """
        {"schemaVersion":1,"name":"output-fixture","sources":["test-only schema fixture"],"vendorIds":[1133],"groups":[{"key":"fixture","name":"Fixture","bindings":[{"pid":2849,"exchange":"status"}]}],"exchanges":[{"id":"status","packet":{"prefix":"50 23","length":64},"sendKind":"output","readKind":"input","readLength":64,"readTimeoutMs":150,"parser":"reply"}],"parsers":[{"id":"reply","cases":[{"minLength":14,"level":{"offset":12,"min":1,"max":100}}]}]}
        """;

    [Fact]
    public void NewFeaturesDefaultToInertAndDoNotAlterBatch1ExchangeDefaults()
    {
        var model = ProtocolJson.Deserialize(Definition);
        var group = Assert.Single(model.Groups); var exchange = Assert.Single(model.Exchanges);
        Assert.False(group.EmitAll); Assert.False(group.MergeByReplyIdentity); Assert.False(group.NameFromProduct);
        Assert.False(group.TrimProductName); Assert.False(group.WakeOnlyWithLevel); Assert.False(group.ProductAfterDedup);
        Assert.Null(group.StatusProvider); Assert.Null(group.Ranking); Assert.Empty(group.ReplyIdentities);
        Assert.False(exchange.SetBlocking); Assert.Equal(0, exchange.DrainMax); Assert.Equal(0, exchange.DrainTimeoutMs);
        Assert.Null(exchange.StopAfterReplyChecks); Assert.Equal(HidDeadlineScope.Attempt, exchange.DeadlineScope);
        Assert.False(exchange.Packet.UseOutputReportLength); Assert.Equal(32, exchange.Packet.FallbackLength);
        Assert.Equal(1, exchange.Attempts); Assert.Equal(1, exchange.ReadsPerAttempt);
        Assert.True(exchange.NegativeSendFails);
    }

    [Theory]
    [InlineData("drainMax", "-1")]
    [InlineData("drainMax", "1025")]
    [InlineData("drainMax", "null")]
    [InlineData("drainTimeoutMs", "-1")]
    [InlineData("drainTimeoutMs", "60001")]
    [InlineData("monotonicDeadline", "true")]
    [InlineData("monotonicDeadline", "null")]
    [InlineData("monotonicDeadline", "1")]
    [InlineData("setBlocking", "0")]
    [InlineData("setBlocking", "null")]
    [InlineData("deadlineScope", "1")]
    [InlineData("deadlineScope", "\"forever\"")]
    [InlineData("deadlineScope", "\"exchange\"")]
    public void NewExchangeMembersRejectInvalidTypesRangesAndUnboundedScope(string key, string json)
    {
        Reject(root => Exchange(root)[key] = JsonNode.Parse(json));
    }

    [Fact]
    public void DrainRequiresInputReadsWithABoundedNonzeroTimeout()
    {
        Reject(root => Exchange(root)["drainMax"] = 64);
        Reject(root => { Exchange(root)["drainMax"] = 64; Exchange(root)["drainTimeoutMs"] = 5; Exchange(root)["readKind"] = "getFeature"; });
        var valid = Parse(root => { Exchange(root)["drainMax"] = 64; Exchange(root)["drainTimeoutMs"] = 5; });
        Assert.Equal(64, Assert.Single(valid.Exchanges).DrainMax);
    }

    [Theory]
    [InlineData("{\"minLength\":0,\"checks\":[{\"offset\":4,\"allowedValues\":[6]}]}")]
    [InlineData("{\"minLength\":5,\"checks\":[]}")]
    [InlineData("{\"minLength\":5,\"checks\":null}")]
    [InlineData("{\"minLength\":5,\"checks\":[null]}")]
    [InlineData("{\"minLength\":5,\"checks\":[{\"offset\":4,\"allowedValues\":[256]}]}")]
    [InlineData("{\"minLength\":5,\"checks\":[{\"offset\":4,\"echoCommand\":true}]}")]
    [InlineData("{\"minLength\":5,\"checks\":[{\"offset\":4,\"allowedValues\":[6]}],\"execute\":\"arbitrary\"}")]
    [InlineData("{\"minLength\":5,\"minLength\":5,\"checks\":[{\"offset\":4,\"allowedValues\":[6]}]}")]
    public void ReplyStopChecksRemainStrictAndCannotInferACommand(string stop)
    {
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize(Definition.Replace("\"readLength\":64", "\"stopAfterReplyChecks\":" + stop + ",\"readLength\":64", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("page", "65536")]
    [InlineData("usage", "-1")]
    [InlineData("pageWeight", "1025")]
    [InlineData("usageWeight", "-1")]
    [InlineData("interfaceCeiling", "256")]
    [InlineData("preferredInterface", "-1")]
    [InlineData("preferredInterface", "\"3\"")]
    public void EndpointRankingDoesNotAcceptInvalidUsbMetadataOrScores(string key, string json)
    {
        Reject(root => Group(root)["ranking"] = new JsonObject { [key] = JsonNode.Parse(json) });
    }

    [Fact]
    public void RankedOrderNeedsAnExplicitRankingAndWeightedFieldsNeedTheirSelectors()
    {
        Reject(root => Group(root)["order"] = "ranked");
        Reject(root => Group(root)["ranking"] = new JsonObject { ["pageWeight"] = 100 });
        Reject(root => Group(root)["ranking"] = new JsonObject { ["usageWeight"] = 50 });
        var valid = Parse(root => { Group(root)["order"] = "ranked"; Group(root)["ranking"] = JsonNode.Parse("{\"page\":65280,\"pageWeight\":100,\"usage\":1,\"usageWeight\":50,\"interfaceCeiling\":10}"); });
        Assert.Equal(HidGroupOrder.Ranked, Assert.Single(valid.Groups).Order);
    }

    [Fact]
    public void ReplyIdentityMergeRequiresAllReadingsBoundPidsAndOneFallbackPerPid()
    {
        Reject(root => Group(root)["mergeByReplyIdentity"] = true);
        Reject(root => { Group(root)["emitAll"] = true; Group(root)["mergeByReplyIdentity"] = true; });
        Reject(root => Group(root)["replyIdentities"] = JsonNode.Parse("[{\"pid\":2849,\"model\":80,\"key\":\"a\",\"name\":\"A\"}]"));
        Reject(root => Group(root)["replyIdentities"] = JsonNode.Parse("[{\"pid\":2850,\"key\":\"a\",\"name\":\"A\"}]"));
        Reject(root => Group(root)["replyIdentities"] = JsonNode.Parse("[{\"pid\":2849,\"key\":\"a\",\"name\":\"A\"},{\"pid\":2849,\"key\":\"b\",\"name\":\"B\"}]"));
        Reject(root => Group(root)["replyIdentities"] = JsonNode.Parse("[{\"pid\":2849,\"model\":256,\"key\":\"a\",\"name\":\"A\"},{\"pid\":2849,\"key\":\"b\",\"name\":\"B\"}]"));
        Reject(root => Group(root)["replyIdentities"] = new JsonArray((JsonNode?)null));
        var valid = Parse(root =>
        {
            Group(root)["emitAll"] = true; Group(root)["mergeByReplyIdentity"] = true;
            Group(root)["replyIdentities"] = JsonNode.Parse("[{\"pid\":2849,\"model\":80,\"key\":\"a\",\"name\":\"A\"},{\"pid\":2849,\"key\":\"b\",\"name\":\"B\"}]");
        });
        Assert.Equal(2, Assert.Single(valid.Groups).ReplyIdentities.Length);
    }

    [Fact]
    public void DynamicPacketLengthIsLimitedToOutputAndCannotCombineWithAlternativeLengths()
    {
        Reject(root => { Packet(root)["useOutputReportLength"] = true; Exchange(root)["sendKind"] = "setFeature"; });
        Reject(root => { Packet(root)["useOutputReportLength"] = true; Exchange(root)["alternativeSendLengths"] = new JsonArray(64); });
        Reject(root => { Packet(root)["useOutputReportLength"] = true; Exchange(root)["alternativeSendLengths"] = null; });
        Reject(root => Packet(root)["fallbackLength"] = 0);
        Reject(root => Packet(root)["fallbackLength"] = 4097);
        var valid = Parse(root => Packet(root)["useOutputReportLength"] = true);
        Assert.True(Assert.Single(valid.Exchanges).Packet.UseOutputReportLength);
        valid.Exchanges[0].AlternativeSendLengths = null!;
        Assert.Throws<JsonException>(() => ProtocolJson.Validate(valid));
    }

    [Fact]
    public void DeferredProductGateCannotBypassPathDeduplication()
    {
        Reject(root => Group(root)["productAfterDedup"] = true);
        var valid = Parse(root => { Group(root)["productAfterDedup"] = true; Group(root)["deduplicatePaths"] = true; });
        Assert.True(Assert.Single(valid.Groups).ProductAfterDedup);
    }

    private static JsonNode Group(JsonObject root) => root["groups"]![0]!;
    private static JsonNode Exchange(JsonObject root) => root["exchanges"]![0]!;
    private static JsonNode Packet(JsonObject root) => Exchange(root)["packet"]!;
    private static HidProtocolDefinition Parse(Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(Definition)!.AsObject(); mutate(root); return ProtocolJson.Deserialize(root.ToJsonString());
    }
    private static void Reject(Action<JsonObject> mutate) => Assert.Throws<JsonException>(() => Parse(mutate));
}

