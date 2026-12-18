using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Full named fixture phases rebuilt from tests/test_flydigi_standalone.py (#614), never from
/// golden outputs: FakePad (test_device_pr216_flydigi.FakePad) answers queued reports once the
/// architecture and info requests were written, XInputGetState is a fake returning 1167
/// (not connected) by default, and time.monotonic is the fixture's own clock.</summary>
internal static class FlydigiStandaloneFixtures
{
    /// <summary>Tests where Python replaced the pad's read or open_path with a mock, so the recorder
    /// saw no read I/O for read_battery: these records replay through the fixture, not the transcript.</summary>
    internal static readonly HashSet<string> MockedIoTests = new(StringComparer.Ordinal)
    {
        "test_device_cannot_be_opened", "test_device_disappears_during_read_and_next_poll_recovers", "test_silent_endpoint_waits_15_seconds_after_read_timeouts",
    };
    internal static bool Grouped(GoldenObservation observation) => observation.Provider == "flydigi" && observation.Test.StartsWith("test_flydigi_standalone.", StringComparison.Ordinal)
        && (observation.Callable is "FlydigiProvider.poll" or "FlydigiProvider.legacy_key_aliases"
            || (observation.Callable == "read_battery" && MockedIoTests.Contains(observation.Test.Split('.')[^1])));

    private static readonly byte[] Path = Encoding.ASCII.GetBytes("\\\\?\\hid#vid_37d7&pid_2401&mi_01#receiver-a#guid");
    private static readonly byte[] Other = Encoding.ASCII.GetBytes("\\\\?\\hid#vid_37d7&pid_2401&mi_01#receiver-b#guid");
    // Numbered 32-byte info response: device 130, wireless, 60%, firmware 65.113.
    private static readonly byte[] Info = Convert.FromHexString("035aa50100008201000000000300000041710000000000000000000000000000");

    private static HidDeviceInfo Collection(byte[]? path = null, ushort pid = 0x2401, ushort page = 0xFFA0) =>
        new(path ?? Path, 0x37D7, pid, null, 0, null, null, page, 1, -1);

    internal sealed class FakePad(params byte[][] frames) : IHidDevice
    {
        private readonly Queue<byte[]> queue = new(frames);
        public readonly List<byte[]> Written = [];
        public bool Closed;
        public Exception? OpenFailure;
        public Func<int, int, byte[]>? ReadOverride;
        public int Write(ReadOnlySpan<byte> report) { Written.Add(report.ToArray()); return 33; }   // Windows pads a short write
        public byte[] Read(int length, int timeoutMilliseconds) =>
            ReadOverride?.Invoke(length, timeoutMilliseconds) ?? (Written.Count < 2 ? [] : queue.TryDequeue(out var frame) ? frame : []);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("No feature reports.");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No feature reports.");
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Closed = true;
    }

    private sealed class Hid : IHidTransport
    {
        public List<HidDeviceInfo> Infos = [Collection()];
        public Func<FakePad> Device = () => throw new InvalidOperationException("No pad.");
        public int Opened;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => vendorId == 0x37D7 ? Infos.ToArray() : [];
        public IHidDevice OpenPath(byte[] path)
        {
            Opened++;
            var pad = Device();
            return pad.OpenFailure is { } failure ? throw failure : pad;
        }
    }

    private sealed class Fixture
    {
        public double Now = 100;
        public readonly Hid Hid = new();
        public FakePad Pad = new(Info);
        public Func<int, uint> State = _ => 1167;
        public bool DllPresent = true;
        public int Loads;
        public readonly FlydigiProvider Provider;
        public readonly List<string> Keys = [];
        public Fixture()
        {
            Hid.Device = () => Pad;
            Provider = new FlydigiProvider(Hid, xinputLoader: () => { Loads++; return DllPresent ? slot => State(slot) : null; }, monotonicSeconds: () => Now,
                readBattery: (path, diag, name) =>
                {
                    var input = new Dictionary<string, object?> { ["diag"] = diag.ToArray(), ["name"] = name, ["path"] = Bytes(path) };
                    var result = new FlydigiBatteryReader(Hid).ReadBattery(path, diag, name);
                    // The exporter kept no read_battery call that returned a Reading NamedTuple (the
                    // corpus holds None returns only, in every FlyDigi test), so only those are keys.
                    if (result is null)
                        Keys.Add("read_battery|" + GoldenGroups.Canonical(new Dictionary<string, object?> { ["input"] = input, ["expected"] = new Dictionary<string, object?> { ["return"] = null } }));
                    return result;
                });
        }
        public async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            var statuses = await Provider.PollAsync();
            Keys.Add("FlydigiProvider.poll|" + GoldenGroups.Canonical(new Dictionary<string, object?> { ["return"] = OsWaveOneAdapters.Statuses(statuses) }));
            return statuses;
        }
        public IReadOnlyDictionary<string, string> Aliases()
        {
            var aliases = Provider.LegacyKeyAliases;
            Keys.Add("FlydigiProvider.legacy_key_aliases|" + GoldenGroups.Canonical(new Dictionary<string, object?> { ["return"] = aliases }));
            return aliases;
        }
    }

    private static object Bytes(byte[] bytes) => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = "bytes" };
    private static byte[] WithBattery(byte value) { var frame = Info.ToArray(); frame[12] = value; return frame; }

    internal static async Task<IReadOnlyList<string>> ReplayAsync(string fullTest)
    {
        var f = new Fixture();
        switch (fullTest.Split('.')[^1])
        {
            case "test_disabled_xinput_reads_battery_with_the_existing_requests":
            {
                var status = Assert.Single(await f.Poll());
                Assert.Equal(("FlyDigi Vader 5 Pro", (int?)60, false, "flydigi", "gamepad", true, true), (status.Name, status.Level, status.Charging, status.Source, status.Kind, status.Online, status.ChargingKnown));
                Assert.Equal(new byte[][] { [0x00, 0x5A, 0xA5, 0x07, 0x00, 0x00], [0x00, 0x5A, 0xA5, 0x01, 0x02, 0x00] }, f.Pad.Written);
                Assert.True(f.Pad.Closed);
                break;
            }
            case "test_absent_xinput_dll_does_not_prevent_hid_reading":
                f.DllPresent = false; Assert.Equal(60, (await f.Poll())[0].Level); break;
            case "test_any_connected_slot_defers_without_opening_hid":
                for (int connected = 0; connected < 4; connected++)
                {
                    int slot = connected; f.State = s => s == slot ? 0u : 1167u;
                    Assert.Empty(await f.Poll());
                    Assert.Contains(f.Provider.Diagnostics, line => line.Contains("using the XInput provider", StringComparison.Ordinal));
                }
                Assert.Equal(0, f.Hid.Opened); break;
            case "test_unexpected_slot_errors_do_not_guess_ownership":
                f.State = _ => 5; Assert.Empty(await f.Poll());
                Assert.Contains(f.Provider.Diagnostics, line => line.Contains("slot check failed", StringComparison.Ordinal));
                f.State = _ => throw new IOException("DLL call failed"); Assert.Empty(await f.Poll());
                Assert.Contains(f.Provider.Diagnostics, line => line.Contains("slot check failed", StringComparison.Ordinal));
                Assert.Equal(0, f.Hid.Opened); break;
            case "test_slot_changes_are_checked_on_every_poll":
                Assert.Equal(60, (await f.Poll())[0].Level);
                f.State = _ => 0; Assert.Empty(await f.Poll());
                f.State = _ => 1167; f.Pad = new(Info); Assert.Equal(60, (await f.Poll())[0].Level);
                Assert.Equal(1, f.Loads); break;
            case "test_known_pid_and_vendor_collection_only":
                f.Hid.Infos = [Collection(pid: 0x2501), Collection(pid: 0x6001), Collection(page: 1)];
                // Deliberate difference from the Python test (which expects nothing opened): 37d7:2501 is
                // the FlyDigi Apex 5, ported from BatteryHub 1f964ae1 flydigi.cpp, so its FFA0 collection
                // is now asked as an Apex 5 (after the XInput slot check, so XInput is loaded once). The
                // fake pad answers with the Vader's model id 130, which the Apex 5 reader refuses, so the
                // recorded empty poll result is unchanged. 6001 and the gamepad page stay unopened.
                Assert.Empty(await f.Poll()); Assert.Equal(1, f.Hid.Opened); Assert.Equal(1, f.Loads);
                Assert.Equal(new byte[][] { FlydigiBatteryReader.Apex5ArchRequest, FlydigiBatteryReader.Apex5InfoRequest }, f.Pad.Written); break;
            case "test_empty_or_malformed_endpoint_is_not_opened":
                // Python passes None, b"", "" and 123; a C# HID path is bytes, so each is the empty path.
                for (int i = 0; i < 4; i++) { f.Hid.Infos = [Collection([])]; Assert.Empty(await f.Poll()); }
                Assert.Equal(0, f.Hid.Opened); break;
            case "test_endpoint_keys_are_stable_distinct_and_duplicates_are_read_once":
            {
                f.Hid.Infos = [Collection(), Collection(Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(Path).ToUpperInvariant())), Collection(Other)];
                f.Hid.Device = () => new FakePad(Info);
                var first = await f.Poll(); Assert.Equal(2, f.Hid.Opened);
                f.Hid.Infos.Reverse();
                var second = await f.Poll();
                Assert.Equal(2, first.Select(s => s.Key).Distinct().Count());
                Assert.Equal(first.Select(s => s.Key).Order(), second.Select(s => s.Key).Order());
                Assert.All(first, s => Assert.StartsWith("flydigi:", s.Key, StringComparison.Ordinal));
                break;
            }
            case "test_no_reply_does_not_publish_a_placeholder_or_cached_level":
                Assert.Equal(60, (await f.Poll())[0].Level);
                f.Pad = new(); Assert.Empty(await f.Poll());
                Assert.Contains(f.Provider.Diagnostics, line => line.Contains("no info reply", StringComparison.Ordinal)); break;
            case "test_invalid_frames_and_unknown_battery_states_are_refused":
                foreach (var frame in new[] { Array.Empty<byte>(), [0x03, 0x5A, 0xA5, 0x01], new byte[32], Info[..10], WithBattery(0x06), WithBattery(0x30), WithBattery(0xFF) })
                {
                    f.Now += 30; f.Pad = new(frame);
                    Assert.Empty(await f.Poll()); Assert.True(f.Pad.Closed);
                }
                break;
            case "test_zero_full_and_charging_levels":
                foreach (var (value, level, charging) in new[] { ((byte)0x00, 0, false), ((byte)0x05, 100, false), ((byte)0x12, 40, true), ((byte)0x20, 100, true) })
                {
                    f.Pad = new(WithBattery(value));
                    var status = (await f.Poll())[0];
                    Assert.Equal(((int?)level, charging), (status.Level, status.Charging));
                }
                break;
            case "test_device_disappears_during_read_and_next_poll_recovers":
            {
                int reads = 0;
                f.Pad.ReadOverride = (_, _) => ++reads == 1 ? [] : throw new IOException("unplugged");
                Assert.Empty(await f.Poll()); Assert.True(f.Pad.Closed);
                f.Pad = new(Info); f.Now += 15;
                Assert.Equal(60, (await f.Poll())[0].Level); break;
            }
            case "test_device_cannot_be_opened":
                f.Pad.OpenFailure = new IOException("device removed");
                Assert.Empty(await f.Poll());
                Assert.Contains(f.Provider.Diagnostics, line => line.Contains("device removed", StringComparison.Ordinal)); break;
            case "test_silent_endpoint_waits_15_seconds_after_read_timeouts":
            {
                var timeouts = new List<int>();
                f.Pad = new() { ReadOverride = (_, timeout) => { timeouts.Add(timeout); f.Now += timeout / 1000.0; return []; } };
                Assert.Empty(await f.Poll());
                Assert.Equal(80, timeouts.Count(timeout => timeout == 25));
                Assert.Equal(102.002, f.Now, 9);
                double finished = f.Now; int writes = f.Pad.Written.Count;
                foreach (double elapsed in new[] { 0, 5, 14.999 })
                {
                    f.Now = finished + elapsed;
                    Assert.Empty(await f.Poll());
                    Assert.Equal(writes, f.Pad.Written.Count);
                    Assert.Contains(f.Provider.Diagnostics, line => line.Contains("retry deferred", StringComparison.Ordinal));
                }
                f.Now = finished + 15; f.Pad = new(Info); Assert.Equal(60, (await f.Poll())[0].Level);
                // A successful read clears the pause; an ordinary next poll reads again.
                f.Pad = new(Info); Assert.Equal(60, (await f.Poll())[0].Level);
                break;
            }
            case "test_silent_endpoint_does_not_pause_another_receiver":
            {
                f.Hid.Infos = [Collection(), Collection(Other)];
                var pads = new Queue<FakePad>([new FakePad(), new FakePad(Info)]);
                f.Hid.Device = () => pads.Dequeue();
                var result = Assert.Single(await f.Poll()); Assert.Equal(2, f.Hid.Opened);
                f.Hid.Device = () => new FakePad(Info);
                Assert.Equal(result.Key, (await f.Poll())[0].Key); Assert.Equal(3, f.Hid.Opened);
                break;
            }
            case "test_removed_endpoint_forgets_pause_and_reconnect_reads_immediately":
                f.Pad = new(); Assert.Empty(await f.Poll());
                // Removing one endpoint must clear only its pause, even with another present.
                f.Hid.Infos = [Collection(Other)]; f.Pad = new(Info); Assert.Single(await f.Poll());
                f.Hid.Infos = [Collection()]; f.Pad = new(Info); Assert.Single(await f.Poll());
                break;
            case "test_short_keys_migrate_legacy_settings_and_history_without_io":
            {
                string digest = FlydigiProvider.Endpoint(Path);
                string old = "flydigi:" + digest, key = "flydigi:" + digest[..16];
                Assert.Equal(key, (await f.Poll())[0].Key);
                int opened = f.Hid.Opened;
                Assert.Equal(new Dictionary<string, string> { [old] = key }, f.Aliases());
                Assert.Equal(new Dictionary<string, string> { [old] = key }, f.Aliases());
                Assert.Equal(opened, f.Hid.Opened);
                f.Hid.Infos = []; await f.Poll();
                Assert.Empty(f.Aliases()); break;
            }
            case "test_diagnostics_are_copied_and_reset_between_polls":
                await f.Poll();
                Assert.NotEmpty(f.Provider.Diagnostics);
                f.Hid.Infos = []; Assert.Empty(await f.Poll()); Assert.Empty(f.Provider.Diagnostics); break;
            default: throw new InvalidOperationException("Missing independently authored FlyDigi fixture " + fullTest);
        }
        return f.Keys;
    }
}
