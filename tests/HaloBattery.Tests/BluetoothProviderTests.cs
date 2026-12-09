using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;

namespace HaloBattery.Tests;

/// <summary>Port of the #608 cases in tests/test_bluetooth_provider.py: Windows' charging state.</summary>
public sealed class BluetoothProviderTests
{
    private const string Mac = "AABBCCDDEEFF";
    private const string Root = "BTHENUM\\DEV_" + Mac + "\\7&123";
    private const string Key = "bt:" + Mac;
    private const string Battery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string Connection = "{83DA6326-97A6-4088-9453-A1923F573B29} 15";

    private static JsonObject Snapshot(int? level = 75, bool connected = true, string mac = Mac)
    {
        string root = "BTHENUM\\DEV_" + mac + "\\7&123";
        var props = new JsonArray();
        if (level is not null) props.Add(new JsonObject { ["id"] = root, ["key"] = Battery, ["data"] = level });
        props.Add(new JsonObject { ["id"] = root, ["key"] = Connection, ["data"] = true });
        return new JsonObject
        {
            ["devs"] = new JsonArray(new JsonObject { ["id"] = root, ["name"] = "Windows Headset", ["status"] = "OK" }),
            ["props"] = props,
            ["aep"] = new JsonArray(new JsonObject { ["addr"] = mac, ["conn"] = connected, ["err"] = null, ["le"] = false, ["cls"] = 0x0404 }),
            ["aep_error"] = null
        };
    }

    private static JsonObject Charge(string id, JsonNode? data) => new() { ["id"] = id, ["key"] = BluetoothPnpProvider.ChargeKey, ["data"] = data };

    private static IReadOnlyList<DeviceStatus> Group(JsonObject data)
    {
        using var document = JsonDocument.Parse(data.ToJsonString());
        return BluetoothPnpProvider.GroupDevices(document.RootElement);
    }

    [Fact]
    public void ChargingStateIsGroupedByAddressAndRefreshes()
    {
        var provider = new BluetoothPnpProvider();
        var data = Snapshot();
        const string otherMac = "112233445566";
        var other = Snapshot(40, mac: otherMac);
        foreach (string name in new[] { "devs", "props", "aep" })
            foreach (var item in other[name]!.AsArray().ToArray()) data[name]!.AsArray().Add(item!.DeepClone());
        // The level can be on the root and the charging property on a service node.
        var charge = Charge("BTHENUM\\{0000111E-0000-1000-8000-00805F9B34FB}\\7&1&0&" + Mac + "_C00000000", 1);
        data["props"]!.AsArray().Add(charge);
        var statuses = provider.Handle(data.ToJsonString())!.ToDictionary(s => s.Key);
        Assert.True(statuses[Key].Charging);
        Assert.True(statuses[Key].ChargingKnown);
        Assert.False(statuses["bt:" + otherMac].Charging);
        Assert.True(statuses["bt:" + otherMac].ChargingKnown);
        charge["data"] = 0;
        Assert.False(provider.Handle(data.ToJsonString())!.Single(s => s.Key == Key).Charging);
    }

    public static TheoryData<string> UnknownStates => new() { "[2]", "[255]", "[true]", "[1.0]", "[\"1\"]", "[null]", "[0, 1]" };

    [Theory]
    [MemberData(nameof(UnknownStates))]
    public void UnknownInvalidAndConflictingChargingStates(string values)
    {
        var data = Snapshot();
        foreach (var value in JsonNode.Parse(values)!.AsArray()) data["props"]!.AsArray().Add(Charge(Root, value?.DeepClone()));
        var status = Assert.Single(Group(data));
        Assert.Equal(75, status.Level);
        Assert.False(status.Charging);
        Assert.False(status.ChargingKnown);
    }

    [Fact]
    public void TheWindowsPropertyNameIsAcceptedToo()
    {
        var data = Snapshot();
        data["props"]!.AsArray().Add(new JsonObject { ["id"] = Root, ["key"] = "System.Devices.ChargingState", ["data"] = 1 });
        Assert.True(Assert.Single(Group(data)).Charging);
    }

    [Theory]
    [InlineData("cached")]
    [InlineData("disconnected")]
    [InlineData("empty")]
    public void CachedLevelOrLostConnectionClearsCharging(string next)
    {
        var provider = new BluetoothPnpProvider();
        var first = Snapshot();
        first["props"]!.AsArray().Add(Charge(Root, 1));
        Assert.True(provider.Handle(first.ToJsonString())![0].Charging);
        JsonObject data = next switch { "cached" => Snapshot(null), "disconnected" => Snapshot(connected: false), _ => new JsonObject() };
        if (data.ContainsKey("props")) data["props"]!.AsArray().Add(Charge(Root, 1));
        var stale = Assert.Single(provider.Handle(data.ToJsonString())!);
        Assert.False(stale.Online);
        Assert.False(stale.Charging);
        Assert.False(stale.ChargingKnown);
    }
}
