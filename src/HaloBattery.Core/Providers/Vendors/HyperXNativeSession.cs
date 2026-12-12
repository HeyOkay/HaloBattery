using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Providers.Vendors;

// HyperX-local supplemental capability. CloudII Kingston prepares06/62 through
// hid_get_input_report on the SAME owned handle as output/interrupt reads.
// CloudIII needs hid_error text after a negative write for source-only fallback.
// Pattern follows the accepted TurtleBeachNativeSession; no frozen transport,
// native ABI, opaque-device layout or borrowed handle is modified/inspected.
public interface IHyperXInputReportApi { int GetInputReport(nint handle, byte[] buffer); }
public interface IHyperXInputReportDevice { byte[] GetInputReport(byte reportId, int length); }
public interface IHyperXErrorDevice { string Error(); }
public interface IHyperXSession : IDisposable
{
    bool CanGetInputReport => true;
    int Write(ReadOnlySpan<byte> report);
    int SendFeatureReport(ReadOnlySpan<byte> report);
    byte[] GetFeatureReport(byte reportId, int length);
    byte[] GetInputReport(byte reportId, int length);
    byte[] Read(int length, int timeoutMilliseconds);
    void SetNonBlocking(bool nonBlocking);
    string Error();
}
public interface IHyperXSessionFactory { IHyperXSession Open(byte[] path); }
public sealed partial class NativeHyperXSessionFactory : IHyperXSessionFactory
{
    private readonly IHidApi api;
    private readonly IHyperXInputReportApi? input;
    public NativeHyperXSessionFactory(IHidApi? api = null, IHyperXInputReportApi? input = null)
    {
        this.api = api ?? new PInvokeHidApi();
        this.input = input ?? api as IHyperXInputReportApi ?? (this.api is PInvokeHidApi ? new NativeInput() : null);
    }
    public static IHyperXSessionFactory FromTransport(IHidTransport? transport)
    {
        if (transport is null) return new NativeHyperXSessionFactory();
        if (transport is IHyperXSessionFactory factory) return factory;
        if (transport is HidApiNative native) return new NativeHyperXSessionFactory(NativeApi(native));
        return new TransportFactory(transport);
    }
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "api")]
    private static extern ref IHidApi NativeApi(HidApiNative transport);
    private sealed class TransportFactory(IHidTransport transport) : IHyperXSessionFactory
    {
        public IHyperXSession Open(byte[] path) => new TransportSession(transport.OpenPath(path));
    }
    private sealed class TransportSession(IHidDevice device) : IHyperXSession
    {
        public bool CanGetInputReport => device is IHyperXInputReportDevice;
        public int Write(ReadOnlySpan<byte> report) => device.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte reportId, int length) => device.GetFeatureReport(reportId, length);
        public byte[] GetInputReport(byte reportId, int length) => device is IHyperXInputReportDevice control ? control.GetInputReport(reportId, length) : throw new IOException("This backend has no HyperX control-input capability.");
        public byte[] Read(int length, int timeoutMilliseconds) => device.Read(length, timeoutMilliseconds);
        public void SetNonBlocking(bool nonBlocking) => device.SetNonBlocking(nonBlocking);
        public string Error() => device is IHyperXErrorDevice error ? error.Error() : "";
        public void Dispose() => device.Dispose();
    }
    public IHyperXSession Open(byte[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length is 0 or > 32767 || Array.IndexOf(path, (byte)0) >= 0) throw new ArgumentException("Invalid HID path.", nameof(path));
        byte[] terminated = new byte[path.Length + 1]; path.CopyTo(terminated, 0);
        nint pointer = api.OpenPath(terminated);
        if (pointer == 0 || pointer == -1) throw new IOException(api.Error(0) ?? "hid_open_path failed.");
        return new Session(api, input, new OwnedHandle(api, pointer));
    }
    private sealed class OwnedHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly IHidApi owner;
        public OwnedHandle(IHidApi api, nint pointer) : base(true) { owner = api; SetHandle(pointer); }
        protected override bool ReleaseHandle() { try { owner.Close(handle); return true; } catch { return false; } }
    }
    private sealed class Session : IHyperXSession
    {
        private readonly IHidApi api;
        private readonly IHyperXInputReportApi? input;
        private readonly OwnedHandle handle;
        private readonly object gate = new();
        private bool disposed;
        public Session(IHidApi api, IHyperXInputReportApi? input, OwnedHandle handle)
        { this.api = api; this.input = input; this.handle = handle; }
        public bool CanGetInputReport => input is not null;
        private T Invoke<T>(Func<nint, T> operation)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this); bool added = false;
                try { handle.DangerousAddRef(ref added); return operation(handle.DangerousGetHandle()); }
                finally { if (added) handle.DangerousRelease(); }
            }
        }
        private static void Length(int length) { if (length is < 1 or > 1048576) throw new ArgumentOutOfRangeException(nameof(length)); }
        public int Write(ReadOnlySpan<byte> report) { Length(report.Length); byte[] copy = report.ToArray(); return Invoke(h => api.Write(h, copy)); }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { Length(report.Length); byte[] copy = report.ToArray(); return Invoke(h => api.SendFeatureReport(h, copy)); }
        private byte[] Report(byte reportId, int length, bool control)
        {
            Length(length);
            return Invoke(h =>
            {
                byte[] buffer = new byte[length]; buffer[0] = reportId;
                int count = control ? input?.GetInputReport(h, buffer) ?? throw new IOException("Control-input capability unavailable.") : api.GetFeatureReport(h, buffer);
                if (count < 0) throw new IOException(api.Error(h) ?? "HID report failed.");
                if (count > length) throw new IOException("Impossible HID report length."); return buffer[..count];
            });
        }
        public byte[] GetFeatureReport(byte reportId, int length) => Report(reportId, length, false);
        public byte[] GetInputReport(byte reportId, int length) => Report(reportId, length, true);
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Length(length); if (timeoutMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
            return Invoke(h => { var buffer = new byte[length]; int count = api.ReadTimeout(h, buffer, timeoutMilliseconds); if (count < 0) throw new IOException(api.Error(h) ?? "HID input failed."); if (count > length) throw new IOException("Impossible HID input length."); return buffer[..count]; });
        }
        public void SetNonBlocking(bool nonBlocking) => Invoke(h => { int result = api.SetNonBlocking(h, nonBlocking ? 1 : 0); if (result < 0) throw new IOException(api.Error(h) ?? "HID mode failed."); return result; });
        public string Error() => Invoke(h => api.Error(h) ?? "");
        public void Dispose() { lock (gate) { if (disposed) return; disposed = true; handle.Dispose(); } }
    }
    private sealed unsafe partial class NativeInput : IHyperXInputReportApi
    {
        public int GetInputReport(nint handle, byte[] buffer) { fixed (byte* p = buffer) return hid_get_input_report(handle, p, (nuint)buffer.Length); }
        [LibraryImport("hidapi.dll")]
        [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
        private static partial int hid_get_input_report(nint handle, byte* buffer, nuint length);
    }
}
