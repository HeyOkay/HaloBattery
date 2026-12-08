using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using HaloBattery.Core.Transport;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Providers.Vendors;

// DJI-local READ-ONLY USB capability. Source providers/dji.py claims IF6 and
// reads4096/1000ms EP86 only. No write/control-out/reset/install API is exposed.
public interface IDjiUsbSession : IDisposable { byte[] Read(byte endpoint, int length, int timeoutMilliseconds); }
public interface IDjiUsbSessionFactory { bool Available => true; IDjiUsbSession Open(); }
public sealed record DjiUsbDevice(string Path, ushort VendorId, ushort ProductId, int InterfaceNumber);
public sealed record DjiUsbInterface(int Number, int Class, int SubClass);
public sealed record DjiUsbPipe(int Endpoint, int Type, int MaxPacket);
public interface IDjiUsbDeviceDiscovery { IReadOnlyList<DjiUsbDevice> Find(); }
public interface IDjiWinUsbApi
{
    nint OpenFile(string path);
    nint Initialize(nint file);
    DjiUsbInterface GetInterface(nint usb);
    IReadOnlyList<DjiUsbPipe> Pipes(nint usb);
    byte[] Read(nint usb, byte endpoint, int length, int timeoutMilliseconds);
    void Free(nint usb);
    void CloseFile(nint file);
}
public sealed class NativeDjiUsbSessionFactory : IDjiUsbSessionFactory
{
    private readonly IDjiUsbDeviceDiscovery discovery;
    private readonly IDjiWinUsbApi api;
    public NativeDjiUsbSessionFactory(IDjiUsbDeviceDiscovery? discovery = null, IDjiWinUsbApi? api = null)
    { this.discovery = discovery ?? new DjiWindowsUsbDiscovery(); this.api = api ?? new DjiWinUsbApi(); }
    public static bool CanUseNativeTransport(IHidTransport? transport) => transport is null || transport is HidApiNative native && NativeApi(native) is PInvokeHidApi;
    public static IDjiUsbSessionFactory FromTransport(IHidTransport? transport) => transport is IDjiUsbSessionFactory supplied ? supplied : CanUseNativeTransport(transport) ? new NativeDjiUsbSessionFactory() : new Unavailable();
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "api")] private static extern ref IHidApi NativeApi(HidApiNative transport);
    private sealed class Unavailable : IDjiUsbSessionFactory { public bool Available => false; public IDjiUsbSession Open() => throw new IOException("DJI USB capability unavailable."); }
    public IDjiUsbSession Open()
    {
        // Metadata discovery never opens foreign interfaces, even if a discovery
        // service supplies unrelated devices before the actual target.
        var target = discovery.Find().FirstOrDefault(d => d.VendorId == 0x2ca3 && d.ProductId == 0x4011 && d.InterfaceNumber == 6);
        if (target is null) throw new IOException("DJI receiver2ca3:4011 interface6 not found with an existing WinUSB binding.");
        OwnedFile? file = null; OwnedUsb? usb = null;
        try
        {
            nint rawFile = api.OpenFile(target.Path); if (rawFile == 0 || rawFile == -1) throw new IOException("DJI USB device open failed."); file = new(api, rawFile);
            nint rawUsb = api.Initialize(rawFile); if (rawUsb == 0 || rawUsb == -1) throw new IOException("DJI WinUSB initialization failed."); usb = new(api, rawUsb);
            var desc = api.GetInterface(rawUsb); if (desc.Number != 6 || desc.Class != 0xff || desc.SubClass != 0xf0) throw new IOException("DJI USB interface descriptor does not match sourced IF6 FF/F0.");
            if (!api.Pipes(rawUsb).Any(p => p.Endpoint == 0x86 && p.Type == 2 && p.MaxPacket > 0)) throw new IOException("DJI bulk IN86 endpoint unavailable.");
            var session = new Session(api, file, usb); file = null; usb = null; return session;
        }
        finally { usb?.Dispose(); file?.Dispose(); }
    }
    private sealed class OwnedFile : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly IDjiWinUsbApi api;
        public OwnedFile(IDjiWinUsbApi api, nint pointer) : base(true) { this.api = api; SetHandle(pointer); }
        protected override bool ReleaseHandle() { try { api.CloseFile(handle); return true; } catch { return false; } }
    }
    private sealed class OwnedUsb : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly IDjiWinUsbApi api;
        public OwnedUsb(IDjiWinUsbApi api, nint pointer) : base(true) { this.api = api; SetHandle(pointer); }
        protected override bool ReleaseHandle() { try { api.Free(handle); return true; } catch { return false; } }
    }
    private sealed class Session(IDjiWinUsbApi api, OwnedFile file, OwnedUsb usb) : IDjiUsbSession
    {
        private readonly object gate = new(); private bool disposed;
        public byte[] Read(byte endpoint, int length, int timeoutMilliseconds)
        {
            if (endpoint != 0x86 || length != 4096 || timeoutMilliseconds != 1000) throw new ArgumentException("Only sourced DJI bulkIN86/4096/1000ms reads are allowed.");
            lock (gate) { ObjectDisposedException.ThrowIf(disposed, this); bool added = false; try { usb.DangerousAddRef(ref added); return api.Read(usb.DangerousGetHandle(), endpoint, length, timeoutMilliseconds); } finally { if (added) usb.DangerousRelease(); } }
        }
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; usb.Dispose(); file.Dispose(); } }
    }
}

