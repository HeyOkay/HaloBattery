using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// HidOutputReportNative.Read after WAIT_TIMEOUT: CancelIoEx, then GetOverlappedResult(bWait=TRUE)
// before anything is freed. When that drain shows the read completed after all (it raced the
// cancel), the received report is returned instead of being discarded.
public sealed class HidOutputReportNativeDrainTests
{
    private const long StatusPending = 0x103, StatusSuccess = 0, StatusCancelled = unchecked((long)0xC0000120);

    /// <summary>A pending ReadFile that times out; the bWait=TRUE drain completes it with
    /// <see cref="Late"/> written into the buffer (success), or cancels it when Late is null.</summary>
    private sealed class RacingApi : IHidSetReportApi
    {
        public byte[]? Late;
        public bool DrainNeverCompletes;
        public readonly List<string> Names = [];
        private nint buffer;
        public nint CreateFile(string path, uint access, uint share, uint disposition, uint flags) { Names.Add("CreateFileW"); return 0x100; }
        public bool SetOutputReport(nint handle, nint report, uint length) { Names.Add("HidD_SetOutputReport"); return true; }
        public nint CreateEvent(bool manualReset, bool initialState) { Names.Add("CreateEventW"); return 0x200; }
        public bool ReadFile(nint handle, nint buffer, uint length, out uint read, nint overlapped)
        {
            Names.Add("ReadFile"); this.buffer = buffer; read = 0;
            Marshal.WriteIntPtr(overlapped, (nint)StatusPending); return false;
        }
        public int LastError() => HidOutputReportNative.ErrorIoPending;
        public uint WaitForSingleObject(nint handle, uint milliseconds) { Names.Add("WaitForSingleObject"); return 0x102; }
        public bool GetOverlappedResult(nint handle, nint overlapped, out uint read, bool wait)
        {
            Names.Add("GetOverlappedResult"); Assert.True(wait); read = 0;
            if (DrainNeverCompletes) return false;
            if (Late is null) { Marshal.WriteIntPtr(overlapped, unchecked((nint)StatusCancelled)); return false; }
            Marshal.Copy(Late, 0, buffer, Late.Length); read = (uint)Late.Length;
            Marshal.WriteIntPtr(overlapped, (nint)StatusSuccess); return true;
        }
        public bool CancelIoEx(nint handle, nint overlapped) { Names.Add("CancelIoEx"); return true; }
        public bool CloseHandle(nint handle) { Names.Add("CloseHandle"); return true; }
    }

    private static readonly string[] DrainedAndReleased = ["CreateFileW", "CreateEventW", "ReadFile", "WaitForSingleObject", "CancelIoEx", "GetOverlappedResult", "CloseHandle"];

    [Fact]
    public void AReadThatCompletesDuringTheCancelIsReturned()
    {
        var api = new RacingApi { Late = [0x08, 0x04, 0x00, 0x61] };
        using var channel = HidOutputReportNative.Open(api, "x"u8.ToArray());
        Assert.Equal(new byte[] { 0x08, 0x04, 0x00, 0x61 }, channel.Read(17, 5));
        Assert.Equal(0, channel.Abandoned);
        Assert.Equal(DrainedAndReleased, api.Names);
    }

    [Fact]
    public void ALateReplyIsCutToTheRequestedLength()
    {
        var api = new RacingApi { Late = [1, 2, 3, 4, 5, 6] };
        using var channel = HidOutputReportNative.Open(api, "x"u8.ToArray());
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, channel.Read(6, 5));
    }

    [Fact]
    public void ACancelledReadIsStillEmptyAndReleased()
    {
        var api = new RacingApi();
        using var channel = HidOutputReportNative.Open(api, "x"u8.ToArray());
        Assert.Empty(channel.Read(17, 5));
        Assert.Equal(0, channel.Abandoned);
        Assert.Equal(DrainedAndReleased, api.Names);
    }

    [Fact]
    public void ADrainThatLeavesTheReadPendingStillAbandonsItsMemory()
    {
        var api = new RacingApi { Late = [1, 2, 3], DrainNeverCompletes = true };
        using var channel = HidOutputReportNative.Open(api, "x"u8.ToArray());
        Assert.Empty(channel.Read(17, 5));
        Assert.Equal(1, channel.Abandoned);
        Assert.DoesNotContain("CloseHandle", api.Names);
    }
}
