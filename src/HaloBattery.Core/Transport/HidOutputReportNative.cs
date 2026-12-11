using System.Runtime.InteropServices;
using System.Text;

namespace HaloBattery.Core.Transport;

// Port of providers/compx.py set_output_query (#571/#574): some 8K CompX dongles (ATK
// 373B:1278) refuse WriteFile on their vendor collection and only answer when the same
// frame is sent as HID SET_REPORT. hidapi has no call for that, so the collection is
// opened with CreateFileW (overlapped), the report goes out with HidD_SetOutputReport and
// replies are read with overlapped ReadFile on the same handle.
//
// A read that times out is cancelled with CancelIoEx and then waited for with
// GetOverlappedResult(bWait=TRUE) before its OVERLAPPED, buffer and event are released:
// the cancelled read still completes into them, so freeing first lets the kernel write
// into freed memory and signal a closed (possibly reused) handle. This is the
// cancel_and_drain_io rule of native/hidapi/windows-lifetime.patch. When the drain shows
// the read completed after all (it raced the cancel), its bytes are returned.

/// <summary>Injectable raw kernel32/hid.dll boundary of the SET_REPORT path. Handles and
/// pointers are raw; a fake may write the read buffer and OVERLAPPED like the kernel.</summary>
public interface IHidSetReportApi
{
    nint CreateFile(string path, uint access, uint share, uint disposition, uint flags);
    bool SetOutputReport(nint handle, nint report, uint length);
    nint CreateEvent(bool manualReset, bool initialState);
    bool ReadFile(nint handle, nint buffer, uint length, out uint read, nint overlapped);
    /// <summary>GetLastError of the previous call (ReadFile).</summary>
    int LastError();
    uint WaitForSingleObject(nint handle, uint milliseconds);
    bool GetOverlappedResult(nint handle, nint overlapped, out uint read, bool wait);
    bool CancelIoEx(nint handle, nint overlapped);
    bool CloseHandle(nint handle);
}

/// <summary>The SET_REPORT channel over <see cref="IHidSetReportApi"/> (compx.set_output_query).</summary>
public sealed unsafe class HidOutputReportNative : IHidOutputReportChannel
{
    // compx.py _GENERIC_READ_WRITE, FILE_SHARE_READ|WRITE, OPEN_EXISTING, _FILE_FLAG_OVERLAPPED
    public const uint GenericReadWrite = 0x80000000 | 0x40000000, ShareReadWrite = 3, OpenExisting = 3, FileFlagOverlapped = 0x40000000;
    public const int ErrorIoPending = 997;
    public const uint WaitObject0 = 0;
    // OVERLAPPED.Internal while the kernel still owns the request (STATUS_PENDING).
    private const long StatusPending = 0x103;
    private readonly object gate = new();
    private readonly IHidSetReportApi api;
    private readonly nint handle;
    private bool disposed;
    /// <summary>Reads whose cancellation never finished: their memory is never freed.</summary>
    public int Abandoned { get; private set; }

    private HidOutputReportNative(IHidSetReportApi api, nint handle) { this.api = api; this.handle = handle; }

    /// <summary>Opens the collection the way compx.set_output_query does; throws when it cannot.</summary>
    public static HidOutputReportNative Open(IHidSetReportApi api, byte[] path)
    {
        ArgumentNullException.ThrowIfNull(api); ArgumentNullException.ThrowIfNull(path);
        if (path.Length is 0 or > 32767 || Array.IndexOf(path, (byte)0) >= 0) throw new ArgumentException("Invalid HID path.", nameof(path));
        string name = Encoding.UTF8.GetString(path);
        nint opened = api.CreateFile(name, GenericReadWrite, ShareReadWrite, OpenExisting, FileFlagOverlapped);
        if (opened == 0 || opened == -1) throw new IOException("CreateFileW failed for the SET_REPORT path.");
        return new(api, opened);
    }

