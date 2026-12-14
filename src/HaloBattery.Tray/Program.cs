using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;
using HaloBattery.Tray.Shell;
using System.Runtime.InteropServices;

namespace HaloBattery.Tray;

public static partial class ProbeEntry
{
    private const string Usage = """
        HaloBattery C# migration host

        HaloBattery.Settings.exe --probe [--json] [--profile-dir <path>]
        HaloBattery.Settings.exe --probe --json --hid-path-hex <hex> --read-input
        HaloBattery.Settings.exe [--profile-dir <path>]
        HaloBattery.Settings.exe --demo-tray [--run-for <seconds>] [--no-animation]

        HaloBattery.exe --taskbar-widget [--widget-size=standard|medium|large] [--widget-demo[=N]]
                        Use --profile-dir <path> to override the separate widget profile beside the EXE.
                        --widget-demo shows synthetic devices (0..12, default 4) without hardware access.
                        --widget-demo=parity compares four static Thin icons at Standard size.

        --verbose        Print demo DPI/HICON/click/window events to the attached console.
        --probe          Enumerate hidapi interfaces and read OS Bluetooth/controller battery values.
        --json           Include exact HID path bytes in structured output.
        --hid-path-hex   Select an exact path from a previous JSON probe.
        --read-input     One passive read from the selected vendor HID collection.
        --read-timeout   Passive read timeout in milliseconds, 0..5000 (default 500).
        --timeout        OS adapter deadline in seconds, 1..120 (default 15).

        No arguments starts the unified WinUI tray. --demo-tray uses synthetic battery devices and an isolated profile.
        """;

    [STAThread]
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Contains("--probe") || args.SequenceEqual(["--help"])) AttachParentConsole();
        if (args.SequenceEqual(["--help"]))
        {
            Console.WriteLine(Usage);
            return 0;
        }

        try
        {
            if (!args.Contains("--probe")) throw new ArgumentException("Launch the unified WinUI application for tray mode.");
            var options = ProbeOptions.Parse(args);
            using var instanceGuard = ProbeInstanceGuard.Acquire();
            var paths = ProfileResolver.Resolve(new ProfileOptions
            {
                ExecutableDirectory = AppContext.BaseDirectory,
                HomeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                AppDataDirectory = Environment.GetEnvironmentVariable("APPDATA"),
                Arguments = args,
            });
            var report = await ProbeRunner.RunAsync(options, paths);
            Console.WriteLine(options.Json
                ? JsonSerializer.Serialize(report, ProbeJsonContext.Default.ProbeReport)
                : report.Diagnostics);
            if (!options.Json)
            {
                foreach (string error in report.Errors)
                    Console.Error.WriteLine(error);
            }
            return report.Errors.Count == 0 ? 0 : 1;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or IOException)
        {
            Console.Error.WriteLine(error.Message);
            return 2;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "AttachConsole")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint processId);
    private static void AttachParentConsole() => AttachConsole(uint.MaxValue);
}

internal sealed record ProbeOptions(bool Json, byte[]? HidPath, bool ReadInput, int ReadTimeout, int Timeout)
{
    public static ProbeOptions Parse(string[] args)
    {
        bool probe = false;
        bool json = false;
        bool read = false;
        byte[]? path = null;
        int readTimeout = 500;
        int timeout = 15;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < args.Length; index++)
        {
            string key = args[index];
            if (!seen.Add(key))
                throw new ArgumentException($"Duplicate argument {key}.");
            string Value()
            {
                if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"{key} requires a value.");
                return args[index];
            }
            switch (key)
            {
                case "--probe": probe = true; break;
                case "--json": json = true; break;
                case "--read-input": read = true; break;
                case "--profile-dir": _ = Value(); break;
                case "--hid-path-hex": path = Convert.FromHexString(Value().Replace(" ", "")); break;
                case "--read-timeout": readTimeout = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--timeout": timeout = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                default: throw new ArgumentException($"Unknown argument {key}. Use --help.");
            }
        }
        if (!probe || read != (path is not null) || readTimeout is < 0 or > 5000 || timeout is < 1 or > 120)
            throw new ArgumentException("Use --probe and pair --read-input with --hid-path-hex. Check timeout bounds.");
        if (path is { Length: 0 } || path?.Contains((byte)0) == true)
            throw new ArgumentException("HID path bytes must be nonempty and contain no NUL.");
        return new(json, path, read, readTimeout, timeout);
    }
}

