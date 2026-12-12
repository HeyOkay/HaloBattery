using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Providers.Generic;

namespace HaloBattery.Tests;

public sealed class GenericHidSchemaTests
{
    // A source-backed AM Infinity fixture. It is parsed only; no HID is created.
    private const string Definition = """
        {"schemaVersion":1,"name":"am_infinity","sources":["providers/am_infinity.py"],"vendorIds":[12625],"groups":[{"key":"am_infinity","name":"AM Infinity 8K Mouse","bindings":[{"pid":20487,"exchange":"status","filter":{"page":65535,"usage":2}}]}],"exchanges":[{"id":"status","packet":{"prefix":"00 f7","length":65},"reportId":5,"readLength":65,"parser":"charge"}],"parsers":[{"id":"charge","cases":[{"minLength":4,"level":{"offset":3,"min":1,"max":100}}]}]}
        """;

    [Theory]
    [InlineData("am_infinity")]
    [InlineData("arbiter")]
    [InlineData("gwolves")]
    [InlineData("machenike")]
    [InlineData("ninjutso_sora_v3")]
    [InlineData("ninjutso_sprime")]
    [InlineData("redsquare")]
    [InlineData("royal_kludge")]
    public void EveryReviewedDefinitionUsesTheStrictSourceGeneratedSchema(string name)
    {
        var path = Path.Combine(ProviderContractTests.FindRepository(), "src", "HaloBattery.Core", "Providers", "Definitions", name + ".json");
        var model = ProtocolJson.Deserialize(File.ReadAllText(path, Encoding.UTF8));
        Assert.Equal(name, model.Name);
        var encoded = JsonSerializer.Serialize(model, ProtocolJsonContext.Default.HidProtocolDefinition);
        var restored = ProtocolJson.Deserialize(encoded);
        Assert.Equal(model.Groups.Select(group => group.Key), restored.Groups.Select(group => group.Key));
        Assert.Equal(model.Exchanges.Select(exchange => exchange.Id), restored.Exchanges.Select(exchange => exchange.Id));
    }

