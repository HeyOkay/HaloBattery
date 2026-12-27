using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;

namespace HaloBattery.Core.Transport;

public sealed record XInputReading(int Slot, bool Connected, byte BatteryType, byte BatteryLevel, bool BatteryAvailable = true)
{
    internal ControllerId? Hardware { get; init; }
    internal ControllerDevice? Device { get; init; }
    internal bool Keyboard => Device?.Keyboard == true && BatteryAvailable && BatteryType == ControllerProvider.XInputWiredType;
}
public sealed record WgiReading(ushort VendorId, ushort ProductId, string Name, bool Wireless, string? Status, object? Remaining, object? Full, object? Rate = null)
{
    public string StatusNormalized => Status?.ToLowerInvariant() ?? "";
    public bool Charging => StatusNormalized == "charging";
    public int? Level => ControllerProvider.WgiLevel(this);
    public bool Placeholder => StatusNormalized != "notpresent" && ControllerProvider.CapacityLevel(Remaining, Full) is not null && Remaining is int r && r == 1000 && Full is int f && f == 1000 && Rate is null;
    public string DisplayName
    {
        get
        {
            string name = Name.Trim();
            string? vendor = VendorId switch {0x3537 => "GameSir controller",0x045E => "Xbox controller",_ => null};
            if (name.Contains("hid",StringComparison.OrdinalIgnoreCase)) return vendor ?? "";
            if (new[] {"","xbox controller","xbox one controller","controller (xbox one for windows)","xbox wireless controller"}.Contains(name.ToLowerInvariant())) return vendor ?? name;
            return name;
        }
    }
}
public sealed record ControllerSnapshot(IReadOnlyList<XInputReading> Slots, IReadOnlyList<WgiReading> Reports, IReadOnlyList<string>? Errors = null);
public interface IControllerSnapshotSource
{
    Task<ControllerSnapshot> ReadAsync(CancellationToken cancellationToken);
    async Task<IReadOnlySet<int>> ConnectedSlotsAsync(CancellationToken cancellationToken) => (await ReadAsync(cancellationToken).ConfigureAwait(false)).Slots.Where(s => s.Connected && s.Slot is >= 0 and < 4).Select(s => s.Slot).ToHashSet();
}

public sealed class ControllerNativeSource(IClock? clock = null, Func<int, XInputReading>? slotReader = null, Func<CancellationToken, Task<WgiSnapshot>>? reportReader = null) : IControllerSnapshotSource
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly Func<int,XInputReading> slotReader = slotReader ?? XInputNative.Read;
    private readonly Func<CancellationToken,Task<WgiSnapshot>> reportReader = reportReader ?? WindowsGamingInputBattery.ReadAsync;
    // Injected transports never consult this PC's device tree.
    internal Func<CancellationToken, ControllerDevice[]>? DeviceReader { get; init; } =
        slotReader is null && OperatingSystem.IsWindows() ? PnpCfgMgr32.ReadControllers : null;
    private (int Slot, ControllerId? Id)[] topology = [];
    private ControllerDevice[] devices = [];
    private double devicesAt;
    private HashSet<int>? connected;
    private WgiSnapshot? cached;
    private double cachedAt;
    private List<XInputReading> ReadSlots(CancellationToken cancellationToken, List<string> errors)
    {
        var slots = new List<XInputReading>();
        for (int slot = 0; slot < 4; slot++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reading = slotReader(slot);
                if (reading.Connected)
                    slots.Add(reading);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                errors.Add("XInput unavailable: " + e.GetType().Name);
                break;
            }
        }

        if (DeviceReader is not null)
        {
            var next = slots.Select(s => (s.Slot, s.Hardware)).ToArray();
            double now = clock.UnixSeconds;
            if (!next.SequenceEqual(topology) || now < devicesAt || now - devicesAt >= 8)
            {
                try { devices = slots.Count == 0 ? [] : DeviceReader(cancellationToken); }
                catch (Exception ex) when (ex is IOException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException)
                {
                    // PnP is optional metadata. An error must never make the battery snapshot stale.
                    devices = [];
                }
                topology = next;
                devicesAt = now;
                cached = null;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot.Hardware is null || slots.Count(other => other.Hardware == slot.Hardware) != 1) continue;
                slots[i] = slot with { Device = ControllerPnp.Match(slot.Hardware, devices) };
            }
        }
        var current = slots.Where(s => !s.Keyboard).Select(s => s.Slot).ToHashSet();
        if (connected is null || !connected.SetEquals(current)) cached = null;
        connected = current;
        return slots;
    }
    public Task<IReadOnlySet<int>> ConnectedSlotsAsync(CancellationToken cancellationToken)
    {
        ReadSlots(cancellationToken, []);
        return Task.FromResult<IReadOnlySet<int>>(connected!.ToHashSet());
    }
    public async Task<ControllerSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var all = ReadSlots(cancellationToken, errors);
        var slots = all.Where(s => !s.Keyboard).ToList();
        if (slots.Count == 0) return new(slots, [], errors);
        double now = clock.UnixSeconds;
        if (cached is null || now - cachedAt >= 8)
        {
            cached = await reportReader(cancellationToken).ConfigureAwait(false);
            cachedAt = now;
        }
        errors.AddRange(cached.Errors);
        var reports = cached.Reports;
        if (all.Count != slots.Count)
        {
            // Exclude the keyboard's WGI placeholder too. Never promote an unidentified report
            // to sole controller (and thus eligible for a vendor query) by removing a slot.
            reports = reports.Where(r => slots.Any(s => s.Device?.Physical == new ControllerId(r.VendorId, r.ProductId))).ToArray();
        }
        if (slots.Count == 1 && slots[0].Device is null && reports.Count == 1 &&
            ControllerPnp.Match(new(reports[0].VendorId, reports[0].ProductId), devices) is { Keyboard: false } sole &&
            (slots[0].Hardware is null || slots[0].Hardware == sole.Interface || slots[0].Hardware == sole.Physical))
            slots[0] = slots[0] with { Device = sole };
        return new(slots, reports, errors);
    }
}

