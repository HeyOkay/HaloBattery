using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Transport;

// Injectable raw boundary from hidapi.h. Signed return values preserve native errors.
public interface IHidApi
{
    bool IncludesBusType => false;
    nint Enumerate(ushort vid, ushort pid);
    void FreeEnumeration(nint head);
    nint OpenPath(byte[] nulTerminatedPath);
    void Close(nint handle);
    int Write(nint handle, byte[] report);
    int SendFeatureReport(nint handle, byte[] report);
    int GetFeatureReport(nint handle, byte[] buffer);
    int ReadTimeout(nint handle, byte[] buffer, int milliseconds);
    int SetNonBlocking(nint handle, int value);
    int? GetReportDescriptor(nint handle, byte[] buffer);
    string? Error(nint handle);
}

// Common hid_device_info prefix through next; never read newer optional bus_type tail.
[StructLayout(LayoutKind.Sequential)]
public struct HidDeviceInfoNative
{
    public nint Path;
    public ushort VendorId, ProductId;
    public nint SerialNumber;
    public ushort ReleaseNumber;
    public nint Manufacturer, Product;
    public ushort UsagePage, Usage;
    public int InterfaceNumber;
    public nint Next;
}

public sealed class HidApiNative(IHidApi? native = null, IHidSetReportApi? setReport = null) : IHidTransport
{
    private readonly IHidApi api = native ?? new PInvokeHidApi();
    // compx.set_output_query returns None off Windows; an injected boundary always runs.
    private readonly IHidSetReportApi? setReportApi = setReport ?? (OperatingSystem.IsWindows() ? new PInvokeHidSetReportApi() : null);
    public IHidOutputReportChannel? OpenOutputReportChannel(byte[] path) => setReportApi is null ? null : HidOutputReportNative.Open(setReportApi, path);
    public Stream? OpenInputStream(byte[] path) => api is PInvokeHidApi && OperatingSystem.IsWindows()
        ? PInvokeHidApi.OpenInputStream(path) : null;
    public string? PhysicalParentOf(byte[] path) => HidPhysicalParent.Resolve(path);
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    {
        nint head = api.Enumerate(vendorId, productId);
        var result = new List<HidDeviceInfo>();
        try
        {
            var visited = new HashSet<nint>();
            for (nint node = head; node != 0;)
            {
                if (!visited.Add(node) || visited.Count > 65536)
                    throw new IOException("Invalid HID enumeration chain.");
                var nativeInfo = Marshal.PtrToStructure<HidDeviceInfoNative>(node);
                bool hasBusType = api.IncludesBusType;
                result.Add(new(ReadPath(nativeInfo.Path), nativeInfo.VendorId, nativeInfo.ProductId, ReadWideString(nativeInfo.SerialNumber), nativeInfo.ReleaseNumber, ReadWideString(nativeInfo.Manufacturer), ReadWideString(nativeInfo.Product), nativeInfo.UsagePage, nativeInfo.Usage, nativeInfo.InterfaceNumber)
                {
                    BusTypePresent = hasBusType,
                    BusType = hasBusType ? Marshal.ReadInt32(node, Marshal.OffsetOf<HidDeviceInfoNative>(nameof(HidDeviceInfoNative.Next)).ToInt32() + IntPtr.Size) : null
                });
                node = nativeInfo.Next;
            }

            return result;
        }
        finally
        {
            if (head != 0)
                api.FreeEnumeration(head);
        }
    }

    private static string? ReadWideString(nint pointer) => pointer == 0 ? null : Marshal.PtrToStringUni(pointer);
    private static byte[] ReadPath(nint pointer)
    {
        if (pointer == 0)
            throw new IOException("Null HID path.");
        var bytes = new List<byte>();
        for (int i = 0; i < 32768; i++)
        {
            byte value = Marshal.ReadByte(pointer, i);
            if (value == 0)
                return bytes.ToArray();
            bytes.Add(value);
        }

        throw new IOException("Unterminated HID path.");
    }

