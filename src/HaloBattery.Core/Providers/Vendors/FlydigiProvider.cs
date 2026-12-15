using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Direct FlyDigi HID battery polling when no controller occupies an XInput slot (#614),
/// port of providers/flydigi.py FlydigiProvider (Python 9a641d40, f5aff040). It reuses the
/// SDL-sourced info requests of <see cref="FlydigiBatteryReader"/> (SDL_hidapi_flydigi.c; the
/// same bytes XInput's vendor reader writes) and never acquires control, changes mappings or
/// enables an interface. Any connected XInput slot leaves ownership with ControllerProvider,
/// including its conservative vendor-to-slot pairing; a slot check that fails proves nothing and
/// defers the fallback too. Endpoints that return no usable reading are retried after 15
/// seconds. Keys use 16 hex characters of SHA-256 over the ASCII-lowercased HID path, so two
/// receivers never overwrite one another; the 64-character keys of the first test build are
/// offered as legacy aliases once the same endpoint answers.</summary>
public sealed class FlydigiProvider : IDeviceProvider
{
    public const double RetryDelaySeconds = 15.0;
    /// <summary>ERROR_DEVICE_NOT_CONNECTED from XInputGetState; any other non-zero code proves nothing.</summary>
    public const uint DeviceNotConnected = 1167;
    private static readonly IReadOnlyDictionary<ushort, string> Known = new Dictionary<ushort, string> { [0x2401] = "FlyDigi Vader 5 Pro", [FlydigiBatteryReader.Apex5Pid] = FlydigiBatteryReader.Apex5Name };

    private readonly FlydigiBatteryReader reader;
    private readonly Func<Func<int, uint>?> xinputLoader;
    private readonly Func<double> monotonic;
    private readonly Func<byte[], List<string>, string, ControllerBatteryReading?> readBattery;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, double> retryAfter = new(StringComparer.Ordinal);
    private Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    private List<string> diagnostics = [];
    private Func<int, uint>? getState;
    private bool loaded;

    /// <param name="xinputLoader">Loaded once, lazily: XInputGetState of xinput1_4 or xinput1_3, or
    /// null when neither is present (HID battery queries do not need XInput).</param>
    /// <param name="readBattery">The one-collection reader; defaults to <see cref="FlydigiBatteryReader.ReadBattery"/>.</param>
    public FlydigiProvider(IHidTransport hid, IClock? clock = null, Func<Func<int, uint>?>? xinputLoader = null,
        Func<double>? monotonicSeconds = null, Func<byte[], List<string>, string, ControllerBatteryReading?>? readBattery = null)
    {
        this.xinputLoader = xinputLoader ?? XInputNative.LoadGetState;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock
            ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency
            : () => clock.UnixSeconds);
        reader = new FlydigiBatteryReader(hid ?? throw new ArgumentNullException(nameof(hid)), clock, monotonic);
        this.readBattery = readBattery ?? reader.ReadBattery;
    }

    public string Name => "flydigi";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);

    /// <summary>providers/flydigi.py endpoint identity: SHA-256 of the path with ASCII letters lowered
    /// (bytes.lower()), as 64 lowercase hex characters.</summary>
    public static string Endpoint(ReadOnlySpan<byte> path)
    {
        var lowered = path.ToArray();
        for (int index = 0; index < lowered.Length; index++)
            if (lowered[index] is >= (byte)'A' and <= (byte)'Z') lowered[index] += 32;
        return Convert.ToHexStringLower(SHA256.HashData(lowered));
    }

    private bool XInputAbsent(List<string> diag)
    {
        if (!loaded) { getState = xinputLoader(); loaded = true; }
        if (getState is null) return true;
        try
        {
            for (int slot = 0; slot < 4; slot++)
            {
                uint code = getState(slot);
                if (code == 0)
                {
                    diag.Add("[Flydigi] XInput slot connected; using the XInput provider");
                    return false;
                }
                if (code != DeviceNotConnected)
                {
                    diag.Add($"[Flydigi] XInput slot check failed ({code}); HID fallback deferred");
                    return false;
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            diag.Add("[Flydigi] XInput slot check failed: " + error.Message);
            return false;
        }
        return true;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var diag = new List<string>();
            diagnostics = diag;
            aliases = new(StringComparer.Ordinal);
            // BatteryHub 1f964ae1 flydigi.cpp: the Apex 5 (37d7:2501) answers the same queries as report 03.
            var collections = reader.Collections().Concat(reader.Apex5Collections()).ToArray();
            if (collections.Length == 0)
            {
                retryAfter.Clear();
                return [];
            }
            if (!XInputAbsent(diag)) return [];
            diag.Add("[Flydigi] no XInput slots; querying the vendor HID interface directly");
            var output = new List<DeviceStatus>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var collection in collections)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (collection.Path is not { Length: > 0 } path) continue;
                // Keep the HID endpoint's identity, never borrow xinput:0 or a shared product
                // name. Two receivers must not overwrite one another's level.
                string endpoint = Endpoint(path);
                if (!seen.Add(endpoint)) continue;
                if (retryAfter.TryGetValue(endpoint, out double deadline))
                {
                    double remaining = deadline - monotonic();
                    if (remaining > 0)
                    {
                        diag.Add($"[Flydigi] retry deferred for {remaining.ToString("F1", CultureInfo.InvariantCulture)}s ({endpoint[..16]})");
                        continue;
                    }
                }
                if (!Known.TryGetValue(collection.ProductId, out string? name)) continue;
                var reading = collection.ProductId == FlydigiBatteryReader.Apex5Pid ? reader.ReadApex5(path, diag) : readBattery(path, diag, name);
                if (reading is not null)
                {
                    retryAfter.Remove(endpoint);
                    string key = "flydigi:" + endpoint[..16];
                    aliases["flydigi:" + endpoint] = key;
                    output.Add(new(key, reading.Name, reading.Level, reading.Charging, Source: Name, Approx: reading.Approx, Kind: "gamepad"));
                }
                else
                {
                    // Start the pause after the read finishes, including its timeouts.
                    retryAfter[endpoint] = monotonic() + RetryDelaySeconds;
                }
            }
            foreach (string stale in retryAfter.Keys.Where(key => !seen.Contains(key)).ToArray()) retryAfter.Remove(stale);
            return output;
        }
        finally { gate.Release(); }
    }
}
