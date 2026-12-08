using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Providers.Vendors;

// Supplemental control-input capability required by providers/turtlebeach.py:
// the source uses hid_get_input_report(07,62), not interrupt or feature reports.
// Keep the frozen shared IHidDevice/native wrapper untouched. One session owns
// one HIDAPI handle for opener, writes, control-input reports and close.
public interface ITurtleBeachSession : IDisposable
{
    int Write(ReadOnlySpan<byte> report);
    byte[] GetInputReport(byte reportId, int length);
}
public interface ITurtleBeachSessionFactory
{
    ITurtleBeachSession Open(byte[] path);
}
public interface ITurtleBeachInputReportApi
{
    int GetInputReport(nint handle, byte[] buffer);
}

public sealed partial class NativeTurtleBeachSessionFactory : ITurtleBeachSessionFactory
{
    private readonly IHidApi api;
    private readonly ITurtleBeachInputReportApi input;
    public NativeTurtleBeachSessionFactory(IHidApi? api = null, ITurtleBeachInputReportApi? input = null)
    {
        this.api = api ?? new PInvokeHidApi();
        this.input = input ?? api as ITurtleBeachInputReportApi ??
            (api is null ? new PInvokeInputReportApi() : throw new ArgumentException("An injected HIDAPI needs its matching control-input capability.", nameof(input)));
    }

    public static ITurtleBeachSessionFactory FromTransport(IHidTransport? transport)
    {
        if (transport is null) return new NativeTurtleBeachSessionFactory();
        if (transport is ITurtleBeachSessionFactory supplied) return supplied;
        if (transport is HidApiNative native)
        {
            IHidApi original = NativeApi(native);
            if (original is PInvokeHidApi) return new NativeTurtleBeachSessionFactory(original, new PInvokeInputReportApi());
            if (original is ITurtleBeachInputReportApi control) return new NativeTurtleBeachSessionFactory(original, control);
        }
        // Never replace a fake/custom backend or an opaque caller cache with real
        // hardware. Registry passes the original backend before its shared cache.
        return new UnavailableSessions();
    }
    // .NET 10 statically resolves this exact typed field in the frozen wrapper.
    // This is not reflection and never inspects hidapi's opaque device layout.
    // Reusing the actual API preserves injected-test isolation and native ownership.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "api")]
    private static extern ref IHidApi NativeApi(HidApiNative transport);
    private sealed class UnavailableSessions : ITurtleBeachSessionFactory
    {
        public ITurtleBeachSession Open(byte[] path) => throw new IOException("This HID backend does not supply Turtle Beach control-input reports.");
    }

    public ITurtleBeachSession Open(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length is 0 or > 32767 || Array.IndexOf(path, (byte)0) >= 0)
            throw new ArgumentException("Invalid HID path.", nameof(path));
        byte[] terminated = new byte[path.Length + 1]; path.CopyTo(terminated, 0);
        nint handle = api.OpenPath(terminated);
        if (handle == 0 || handle == -1) throw new IOException(api.Error(0) ?? "hid_open_path failed.");
        return new Session(api, input, new OwnedHandle(api, handle));
    }
    private sealed class OwnedHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly IHidApi api;
        public OwnedHandle(IHidApi api, nint handle) : base(true) { this.api = api; SetHandle(handle); }
        protected override bool ReleaseHandle() { api.Close(handle); return true; }
    }
    private sealed class Session(IHidApi api, ITurtleBeachInputReportApi input, OwnedHandle handle) : ITurtleBeachSession
    {
        private readonly object gate = new();
        private bool disposed;
        private T Invoke<T>(Func<nint, T> operation)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                bool added = false;
                try { handle.DangerousAddRef(ref added); return operation(handle.DangerousGetHandle()); }
                finally { if (added) handle.DangerousRelease(); }
            }
        }
        private static void ValidateLength(int length)
        { if (length is < 1 or > 1048576) throw new ArgumentOutOfRangeException(nameof(length)); }
        // Python distinguishes -1, a short write and an exception: preserve the
        // signed native result instead of using the frozen wrapper's CheckResult.
        public int Write(ReadOnlySpan<byte> report)
        {
            ValidateLength(report.Length); byte[] copy = report.ToArray();
            return Invoke(h => api.Write(h, copy));
        }
        public byte[] GetInputReport(byte reportId, int length)
        {
            ValidateLength(length);
            return Invoke(h =>
            {
                var buffer = new byte[length]; buffer[0] = reportId;
                int count = input.GetInputReport(h, buffer);
                if (count < 0) throw new IOException(api.Error(h) ?? "hid_get_input_report failed.");
                if (count > length) throw new IOException("Impossible HID control-input length.");
                return buffer[..count];
            });
        }
        public void Dispose()
        {
            lock (gate) { if (disposed) return; disposed = true; handle.Dispose(); }
        }
    }
    private sealed unsafe partial class PInvokeInputReportApi : ITurtleBeachInputReportApi
    {
        public int GetInputReport(nint handle, byte[] buffer)
        { fixed (byte* p = buffer) return hid_get_input_report(handle, p, (nuint)buffer.Length); }
        // hidapi.h v0.15.0 hid_get_input_report: includes report ID in caller
        // buffer. The export is present in the accepted patched DLL.
        [LibraryImport("hidapi.dll")]
        [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        private static partial int hid_get_input_report(nint handle, byte* buffer, nuint length);
    }
}
