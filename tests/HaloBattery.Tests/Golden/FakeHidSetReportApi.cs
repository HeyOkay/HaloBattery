using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>tests/test_pulsar.py SetOutputQueryCancelTests' fake kernel32/hid.dll (#571/#574):
/// CreateFileW 0x100, CreateEventW 0x200, WaitForSingleObject WAIT_TIMEOUT, GetOverlappedResult
/// False, CancelIoEx/CloseHandle/HidD_SetOutputReport True; ReadFile answers the scripted
/// reports synchronously, then goes pending with ERROR_IO_PENDING. Every call is recorded.
/// With <see cref="KernelLike"/> it also marks OVERLAPPED.Internal the way the kernel does.</summary>
public sealed class FakeHidSetReportApi(IEnumerable<byte[]>? answers = null) : IHidSetReportApi
{
    public const uint WaitTimeout = 0x102;
    private const long StatusPending = 0x103, StatusCancelled = unchecked((long)0xC0000120);
    private readonly Queue<byte[]> reads = new(answers ?? []);
    private int error;
    public List<(string Name, object?[] Args)> Calls { get; } = [];
    public List<byte[]> Reports { get; } = [];
    public nint File { get; init; } = 0x100;
    public nint Event { get; init; } = 0x200;
    public bool Accept { get; init; } = true;
    public uint Wait { get; init; } = WaitTimeout;
    public int PendingError { get; init; } = HidOutputReportNative.ErrorIoPending;
    /// <summary>A pending read sets Internal to STATUS_PENDING; the bWait=TRUE drain completes it
    /// (STATUS_CANCELLED) unless <see cref="DrainNeverCompletes"/>.</summary>
    public bool KernelLike { get; init; }
    public bool DrainNeverCompletes { get; init; }
    public IEnumerable<string> Names => Calls.Select(c => c.Name);

    public nint CreateFile(string path, uint access, uint share, uint disposition, uint flags)
    { Calls.Add(("CreateFileW", [path, access, share, disposition, flags])); return File; }
    public bool SetOutputReport(nint handle, nint report, uint length)
    {
        var copy = new byte[length]; Marshal.Copy(report, copy, 0, (int)length); Reports.Add(copy);
        Calls.Add(("HidD_SetOutputReport", [handle, length])); return Accept;
    }
    public nint CreateEvent(bool manualReset, bool initialState) { Calls.Add(("CreateEventW", [manualReset, initialState])); return Event; }
    public bool ReadFile(nint handle, nint buffer, uint length, out uint read, nint overlapped)
    {
        Calls.Add(("ReadFile", [handle, length, Marshal.ReadIntPtr(overlapped, 2 * IntPtr.Size + 8)]));
        if (!reads.TryDequeue(out var answer))
        {
            error = PendingError; read = 0;
            if (KernelLike && error == HidOutputReportNative.ErrorIoPending) Marshal.WriteIntPtr(overlapped, (nint)StatusPending);
            return false;
        }
        Marshal.Copy(answer, 0, buffer, answer.Length); read = (uint)answer.Length; return true;
    }
    public int LastError() => error;
    public uint WaitForSingleObject(nint handle, uint milliseconds) { Calls.Add(("WaitForSingleObject", [handle, milliseconds])); return Wait; }
    public bool GetOverlappedResult(nint handle, nint overlapped, out uint read, bool wait)
    {
        Calls.Add(("GetOverlappedResult", [handle, wait])); read = 0;
        if (KernelLike && wait && !DrainNeverCompletes) Marshal.WriteIntPtr(overlapped, unchecked((nint)StatusCancelled));
        return false;
    }
    public bool CancelIoEx(nint handle, nint overlapped) { Calls.Add(("CancelIoEx", [handle])); return true; }
    public bool CloseHandle(nint handle) { Calls.Add(("CloseHandle", [handle])); return true; }
}