    public IHidDevice OpenPath(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length is 0 or > 32767 || Array.IndexOf(path, (byte)0) >= 0)
            throw new ArgumentException("Invalid HID path.", nameof(path));
        byte[] terminatedPath = new byte[path.Length + 1];
        path.CopyTo(terminatedPath, 0);
        nint nativeHandle = api.OpenPath(terminatedPath);
        // hid_error(NULL) is per thread in the pinned hidapi: read it right here, on the thread
        // that made the failed call, before any other hidapi call (never across an await).
        if (nativeHandle == 0 || nativeHandle == -1)
            throw new IOException(api.Error(0) ?? "hid_open_path failed.");
        return new Device(api, new OwnedHandle(api, nativeHandle));
    }

    private sealed class OwnedHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly IHidApi api;
        public OwnedHandle(IHidApi api, nint value) : base(true)
        {
            this.api = api;
            SetHandle(value);
        }

        protected override bool ReleaseHandle()
        {
            api.Close(handle);
            return true;
        }
    }

    private sealed class Device(IHidApi api, OwnedHandle handle) : IHidDevice
    {
        private readonly object gate = new();
        private bool disposed;
        private T Invoke<T>(Func<nint, T> action)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                bool handleReferenceAdded = false;
                try
                {
                    handle.DangerousAddRef(ref handleReferenceAdded);
                    return action(handle.DangerousGetHandle());
                }
                finally
                {
                    if (handleReferenceAdded)
                        handle.DangerousRelease();
                }
            }
        }

        private int CheckResult(int count, nint nativeHandle)
        {
            if (count < 0)
                throw new IOException(api.Error(nativeHandle) ?? "hidapi operation failed.");
            return count;
        }

        private static void ValidateLength(int count)
        {
            if (count is < 1 or > 1048576)
                throw new ArgumentOutOfRangeException(nameof(count));
        }

        public int Write(ReadOnlySpan<byte> report)
        {
            ValidateLength(report.Length);
            byte[] copy = report.ToArray();
            return Invoke(nativeHandle => CheckResult(api.Write(nativeHandle, copy), nativeHandle));
        }

        public int SendFeatureReport(ReadOnlySpan<byte> report)
        {
            ValidateLength(report.Length);
            byte[] copy = report.ToArray();
            return Invoke(nativeHandle => CheckResult(api.SendFeatureReport(nativeHandle, copy), nativeHandle));
        }

        public byte[] GetFeatureReport(byte reportId, int length)
        {
            ValidateLength(length);
            return Invoke(nativeHandle =>
            {
                byte[] buffer = new byte[length];
                buffer[0] = reportId;
                int count = CheckResult(api.GetFeatureReport(nativeHandle, buffer), nativeHandle);
                if (count > length)
                    throw new IOException("Impossible HID feature length.");
                return buffer[..count];
            });
        }

        public byte[] Read(int length, int timeoutMilliseconds)
        {
            ValidateLength(length);
            if (timeoutMilliseconds < 0)
                throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            return Invoke(nativeHandle =>
            {
                byte[] buffer = new byte[length];
                int count = CheckResult(api.ReadTimeout(nativeHandle, buffer, timeoutMilliseconds), nativeHandle);
                if (count > length)
                    throw new IOException("Impossible HID input length.");
                return buffer[..count];
            });
        }

        public void SetNonBlocking(bool value) => Invoke(nativeHandle => CheckResult(api.SetNonBlocking(nativeHandle, value ? 1 : 0), nativeHandle));
        public byte[]? GetReportDescriptor(int maximumLength = 4096)
        {
            ValidateLength(maximumLength);
            return Invoke<byte[]?>(nativeHandle =>
            {
                byte[] buffer = new byte[maximumLength];
                int? count = api.GetReportDescriptor(nativeHandle, buffer);
                if (count is null)
                    return null;
                CheckResult(count.Value, nativeHandle);
                if (count > maximumLength)
                    throw new IOException("Impossible HID descriptor length.");
                return buffer[..count.Value];
            });
        }

        // hidapi has no public opened-handle caps API. Never reopen/guess an internal Windows handle.
        public HidReportLengths? GetReportLengths() => Invoke<HidReportLengths?>(_ => null);
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                handle.Dispose();
            }
        }
    }
}