// Documented WinUSB ABI. Host pipe timeout policy sends no device command.
public sealed unsafe partial class DjiWinUsbApi : IDjiWinUsbApi
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct InterfaceDescriptor { public byte Length, Type, Number, Alternate, Endpoints, Class, SubClass, Protocol, Index; }
    [StructLayout(LayoutKind.Sequential)] private struct PipeInfo { public int Type; public byte Id; public ushort MaxPacket; public byte Interval; }
    public nint OpenFile(string path)
    { nint handle = Create(path, 0xc0000000, 3, 0, 3, 0x40000000, 0); if (handle == -1 || handle == 0) throw new Win32Exception(Marshal.GetLastPInvokeError()); return handle; }
    public nint Initialize(nint file) { if (!Init(file, out nint usb)) throw new Win32Exception(Marshal.GetLastPInvokeError()); return usb; }
    public DjiUsbInterface GetInterface(nint usb)
    { if (!QueryInterface(usb, 0, out var d)) throw new Win32Exception(Marshal.GetLastPInvokeError()); return new(d.Number, d.Class, d.SubClass); }
    public IReadOnlyList<DjiUsbPipe> Pipes(nint usb)
    {
        if (!QueryInterface(usb, 0, out var d)) throw new Win32Exception(Marshal.GetLastPInvokeError()); var pipes = new List<DjiUsbPipe>();
        for (byte i = 0; i < d.Endpoints; i++) { if (!QueryPipe(usb, 0, i, out var p)) throw new Win32Exception(Marshal.GetLastPInvokeError()); pipes.Add(new(p.Id, p.Type, p.MaxPacket)); }
        return pipes;
    }
    public byte[] Read(nint usb, byte endpoint, int length, int timeoutMilliseconds)
    {
        uint timeout = checked((uint)timeoutMilliseconds); if (!SetPolicy(usb, endpoint, 3, 4, &timeout)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        var buffer = new byte[length]; uint transferred;
        fixed (byte* pointer = buffer)
        {
            if (!ReadPipe(usb, endpoint, pointer, (uint)length, out transferred, 0))
            { int error = Marshal.GetLastPInvokeError(); if (error is 121 or 1460) return []; throw new Win32Exception(error); }
        }
        if (transferred > length) throw new IOException("Impossible DJI bulk transfer length."); return buffer[..(int)transferred];
    }
    public void Free(nint usb) { if (!Release(usb)) throw new Win32Exception(Marshal.GetLastPInvokeError()); }
    public void CloseFile(nint file) { if (!Close(file)) throw new Win32Exception(Marshal.GetLastPInvokeError()); }
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint Create(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Close(nint handle);
    [LibraryImport("winusb.dll", EntryPoint = "WinUsb_Initialize", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Init(nint file, out nint usb);
    [LibraryImport("winusb.dll", EntryPoint = "WinUsb_Free", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Release(nint usb);
    [LibraryImport("winusb.dll", EntryPoint = "WinUsb_QueryInterfaceSettings", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryInterface(nint usb, byte alternate, out InterfaceDescriptor descriptor);
    [LibraryImport("winusb.dll", EntryPoint = "WinUsb_QueryPipe", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryPipe(nint usb, byte alternate, byte index, out PipeInfo pipe);
    [LibraryImport("winusb.dll", EntryPoint = "WinUsb_SetPipePolicy", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetPolicy(nint usb, byte endpoint, uint policy, uint size, void* value);
    [LibraryImport("winusb.dll", EntryPoint = "WinUsb_ReadPipe", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReadPipe(nint usb, byte endpoint, byte* buffer, uint size, out uint transferred, nint overlapped);
}

// Enumerate ONLY actual registered interface GUIDs of the present USB MI06 node.
// Never invent a device path/GUID, install/bind a driver or touch audio interfaces.
public sealed unsafe partial class DjiWindowsUsbDiscovery : IDjiUsbDeviceDiscovery
{
    [StructLayout(LayoutKind.Sequential)] private struct DeviceInfo { public uint Size; public Guid Class; public uint Instance; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct InterfaceInfo { public uint Size; public Guid Class; public uint Flags; public nint Reserved; }
    public static bool IsTargetInstance(string instance) => instance.StartsWith("USB\\VID_2CA3&PID_4011&MI_06\\", StringComparison.OrdinalIgnoreCase);
    private static string? Instance(nint set, DeviceInfo* info)
    { var buffer = new char[4096]; fixed (char* p = buffer) if (!GetId(set, info, p, (uint)buffer.Length, out _)) return null; return new string(buffer).Split('\0')[0]; }
    public IReadOnlyList<DjiUsbDevice> Find()
    {
        if (!OperatingSystem.IsWindows()) return []; nint set = GetDevices(null, "USB", 0, 6); if (set == -1) return []; var result = new List<DjiUsbDevice>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() }; if (!EnumInfo(set, index, &info)) break;
                string? id = Instance(set, &info); if (id is null || !IsTargetInstance(id)) continue;
                nint rawKey = OpenKey(set, &info, 1, 0, 1, 0x20019); if (rawKey == -1 || rawKey == 0) continue;
                using var owner = new SafeRegistryHandle(rawKey, true); using var key = RegistryKey.FromHandle(owner);
                object? value = key.GetValue("DeviceInterfaceGUIDs"); string[] guids = value is string[] many ? many : value is string one ? one.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
                foreach (string text in guids) if (Guid.TryParse(text, out var guid)) foreach (string path in Paths(guid, id)) result.Add(new(path, 0x2ca3, 0x4011, 6));
            }
        }
        finally { Destroy(set); }
        return result.DistinctBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private static IReadOnlyList<string> Paths(Guid guid, string target)
    {
        nint set = GetDevices(&guid, null, 0, 18); if (set == -1) return []; var result = new List<string>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var iface = new InterfaceInfo { Size = (uint)Marshal.SizeOf<InterfaceInfo>() }; if (!EnumInterfaces(set, null, &guid, index, &iface)) break;
                Detail(set, &iface, null, 0, out uint size, null); if (size is < 6 or > 65536) continue; var buffer = new byte[size]; var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
                fixed (byte* p = buffer)
                {
                    *(uint*)p = (uint)(IntPtr.Size == 8 ? 8 : 6); if (!Detail(set, &iface, p, size, out _, &info)) continue;
                    if (!string.Equals(Instance(set, &info), target, StringComparison.OrdinalIgnoreCase)) continue;
                    string text = Encoding.Unicode.GetString(buffer.AsSpan(4, ((int)size - 4) & ~1)); int end = text.IndexOf('\0'); if (end < 0) continue; result.Add(text[..end]);
                }
            }
        }
        finally { Destroy(set); }
        return result;
    }
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint GetDevices(Guid* cls, string? enumerator, nint parent, uint flags);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInfo", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumInfo(nint set, uint index, DeviceInfo* info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetId(nint set, DeviceInfo* info, char* buffer, uint size, out uint required);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiOpenDevRegKey", SetLastError = true)] private static partial nint OpenKey(nint set, DeviceInfo* info, uint scope, uint profile, uint kind, uint access);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInterfaces", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumInterfaces(nint set, DeviceInfo* device, Guid* cls, uint index, InterfaceInfo* info);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Detail(nint set, InterfaceInfo* info, byte* detail, uint size, out uint required, DeviceInfo* device);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Destroy(nint set);
}