internal sealed record ProbeHidInterface(string PathHex, ushort VendorId, ushort ProductId,
    ushort UsagePage, ushort Usage, int InterfaceNumber, string? Manufacturer, string? Product);
internal sealed record ProbeRead(string PathHex, string DataHex, int Length);
internal sealed record ProbeReport(IReadOnlyList<ProbeHidInterface> Hid,
    IReadOnlyList<DeviceStatus> Devices, ProbeRead? Read, IReadOnlyList<string> Errors, string Diagnostics);

internal static class ProbeRunner
{
    public static async Task<ProbeReport> RunAsync(ProbeOptions options, AppPaths paths,
        IHidTransport? hid = null, IReadOnlyList<IDeviceProvider>? providers = null)
    {
        hid ??= new HidApiNative();
        var settings = new ConfigStore(paths.ConfigPath, () => false).Load();
        providers ??= ProviderRegistry.Create(new()
        {
            BluetoothEnabled = settings["bluetooth"]?.GetValue<bool>() != false,
            PlayStationFullMode = settings["playstation_full_mode"]?.GetValue<bool>() == true,
            DisabledProviders = (settings["disabled_providers"] as System.Text.Json.Nodes.JsonArray)?
                .OfType<System.Text.Json.Nodes.JsonValue>()
                .Select(value => value.TryGetValue<string>(out string? name) ? name : null)
                .Where(name => name is not null).Select(name => name!).ToHashSet(StringComparer.Ordinal) ?? []
        }, hid);
        var errors = new List<string>();
        var devices = new List<DeviceStatus>();
        var details = new List<ProviderDiagnostics>();
        IReadOnlyList<HidDeviceInfo> interfaces = [];
        try
        {
            interfaces = hid.Enumerate();
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or IOException)
        {
            errors.Add("HID: " + error.Message);
        }

        ProbeRead? read = null;
        if (options.ReadInput && options.HidPath is not null)
        {
            var selected = interfaces.FirstOrDefault(item => item.Path.AsSpan().SequenceEqual(options.HidPath));
            if (selected is null || selected.UsagePage < 0xff00)
                errors.Add("Passive read requires an enumerated vendor collection (usage page FF00..FFFF).");
            else
            {
                try
                {
                    using var device = hid.OpenPath(selected.Path);
                    byte[] data = device.Read(64, options.ReadTimeout);
                    read = new(Convert.ToHexString(selected.Path), Convert.ToHexString(data), data.Length);
                }
                catch (Exception error) when (error is IOException or ArgumentException)
                {
                    errors.Add("HID input: " + error.Message);
                }
            }
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(options.Timeout));
        foreach (var provider in providers)
        {
            try
            {
                devices.AddRange(await provider.PollAsync(deadline.Token));
                details.Add(new(provider.Name, provider.Diagnostics));
                if (provider is IProviderHealth health)
                    errors.AddRange(health.ReadErrors.Select(error => provider.Name + ": " + error));
            }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            {
                errors.Add(provider.Name + ": " + error.Message);
            }
        }

        var diagnostics = DiagnosticsReport.Generate(new DiagnosticsContext
        {
            Version = HaloBattery.Core.Metadata.ApplicationVersion.Current,
            Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DataFolder = paths.DataDirectory,
            Portable = paths.Portable,
            Results = devices,
            Settings = settings,
            Providers = details,
            HidAvailable = !errors.Any(error => error.StartsWith("HID: ", StringComparison.Ordinal)),
            HidBackendError = errors.FirstOrDefault(error => error.StartsWith("HID: ", StringComparison.Ordinal)),
            HidInventory = interfaces.Select(item => new HidInventoryEntry(item.VendorId, item.ProductId,
                item.InterfaceNumber, item.UsagePage, item.Usage, item.Manufacturer ?? "", item.Product ?? "")).ToArray(),
            RecentLogLines = [],
        });
        return new(interfaces.Select(item => new ProbeHidInterface(Convert.ToHexString(item.Path), item.VendorId,
            item.ProductId, item.UsagePage, item.Usage, item.InterfaceNumber, item.Manufacturer, item.Product)).ToArray(),
            devices, read, errors, diagnostics);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ProbeReport))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
internal partial class ProbeJsonContext : JsonSerializerContext;