internal static partial class XInputNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LX, LY, RX, RY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Battery
    {
        public byte Type, Level;
    }

    /// <summary>providers/xinput.py load_xinput (used by flydigi.py FlydigiProvider): xinput1_4
    /// (Windows 8+), then xinput1_3, each only when it exports XInputGetBatteryInformation. The
    /// result is XInputGetState's return code for a slot; null when neither library is present.</summary>
    internal static Func<int, uint>? LoadGetState()
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (Has("xinput1_4.dll")) return slot => GetState4((uint)slot, out _);
        if (Has("xinput1_3.dll")) return slot => GetState3((uint)slot, out _);
        return null;
        // Deliberate divergence from Python: ctypes.WinDLL("xinput1_3") uses the normal DLL search
        // order (application directory, current directory, PATH, ...). Loading only from System32
        // keeps a planted xinput DLL next to the app or in the working directory from being picked up.
        static bool Has(string name) => NativeLibrary.TryLoad(name, typeof(XInputNative).Assembly, DllImportSearchPath.System32, out nint handle)
            && NativeLibrary.TryGetExport(handle, "XInputGetState", out _) && NativeLibrary.TryGetExport(handle, "XInputGetBatteryInformation", out _);
    }

    public static XInputReading Read(int slot)
    {
        try
        {
            uint stateResult = GetState4((uint)slot, out _);
            uint batteryResult = GetBattery4((uint)slot, 0, out var batteryInfo);
            return new(slot, stateResult == 0, batteryInfo.Type, batteryInfo.Level, batteryResult == 0)
                { Hardware = stateResult == 0 ? SlotIdentity.Read(slot) : null };
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            uint stateResult = GetState3((uint)slot, out _);
            uint batteryResult = GetBattery3((uint)slot, 0, out var batteryInfo);
            return new(slot, stateResult == 0, batteryInfo.Type, batteryInfo.Level, batteryResult == 0);
        }
    }

    // SDL src/core/windows/SDL_xinput.{c,h}, SDL_xinputjoystick.c GetXInputDeviceInfo.
    // The optional ordinal 108 is not part of the public XInput contract. Missing/zero ids
    // are unknown. Never infer a slot from the order of the WGI or HID lists.
    private static unsafe partial class SlotIdentity
    {
        [StructLayout(LayoutKind.Explicit, Size = 32)]
        private struct Capabilities
        {
            [FieldOffset(20)] public ushort Vendor;
            [FieldOffset(22)] public ushort Product;
        }

        // Retain a single System32 library reference for the lifetime of the function pointer.
        private static readonly nint Address =
            NativeLibrary.TryLoad("xinput1_4.dll", typeof(XInputNative).Assembly, DllImportSearchPath.System32, out nint library)
                ? GetProcAddress(library, 108) : 0;

        [LibraryImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static partial nint GetProcAddress(nint library, nint ordinal);

        internal static ControllerId? Read(int slot)
        {
            if (Address == 0) return null;
            Capabilities value = default;
            var query = (delegate* unmanaged[Stdcall]<uint, uint, uint, Capabilities*, uint>)Address;
            return query(1, (uint)slot, 0, &value) == 0 && value.Vendor != 0 && value.Product != 0
                ? new(value.Vendor, value.Product) : null;
        }
    }

    [LibraryImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetState4(uint slot, out State state);

    [LibraryImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetBattery4(uint slot, byte type, out Battery battery);

    [LibraryImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetState3(uint slot, out State state);

    [LibraryImport("xinput1_3.dll", EntryPoint = "XInputGetBatteryInformation")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetBattery3(uint slot, byte type, out Battery battery);
}