    public bool SetOutputReport(ReadOnlySpan<byte> report)
    {
        if (report.Length is < 1 or > 1048576) throw new ArgumentOutOfRangeException(nameof(report));
        byte[] copy = report.ToArray();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            fixed (byte* pointer = copy) return api.SetOutputReport(handle, (nint)pointer, (uint)copy.Length);
        }
    }

    public byte[] Read(int length, int timeoutMilliseconds)
    {
        if (length is < 1 or > 1048576) throw new ArgumentOutOfRangeException(nameof(length));
        ArgumentOutOfRangeException.ThrowIfNegative(timeoutMilliseconds);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            nint ev = api.CreateEvent(true, false);
            if (ev == 0) throw new IOException("CreateEventW failed.");
            // Native memory: the kernel may write it after this call returns, so it must not move.
            var overlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
            byte* buffer = (byte*)NativeMemory.AllocZeroed((nuint)length);
            bool release = true;
            try
            {
                overlapped->EventHandle = ev;
                if (!api.ReadFile(handle, (nint)buffer, (uint)length, out uint read, (nint)overlapped))
                {
                    if (api.LastError() != ErrorIoPending) throw new IOException("ReadFile failed on the SET_REPORT path.");
                    if (api.WaitForSingleObject(ev, (uint)timeoutMilliseconds) != WaitObject0)
                    {
                        api.CancelIoEx(handle, (nint)overlapped);
                        // The cancelled read still completes into the OVERLAPPED, the buffer
                        // and the event: wait for it before any of them is released.
                        bool drained = api.GetOverlappedResult(handle, (nint)overlapped, out uint late, true);
                        if ((long)overlapped->InternalLow == StatusPending) { release = false; Abandoned++; return []; }
                        // The read may have completed between the timeout and CancelIoEx: then the
                        // drain succeeds with the report in the buffer, which is a real reply and
                        // must not be thrown away.
                        if (drained && late > 0) return new ReadOnlySpan<byte>(buffer, (int)Math.Min(late, (uint)length)).ToArray();
                        return [];
                    }
                    if (!api.GetOverlappedResult(handle, (nint)overlapped, out read, false)) return [];
                }
                return new ReadOnlySpan<byte>(buffer, (int)Math.Min(read, (uint)length)).ToArray();
            }
            finally
            {
                // A read that is somehow still pending keeps its memory and event for good.
                if (release)
                {
                    api.CloseHandle(ev);
                    NativeMemory.Free(buffer);
                    NativeMemory.Free(overlapped);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            api.CloseHandle(handle);
        }
    }
}

/// <summary>Windows kernel32/hid.dll implementation of <see cref="IHidSetReportApi"/>.</summary>
internal sealed unsafe partial class PInvokeHidSetReportApi : IHidSetReportApi
{
    public nint CreateFile(string path, uint access, uint share, uint disposition, uint flags) => CreateFileW(path, access, share, 0, disposition, flags, 0);
    public bool SetOutputReport(nint handle, nint report, uint length) => HidD_SetOutputReport(handle, (void*)report, length) != 0;
    public nint CreateEvent(bool manualReset, bool initialState) => CreateEventW(0, manualReset ? 1 : 0, initialState ? 1 : 0, 0);
    public bool ReadFile(nint handle, nint buffer, uint length, out uint read, nint overlapped)
    {
        uint count = 0;
        int ok = ReadFileNative(handle, (void*)buffer, length, &count, (NativeOverlapped*)overlapped);
        read = count; return ok != 0;
    }
    public int LastError() => Marshal.GetLastPInvokeError();
    public uint WaitForSingleObject(nint handle, uint milliseconds) => WaitForSingleObjectNative(handle, milliseconds);
    public bool GetOverlappedResult(nint handle, nint overlapped, out uint read, bool wait)
    {
        uint count = 0;
        int ok = GetOverlappedResultNative(handle, (NativeOverlapped*)overlapped, &count, wait ? 1 : 0);
        read = count; return ok != 0;
    }
    public bool CancelIoEx(nint handle, nint overlapped) => CancelIoExNative(handle, (NativeOverlapped*)overlapped) != 0;
    public bool CloseHandle(nint handle) => CloseHandleNative(handle) != 0;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("hid.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial byte HidD_SetOutputReport(nint handle, void* report, uint length);
    [LibraryImport("kernel32.dll", EntryPoint = "CreateEventW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateEventW(nint attributes, int manualReset, int initialState, nint name);
    [LibraryImport("kernel32.dll", EntryPoint = "ReadFile", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ReadFileNative(nint handle, void* buffer, uint length, uint* read, NativeOverlapped* overlapped);
    [LibraryImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint WaitForSingleObjectNative(nint handle, uint milliseconds);
    [LibraryImport("kernel32.dll", EntryPoint = "GetOverlappedResult", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetOverlappedResultNative(nint handle, NativeOverlapped* overlapped, uint* read, int wait);
    [LibraryImport("kernel32.dll", EntryPoint = "CancelIoEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CancelIoExNative(nint handle, NativeOverlapped* overlapped);
    [LibraryImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CloseHandleNative(nint handle);
}
