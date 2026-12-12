using System.Globalization;
using System.IO.Ports;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using HaloBattery.Core.Transport;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Providers.Vendors;

// Sony-local equivalent of serial.tools.list_ports Windows discovery and Serial.
// Documented SetupAPI present Ports-class metadata -> actual USB VID/PID+PortName.
// No serial port opens during discovery, no HIDAPI calls, and no foreign/held port
// may be opened even through a direct caller of this adapter. Shared transport frozen.
public sealed record SonyInzonePort(string Device, ushort? Vid, ushort? Pid);
public interface ISonyInzoneSerialConnection : IDisposable
{
    bool Dtr { set; }
    bool Rts { set; }
    int InWaiting { get; }
    void ResetInputBuffer();
    void ResetOutputBuffer();
    int Write(ReadOnlySpan<byte> command);
    byte[] Read(int count);
}
public interface ISonyInzoneSerialTransport
{
    bool Available => true;
    IReadOnlyList<SonyInzonePort> Ports();
    ISonyInzoneSerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds);
}
public interface ISonyInzonePortDiscovery { IReadOnlyList<SonyInzonePort> Ports(); }
public sealed class SonyInzoneSerialTransport : ISonyInzoneSerialTransport
{
    private readonly ISonyInzonePortDiscovery discovery;
    private readonly Func<string, int, int, int, ISonyInzoneSerialConnection> open;
    public SonyInzoneSerialTransport(ISonyInzonePortDiscovery? discovery = null, Func<string, int, int, int, ISonyInzoneSerialConnection>? openConnection = null)
    { this.discovery = discovery ?? new SonyInzoneWindowsPortDiscovery(); open = openConnection ?? OpenNative; }
    public static ISonyInzoneSerialTransport FromTransport(IHidTransport? transport)
    {
        if (transport is ISonyInzoneSerialTransport supplied) return supplied;
        if (transport is null || transport is HidApiNative native && NativeApi(native) is PInvokeHidApi) return new SonyInzoneSerialTransport();
        // Never replace an injected HID fake or an opaque caller cache with real
        // COM discovery. Registry passes the ORIGINAL backend before its cache.
        return new Unavailable();
    }
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "api")]
    private static extern ref IHidApi NativeApi(HidApiNative transport);
    public IReadOnlyList<SonyInzonePort> Ports() => discovery.Ports();
    public ISonyInzoneSerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds)
    {
        // Recheck identity immediately before native activation, including when
        // invoked outside the provider. H9II0FA8 is NEVER an allowed COM target.
        if (!discovery.Ports().Any(p => p.Vid == 0x054c && p.Pid == 0x0e53 && string.Equals(p.Device, device, StringComparison.OrdinalIgnoreCase))) throw new IOException("Not an enabled Sony INZONE H9 serial port.");
        return open(device, baudRate, readTimeoutMilliseconds, writeTimeoutMilliseconds);
    }
    private static ISonyInzoneSerialConnection OpenNative(string device, int baud, int readTimeout, int writeTimeout)
    {
        var port = new SerialPort(device, baud) { ReadTimeout = readTimeout, WriteTimeout = writeTimeout };
        try { port.Open(); return new Connection(port); } catch { port.Dispose(); throw; }
    }
    private sealed class Connection(SerialPort port) : ISonyInzoneSerialConnection
    {
        private readonly object gate = new(); private bool disposed;
        public bool Dtr { set { lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); port.DtrEnable = value; } } }
        public bool Rts { set { lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); port.RtsEnable = value; } } }
        public int InWaiting { get { lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); return port.BytesToRead; } } }
        public void ResetInputBuffer() { lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); port.DiscardInBuffer(); } }
        public void ResetOutputBuffer() { lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); port.DiscardOutBuffer(); } }
        public int Write(ReadOnlySpan<byte> command)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] copy = command.ToArray();
                try { port.Write(copy, 0, copy.Length); return copy.Length; } catch (TimeoutException e) { throw new IOException("Sony serial write timed out.", e); }
            }
        }
        public byte[] Read(int count)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this); var buffer = new byte[count];
                try { int n = port.Read(buffer, 0, count); return buffer[..n]; } catch (TimeoutException) { return []; }
            }
        }
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; port.Dispose(); } }
    }
    private sealed class Unavailable : ISonyInzoneSerialTransport
    {
        public bool Available => false;
        public IReadOnlyList<SonyInzonePort> Ports() => [];
        public ISonyInzoneSerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds) => throw new IOException("Sony serial backend unavailable.");
    }
}

