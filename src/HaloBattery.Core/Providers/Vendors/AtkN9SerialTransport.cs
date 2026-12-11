using System.Globalization;
using System.IO.Ports;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using HaloBattery.Core.Transport;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Providers.Vendors;

// ATK N9 Pro local equivalent of pyserial's serial.tools.list_ports (Windows) and
// serial.Serial, as providers/atk_n9.py uses them (#604). Discovery reads present
// Ports/Modem-class metadata only: no port is opened while listing, and Open refuses
// any port that is not the ATK N9 Pro receiver (373b:11cb) at that moment.
public sealed record AtkN9SerialPort(string Device, ushort? Vid, ushort? Pid, string? SerialNumber);
public interface IAtkN9SerialConnection : IDisposable
{
    void ResetInputBuffer();
    /// <summary>Bytes written (pyserial write returns the count); write timeouts throw IOException.</summary>
    int Write(ReadOnlySpan<byte> data);
    /// <summary>Up to <paramref name="count"/> bytes; empty after the read timeout.</summary>
    byte[] Read(int count);
}
public interface IAtkN9SerialTransport
{
    bool Available => true;
    IReadOnlyList<AtkN9SerialPort> Ports();
    IAtkN9SerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds);
}
public interface IAtkN9PortDiscovery { IReadOnlyList<AtkN9SerialPort> Ports(); }

public sealed class AtkN9SerialTransport : IAtkN9SerialTransport
{
    private readonly IAtkN9PortDiscovery discovery;
    private readonly Func<string, int, int, int, IAtkN9SerialConnection> open;
    public AtkN9SerialTransport(IAtkN9PortDiscovery? discovery = null, Func<string, int, int, int, IAtkN9SerialConnection>? openConnection = null)
    { this.discovery = discovery ?? new AtkN9WindowsPortDiscovery(); open = openConnection ?? OpenNative; }
    public static IAtkN9SerialTransport FromTransport(IHidTransport? transport)
    {
        if (transport is IAtkN9SerialTransport supplied) return supplied;
        if (transport is null || transport is HidApiNative native && NativeApi(native) is PInvokeHidApi) return new AtkN9SerialTransport();
        // Never replace an injected HID fake or an opaque caller cache with real COM discovery.
        return new Unavailable();
    }
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "api")]
    private static extern ref IHidApi NativeApi(HidApiNative transport);
    public IReadOnlyList<AtkN9SerialPort> Ports() => discovery.Ports();
    public IAtkN9SerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds)
    {
        // Recheck identity immediately before activation, including direct callers of this adapter.
        if (!discovery.Ports().Any(p => p.Vid == AtkN9Provider.VendorId && p.Pid == AtkN9Provider.ProductId && string.Equals(p.Device, device, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Not an ATK N9 Pro serial port.");
        return open(device, baudRate, readTimeoutMilliseconds, writeTimeoutMilliseconds);
    }
    private static IAtkN9SerialConnection OpenNative(string device, int baud, int readTimeout, int writeTimeout)
    {
        var port = CreatePort(device, baud, readTimeout, writeTimeout);
        try { port.Open(); return new Connection(port); } catch { port.Dispose(); throw; }
    }
    /// <summary>The unopened port, configured as serial.Serial(device, baud, timeout=..., write_timeout=...)
    /// opens it: 8N1 with no flow control, and DTR and RTS asserted. pyserial raises both
    /// lines on open (dsrdtr/rtscts off, _dtr_state/_rts_state default True), whereas
    /// SerialPort leaves them low unless DtrEnable/RtsEnable are set.</summary>
    internal static SerialPort CreatePort(string device, int baud, int readTimeout, int writeTimeout) =>
        new(device, baud, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None, DtrEnable = true, RtsEnable = true,
            ReadTimeout = readTimeout, WriteTimeout = writeTimeout,
        };
    private sealed class Connection(SerialPort port) : IAtkN9SerialConnection
    {
        private readonly object gate = new(); private bool disposed;
        public void ResetInputBuffer() { lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); port.DiscardInBuffer(); } }
        public int Write(ReadOnlySpan<byte> data)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] copy = data.ToArray();
                try { port.Write(copy, 0, copy.Length); return copy.Length; } catch (TimeoutException e) { throw new IOException("ATK N9 serial write timed out.", e); }
            }
        }
        public byte[] Read(int count)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this); if (count <= 0) return [];
                var buffer = new byte[count];
                try { int n = port.Read(buffer, 0, count); return buffer[..n]; } catch (TimeoutException) { return []; }
            }
        }
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; port.Dispose(); } }
    }
    private sealed class Unavailable : IAtkN9SerialTransport
    {
        public bool Available => false;
        public IReadOnlyList<AtkN9SerialPort> Ports() => [];
        public IAtkN9SerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds) => throw new IOException("ATK N9 serial backend unavailable.");
    }
}

