using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;

namespace HaloBattery.Tests.Golden;

internal static class BluetoothStateWaveOneFixtures
{
    private const string Key = "bt:AABBCCDDEEFF";
    internal static IReadOnlyDictionary<string, IReadOnlyList<object?>> Replay(string fullTest)
    {
        var outputs = new Dictionary<string, List<object?>>();
        var clock = new OsWaveOneAdapters.Clock { UnixSeconds = 1000 };
        var provider = new BluetoothPnpProvider(clock: clock);
        void Record(string callable, object input, object? result)
        {
            if (!outputs.TryGetValue(callable, out var values)) outputs[callable] = values = [];
            values.Add(new Dictionary<string, object?> { ["input"] = input, ["expected"] = new Dictionary<string, object?> { ["return"] = result } });
        }
        void Merge(params DeviceStatus[] fresh) => Record("BluetoothProvider.merge", new { fresh = OsWaveOneAdapters.Statuses(fresh) }, OsWaveOneAdapters.Statuses(provider.Merge(fresh)));
        void Deadline()
        {
            var value = provider.NextPhoneGraceDeadline();
            // Extractor refuses no-input/None output observations.
            if (value is not null) Record("BluetoothProvider.next_phone_grace_deadline", new { }, value);
        }
        void Expire(object? owner = null)
        {
            var result = provider.ExpirePhoneGraces(owner);
            // Python nonempty expiry logs via logging's real clock; exporter rejects that
            // outer frame. No-change expiry has no logging and is the frozen observation.
            if (owner is null && result is null) Record("BluetoothProvider.expire_phone_graces", new { owner = (object?)null }, null);
        }
        DeviceStatus Phone(bool source = false) => new(Key, "Phone", 75, Source: source ? "bluetooth" : "", Kind: "phone");
        string Raw(bool connected = true) => JsonSerializer.Serialize(new
        {
            devs = new[] { new { id = "BTHENUM\\DEV_AABBCCDDEEFF\\7&123", name = "Phone", status = "OK" } },
            props = new object[] { new { id = "BTHENUM\\DEV_AABBCCDDEEFF\\7&123", key = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", data = 75 }, new { id = "BTHENUM\\DEV_AABBCCDDEEFF\\7&123", key = "{83DA6326-97A6-4088-9453-A1923F573B29} 15", data = true } },
            aep = new[] { new { addr = "AABBCCDDEEFF", conn = connected, le = false, cls = 0x0203 } }
        });
        switch (fullTest.Split('.')[^1])
        {
            case "test_expiry_preserves_unrelated_misses_and_published_status":
            {
                var headset = new DeviceStatus("bt:headset", "Headset", 60, Source: "bluetooth", Kind: "headset");
                Merge(Phone(true), headset); clock.UnixSeconds = 1002; Merge(headset); clock.UnixSeconds = 1018; Merge();
                clock.UnixSeconds = 1032; Expire(); Expire(); Merge(); break;
            }
            case "test_failed_snapshot_does_not_repeat_expiry_or_restore_other_devices":
            {
                var headset = new DeviceStatus("bt:headset", "Headset", 60, Source: "bluetooth");
                Merge(Phone(), headset); clock.UnixSeconds = 1002; Merge(headset); clock.UnixSeconds = 1020; provider.Handle("{}");
                clock.UnixSeconds = 1032; Expire(); Deadline(); foreach (int at in new[] { 33, 78, 138 }) { clock.UnixSeconds = 1000 + at; Expire(); } break;
            }
            case "test_expiring_one_phone_preserves_another_phones_deadline":
            {
                var second = new DeviceStatus("bt:second", "Other phone", 60, Kind: "phone");
                Merge(Phone(), second); clock.UnixSeconds = 1002; Merge(second); clock.UnixSeconds = 1010; Merge();
                clock.UnixSeconds = 1032; Expire(); Deadline(); clock.UnixSeconds = 1040; Expire(); Deadline(); break;
            }
            case "test_expired_missing_phone_cannot_start_another_grace":
                provider.Handle(Raw()); clock.UnixSeconds = 1002; provider.Handle(Raw(false)); clock.UnixSeconds = 1032; provider.Handle(Raw(false));
                clock.UnixSeconds = 1078; provider.Handle(Raw(false)); Deadline(); clock.UnixSeconds = 1090; provider.Handle(Raw()); clock.UnixSeconds = 1092; provider.Handle(Raw(false)); Deadline(); break;
            case "test_retired_owner_cannot_expire_successor_state":
            {
                object old = new(), current = new(); provider.Claim(old); provider.Handle(Raw(), old); clock.UnixSeconds = 1002; provider.Handle(Raw(false), old);
                provider.Release(old); provider.Claim(current); clock.UnixSeconds = 1032; Expire(old); Deadline(); Expire(current); Expire(current); break;
            }
            case "test_failures_between_real_misses_do_not_remove_or_reset_device":
            {
                var data = JsonNodeSnapshot(); provider.Handle(data); provider.Handle("{\"devs\":[],\"props\":[],\"aep\":[]}");
                for (int repeat = 0; repeat < 3; repeat++) Record("BluetoothProvider.merge", new { fresh = (object?)null }, OsWaveOneAdapters.Statuses(provider.Merge(null)));
                provider.Handle("{\"devs\":[],\"props\":[],\"aep\":[]}"); break;
            }
            default: throw new InvalidOperationException("Missing Bluetooth state fixture " + fullTest);
        }
        return outputs.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<object?>)pair.Value);
    }
    private static string JsonNodeSnapshot() => "{\"devs\":[{\"id\":\"BTHENUM\\\\DEV_AABBCCDDEEFF\\\\7&123\",\"name\":\"Windows Headset\",\"status\":\"OK\"}],\"props\":[{\"id\":\"BTHENUM\\\\DEV_AABBCCDDEEFF\\\\7&123\",\"key\":\"{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2\",\"data\":75},{\"id\":\"BTHENUM\\\\DEV_AABBCCDDEEFF\\\\7&123\",\"key\":\"{83DA6326-97A6-4088-9453-A1923F573B29} 15\",\"data\":true}],\"aep\":[{\"addr\":\"AABBCCDDEEFF\",\"conn\":true,\"le\":false,\"cls\":1028}]}";
}