public sealed unsafe partial class SonyInzoneWindowsPortDiscovery : ISonyInzonePortDiscovery
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo { public uint Size; public Guid Class; public uint Instance; public nint Reserved; }
    private static readonly Guid PortsClass = new("4D36E978-E325-11CE-BFC1-08002BE10318");
    // Same USB hardware identity used by pyserial list_ports_windows. An absent
    // or malformed VID/PID never becomes an inferred Sony target.
    public static (ushort? Vid, ushort? Pid) ParseIdentity(string hardwareId, string instanceId)
    {
        static ushort? Value(string text, string label)
        {
            int at = text.IndexOf(label, StringComparison.OrdinalIgnoreCase); if (at < 0 || text.Length < at + label.Length + 4) return null;
            int end = at + label.Length + 4; if (text.Length > end && Uri.IsHexDigit(text[end])) return null;
            return ushort.TryParse(text.AsSpan(at + label.Length, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort value) ? value : null;
        }
        string identity = hardwareId.Split('\0')[0]; ushort? vid = Value(identity, "VID_"), pid = Value(identity, "PID_");
        return vid is not null && pid is not null ? (vid, pid) : (Value(instanceId, "VID_"), Value(instanceId, "PID_"));
    }
    public IReadOnlyList<SonyInzonePort> Ports()
    {
        if (!OperatingSystem.IsWindows()) return [];
        Guid cls = PortsClass; nint set = GetDevices(&cls, null, 0, 2); if (set == -1) return [];
        var result = new List<SonyInzonePort>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() }; if (!EnumInfo(set, index, &info)) break;
                var id = new char[4096]; uint required;
                fixed (char* pointer = id) if (!GetInstanceId(set, &info, pointer, (uint)id.Length, out required)) continue;
                string instance = new string(id).Split('\0')[0]; var hardware = new byte[65536]; uint type;
                string ids = "";
                fixed (byte* pointer = hardware) if (GetProperty(set, &info, 1, out type, pointer, (uint)hardware.Length, out required) && required <= hardware.Length && (required & 1) == 0) ids = Encoding.Unicode.GetString(hardware.AsSpan(0, (int)required));
                nint key = OpenKey(set, &info, 1, 0, 1, 0x20019); if (key == -1 || key == 0) continue;
                using var owner = new SafeRegistryHandle(key, true); using var registry = RegistryKey.FromHandle(owner);
                string? name = registry.GetValue("PortName") as string; if (string.IsNullOrEmpty(name) || !name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) continue;
                var identity = ParseIdentity(ids, instance); result.Add(new(name, identity.Vid, identity.Pid));
            }
        }
        finally { Destroy(set); }
        return result;
    }
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    private static partial nint GetDevices(Guid* cls, char* enumerator, nint parent, uint flags);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInfo", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumInfo(nint set, uint index, DeviceInfo* info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetInstanceId(nint set, DeviceInfo* info, char* id, uint length, out uint required);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProperty(nint set, DeviceInfo* info, uint property, out uint type, byte* buffer, uint size, out uint required);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiOpenDevRegKey", SetLastError = true)]
    private static partial nint OpenKey(nint set, DeviceInfo* info, uint scope, uint profile, uint keyType, uint access);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Destroy(nint set);
}