/// <summary>pyserial list_ports_windows: present Ports and Modem class devices, the port name from
/// the device registry key, VID/PID/serial number parsed from the instance id, and the serial number
/// of a composite device's parent when the child's own instance suffix is not one.</summary>
public sealed unsafe partial class AtkN9WindowsPortDiscovery : IAtkN9PortDiscovery
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo { public uint Size; public Guid Class; public uint Instance; public nint Reserved; }
    private static readonly Guid PortsClass = new("4D36E978-E325-11CE-BFC1-08002BE10318");
    private static readonly Guid ModemClass = new("4D36E96D-E325-11CE-BFC1-08002BE10318");
    private const int MaxTreeDepth = 5;   // pyserial MAX_USB_DEVICE_TREE_TRAVERSAL_DEPTH
    [GeneratedRegex(@"VID_([0-9a-f]{4})(&PID_([0-9a-f]{4}))?(&MI_(\d{2}))?(\\(.*))?", RegexOptions.IgnoreCase)]
    private static partial Regex UsbId();
    [GeneratedRegex(@"^\w+$")]
    private static partial Regex Word();

    /// <summary>(vid, pid, serial suffix) from a USB instance id, as pyserial's regex reads it.</summary>
    public static (ushort? Vid, ushort? Pid, string? Serial) ParseInstanceId(string instanceId)
    {
        var m = UsbId().Match(instanceId ?? "");
        if (!m.Success) return (null, null, null);
        ushort vid = ushort.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        ushort? pid = m.Groups[3].Success ? ushort.Parse(m.Groups[3].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : null;
        return (vid, pid, m.Groups[7].Success ? m.Groups[7].Value : null);
    }
    /// <summary>pyserial keeps the suffix only when it is a plain word (not a Windows ephemeral id).</summary>
    public static bool IsSerialNumber(string? text) => text is { Length: > 0 } && Word().IsMatch(text);

    public IReadOnlyList<AtkN9SerialPort> Ports()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var result = new List<AtkN9SerialPort>();
        foreach (var cls in new[] { PortsClass, ModemClass }) Collect(cls, result);
        return result;
    }
    private static void Collect(Guid classGuid, List<AtkN9SerialPort> result)
    {
        Guid cls = classGuid; nint set = GetDevices(&cls, null, 0, 2); if (set == -1) return;
        try
        {
            for (uint index = 0; ; index++)
            {
                var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() }; if (!EnumInfo(set, index, &info)) break;
                var id = new char[4096]; uint required;
                fixed (char* pointer = id) if (!GetInstanceId(set, &info, pointer, (uint)id.Length, out required)) continue;
                string instance = new string(id).Split('\0')[0];
                nint key = OpenKey(set, &info, 1, 0, 1, 0x20019); if (key == -1 || key == 0) continue;
                string? name;
                using (var owner = new SafeRegistryHandle(key, true)) using (var registry = RegistryKey.FromHandle(owner)) name = registry.GetValue("PortName") as string;
                if (string.IsNullOrEmpty(name) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) continue;
                var (vid, pid, serial) = instance.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ? ParseInstanceId(instance) : (null, null, null);
                if (vid is not null && !IsSerialNumber(serial)) serial = ParentSerial(info.Instance, vid.Value, pid, 0, null);
                result.Add(new(name, vid, pid, serial));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        finally { Destroy(set); }
    }
    private static string ParentSerial(uint child, ushort vid, ushort? pid, int depth, string? last)
    {
        // pyserial get_parent_serial_number, including its fallbacks to the last suffix seen.
        string fallback = string.IsNullOrEmpty(last) ? "" : last;
        if (depth > MaxTreeDepth) return fallback;
        if (GetParent(out uint parent, child, 0) != 0) return fallback;
        var buffer = new char[250];
        fixed (char* pointer = buffer) if (GetDeviceId(parent, pointer, (uint)buffer.Length - 1, 0) != 0) return fallback;
        string parentId = new string(buffer).Split('\0')[0];
        if (!UsbId().IsMatch(parentId)) return fallback;
        var (parentVid, parentPid, found) = ParseInstanceId(parentId);
        if (parentVid is null or 0 || parentPid is null or 0) return ParentSerial(parent, vid, pid, depth + 1, found);
        if (parentVid != vid || parentPid != pid) return fallback;
        if (!IsSerialNumber(found)) return ParentSerial(parent, vid, pid, depth + 1, found);
        return found!;
    }
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    private static partial nint GetDevices(Guid* cls, char* enumerator, nint parent, uint flags);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInfo", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumInfo(nint set, uint index, DeviceInfo* info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetInstanceId(nint set, DeviceInfo* info, char* id, uint length, out uint required);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiOpenDevRegKey", SetLastError = true)]
    private static partial nint OpenKey(nint set, DeviceInfo* info, uint scope, uint profile, uint keyType, uint access);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Destroy(nint set);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial uint GetParent(out uint parent, uint child, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static partial uint GetDeviceId(uint node, char* buffer, uint length, uint flags);
}