// Packaging supplies exactly hidapi.dll in the application directory. No Python extension/DLL alias guessing.
internal sealed unsafe partial class PInvokeHidApi : IHidApi
{
    internal static Stream? OpenInputStream(byte[] path)
    {
        string name = System.Text.Encoding.UTF8.GetString(path);
        if (!name.StartsWith(@"\\?\hid#", StringComparison.OrdinalIgnoreCase) || name.Contains('\0')) return null;
        // GENERIC_READ, share read/write, OPEN_EXISTING, FILE_FLAG_OVERLAPPED.
        var file = CreateFile(name, 0x80000000, 3, 0, 3, 0x40000000, 0);
        if (file.IsInvalid) { file.Dispose(); return null; }
        try { return new FileStream(file, FileAccess.Read, 1, isAsync: true); }
        catch { file.Dispose(); throw; }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    private bool? includesBusType;
    public bool IncludesBusType => includesBusType ??= ReadBusTypeCapability();
    private static bool ReadBusTypeCapability()
    {
        // hidapi.h v0.15.0: bus_type follows next since 0.13. Older prefixes
        // and injected test backends must never be read past their allocation.
        // https://github.com/libusb/hidapi/blob/hidapi-0.15.0/hidapi/hidapi.h#L167-L173
        try
        {
            nint version = hid_version();
            return version != 0 && Marshal.ReadInt32(version) == 0 && Marshal.ReadInt32(version, 4) >= 13;
        }
        catch (EntryPointNotFoundException) { return false; }
    }
    public nint Enumerate(ushort vendorId, ushort productId) => hid_enumerate(vendorId, productId);
    public void FreeEnumeration(nint handle) => hid_free_enumeration(handle);
    public nint OpenPath(byte[] buffer)
    {
        fixed (byte* bufferPointer = buffer)
            return hid_open_path(bufferPointer);
    }

    public void Close(nint handle) => hid_close(handle);
    public int Write(nint handle, byte[] buffer)
    {
        fixed (byte* bufferPointer = buffer)
            return hid_write(handle, bufferPointer, (nuint)buffer.Length);
    }

    public int SendFeatureReport(nint handle, byte[] buffer)
    {
        fixed (byte* bufferPointer = buffer)
            return hid_send_feature_report(handle, bufferPointer, (nuint)buffer.Length);
    }

    public int GetFeatureReport(nint handle, byte[] buffer)
    {
        fixed (byte* bufferPointer = buffer)
            return hid_get_feature_report(handle, bufferPointer, (nuint)buffer.Length);
    }

    public int ReadTimeout(nint handle, byte[] buffer, int milliseconds)
    {
        fixed (byte* bufferPointer = buffer)
            return hid_read_timeout(handle, bufferPointer, (nuint)buffer.Length, milliseconds);
    }

    public int SetNonBlocking(nint handle, int value) => hid_set_nonblocking(handle, value);
    public int? GetReportDescriptor(nint handle, byte[] buffer)
    {
        try
        {
            fixed (byte* bufferPointer = buffer)
                return hid_get_report_descriptor(handle, bufferPointer, (nuint)buffer.Length);
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    public string? Error(nint handle) => Marshal.PtrToStringUni(hid_error(handle));

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial nint hid_version();

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial nint hid_enumerate(ushort vid, ushort pid);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial void hid_free_enumeration(nint head);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial nint hid_open_path(byte* path);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial void hid_close(nint handle);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial int hid_write(nint handle, byte* data, nuint length);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial int hid_send_feature_report(nint handle, byte* data, nuint length);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial int hid_get_feature_report(nint handle, byte* data, nuint length);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial int hid_read_timeout(nint handle, byte* data, nuint length, int milliseconds);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial int hid_set_nonblocking(nint handle, int value);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial int hid_get_report_descriptor(nint handle, byte* data, nuint length);

    [LibraryImport("hidapi.dll")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static partial nint hid_error(nint handle);
}