    [Theory]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":\"1\"")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":1.0")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":true")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":2")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":1,\"unexpected\":0")]
    [InlineData("\"page\":65535", "\"page\":65535,\"unexpected\":0")]
    [InlineData("\"page\":65535", "\"page\":\"65535\"")]
    [InlineData("\"page\":65535", "\"page\":65536")]
    [InlineData("\"pid\":20487", "\"pid\":-1")]
    [InlineData("\"readLength\":65", "\"readLength\":4097")]
    [InlineData("\"readLength\":65", "\"readLength\":0")]
    [InlineData("\"readLength\":65", "\"readLength\":65,\"attempts\":0")]
    [InlineData("\"readLength\":65", "\"readLength\":65,\"sendKind\":0")]
    [InlineData("\"readLength\":65", "\"readLength\":65,\"sendKind\":\"setConfig\"")]
    [InlineData("\"prefix\":\"00 f7\"", "\"prefix\":\"00 f\"")]
    [InlineData("\"prefix\":\"00 f7\"", "\"prefix\":null")]
    [InlineData("\"offset\":3", "\"offset\":3,\"size\":4")]
    [InlineData("\"max\":100", "\"max\":256")]
    [InlineData("\"min\":1", "\"min\":101")]
    [InlineData("\"minLength\":4", "\"minLength\":4,\"exactLength\":3")]
    [InlineData("\"minLength\":4", "\"minLength\":4,\"offsets\":[]")]
    [InlineData("\"minLength\":4", "\"minLength\":4,\"outcome\":1")]
    public void WrongTypesUnknownMembersDuplicateKeysAndInvalidBoundsFailClosed(string oldValue, string replacement)
    {
        Assert.Contains(oldValue, Definition);
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize(Definition.Replace(oldValue, replacement, StringComparison.Ordinal)));
    }

    [Fact]
    public void OmittedOptionalMembersKeepDefaultsWhileExplicitNullsRemainInvalid()
    {
        var model = ProtocolJson.Deserialize(Definition);
        var exchange = Assert.Single(model.Exchanges);
        Assert.Equal(1, exchange.Attempts); Assert.Equal(1, exchange.ReadsPerAttempt);
        Assert.True(exchange.NegativeSendFails);
        Assert.Empty(exchange.AlternativeSendLengths); Assert.Empty(exchange.AttemptReadDelaysMs);
        Assert.Empty(exchange.Packet.Patches);
        var group = Assert.Single(model.Groups);
        Assert.Equal("mouse", group.Kind); Assert.Equal("", group.CableVia);
        Assert.Equal(HidGroupSelection.FirstPerPid, group.Selection);
        var rule = Assert.Single(Assert.Single(model.Parsers).Cases);
        Assert.Equal(new[] { 0 }, rule.Offsets);
        Assert.Empty(rule.Checks); Assert.Empty(rule.ValidationChecks);
        Assert.True(rule.ChargingKnown); Assert.True(rule.StopOnMatch);
        Assert.True(rule.OnlyIfAllowFull); Assert.Equal(1, rule.Level!.Size);
        Reject(root => Rule(root)["offsets"] = null);
        Reject(root => Rule(root)["checks"] = null);
        Reject(root => Packet(root)["patches"] = null);
        Reject(root => root["exchanges"]![0]!["attemptReadDelaysMs"] = null);
        Reject(root => root["groups"]![0]!["kind"] = null);
        Reject(root => root["rateLimitSeconds"] = 1);
    }

    [Fact]
    public void MissingRequiredDataAndNullArrayMembersAreRejectedBeforeAnyConsumerUsesThem()
    {
        Reject(root => root.Remove("name"));
        Reject(root => root["sources"] = null);
        Reject(root => root["sources"] = new JsonArray());
        Reject(root => root["groups"] = new JsonArray((JsonNode?)null));
        Reject(root => root["parsers"]![0]!["cases"] = new JsonArray((JsonNode?)null));
        Reject(root => root["groups"]![0]!["bindings"] = null);
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize("null"));
    }

    [Fact]
    public void IdsAndReferencesCannotSilentlySelectAnotherProtocol()
    {
        Reject(root => root["exchanges"]![0]!["parser"] = "missing");
        Reject(root => root["groups"]![0]!["bindings"]![0]!["exchange"] = "missing");
        Reject(root => root["groups"]![0]!["optionalChargingExchange"] = "missing");
        Reject(root => root["groups"]![0]!["bindings"]![0]!["vid"] = 0x33e4);
        Reject(root => root["vendorIds"]!.AsArray().Add(12625));
        Reject(root => root["parsers"]!.AsArray().Add(root["parsers"]![0]!.DeepClone()));
        Reject(root => root["groups"]!.AsArray().Add(root["groups"]![0]!.DeepClone()));
        Reject(root => root["groups"]![0]!["bindings"]!.AsArray().Add(root["groups"]![0]!["bindings"]![0]!.DeepClone()));
    }

    [Fact]
    public void PatchesMustFitEveryWireLengthAndHaveExactlyOneByteSource()
    {
        Reject(root => Packet(root)["length"] = 1);
        Reject(root => root["exchanges"]![0]!["alternativeSendLengths"] = new JsonArray(1));
        Reject(root => Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":65,\"value\":1}]"));
        Reject(root => Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":2}]"));
        Reject(root => Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":2,\"value\":0,\"echoCommand\":true}]"));
        Reject(root => Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":2,\"cableValue\":0}]"));
        Reject(root => Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":2,\"echoCommand\":true}]"));
        Reject(root => Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":2,\"value\":256}]"));
        Reject(root =>
        {
            Packet(root)["patches"] = JsonNode.Parse("[{\"offset\":64,\"value\":0}]");
            root["exchanges"]![0]!["alternativeSendLengths"] = new JsonArray(64);
        });
    }

    [Fact]
    public void HeaderChecksAndFieldsRejectAmbiguousOrUnboundedDefinitions()
    {
        Reject(root => Rule(root)["checks"] = JsonNode.Parse("[{\"offset\":0,\"mask\":256}]"));
        Reject(root => Rule(root)["checks"] = JsonNode.Parse("[{\"offset\":0,\"allowedValues\":[-1]}]"));
        Reject(root => Rule(root)["checks"] = JsonNode.Parse("[{\"offset\":0,\"echoCommand\":true}]"));
        Reject(root => Rule(root)["charging"] = JsonNode.Parse("{\"constant\":true,\"offset\":0}"));
        Reject(root => Rule(root)["charging"] = JsonNode.Parse("{}"));
        Reject(root => Rule(root)["charging"] = JsonNode.Parse("{\"constant\":false,\"values\":[1]}"));
        Reject(root => root["parsers"]![0]!["stripPrefix"] = JsonNode.Parse("{\"prefix\":[7,5],\"minLength\":1}"));
        Reject(root => root["groups"]![0]!["bindings"]![0]!["filter"]!["featureLength"] = JsonNode.Parse("{}"));
        Reject(root => root["groups"]![0]!["bindings"]![0]!["filter"]!["featureLength"] = JsonNode.Parse("{\"min\":65,\"max\":64}"));
    }

    [Fact]
    public void Utf8StreamsRemainOwnedByTheCallerAndInvalidEncodingDoesNotBecomeAName()
    {
        using var valid = new MemoryStream(Encoding.UTF8.GetBytes(Definition));
        Assert.Equal("am_infinity", ProtocolJson.Deserialize(valid).Name);
        Assert.True(valid.CanRead);
        using var invalid = new MemoryStream(new byte[] { 0x7b, 0x22, 0xff, 0x22, 0x7d });
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize(invalid));
        Assert.True(invalid.CanRead);
    }

    [Fact]
    public void SourceGeneratedContextDoesNotPermitIntegerEnumFallback()
    {
        var invalid = Definition.Replace("\"readLength\":65", "\"readLength\":65,\"sendKind\":1", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(invalid, ProtocolJsonContext.Default.HidProtocolDefinition));
    }

    [Fact]
    public void DecoderBoundsChecksCannotOverflowEvenForManuallyConstructedRules()
    {
        var parser = new HidReplyParserDefinition
        {
            Id = "bounded",
            Cases = [new() { Offsets = [int.MaxValue], Level = new() { Offset = int.MaxValue } }]
        };
        Assert.Null(HidReplyDecoder.Parse(parser, [1, 2, 3, 4]));
        parser = new() { Id = "negative", Cases = [new() { Level = new() { Offset = int.MinValue } }] };
        Assert.Null(HidReplyDecoder.Parse(parser, [1, 2, 3, 4]));
    }

    [Fact]
    public void NullableLevelAndChargingKnowledgeAreIndependentContractFields()
    {
        var parser = new HidReplyParserDefinition
        {
            Id = "offline",
            Cases = [new() { Connected = new() { Constant = false }, ChargingKnown = true, Outcome = HidReplyOutcome.Asleep }]
        };
        var result = Assert.IsType<ParsedHidStatus>(HidReplyDecoder.Parse(parser, []));
        Assert.Null(result.Level); Assert.True(result.ChargingKnown); Assert.False(result.Online);
        Assert.Equal("asleep", result.State);
    }

    private static JsonNode Packet(JsonObject root) => root["exchanges"]![0]!["packet"]!;
    private static JsonNode Rule(JsonObject root) => root["parsers"]![0]!["cases"]![0]!;
    private static void Reject(Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(Definition)!.AsObject();
        mutate(root);
        Assert.Throws<JsonException>(() => ProtocolJson.Deserialize(root.ToJsonString()));
    }
}
