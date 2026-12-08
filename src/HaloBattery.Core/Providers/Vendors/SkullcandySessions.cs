using HaloBattery.Core.Transport;
namespace HaloBattery.Core.Providers.Vendors;

// Skullcandy-local capability over the accepted, frozen same-handle raw HIDAPI
// session adapter. No shared interface/native edits, borrowed handles or guessing.
public interface ISkullcandySession : IDisposable
{
    bool CanRead => true;
    int Write(ReadOnlySpan<byte> report);
    byte[] GetInputReport(byte reportId, int length);
    byte[] Read(int length, int timeoutMilliseconds);
}
public interface ISkullcandySessionFactory { ISkullcandySession Open(byte[] path); }
public sealed class NativeSkullcandySessionFactory : ISkullcandySessionFactory
{
    private readonly IHyperXSessionFactory factory;
    public NativeSkullcandySessionFactory(IHidApi? api = null, IHyperXInputReportApi? input = null) : this(new NativeHyperXSessionFactory(api, input)) { }
    public NativeSkullcandySessionFactory(IHyperXSessionFactory factory) { this.factory = factory; }
    public static ISkullcandySessionFactory FromTransport(IHidTransport? transport) => transport is ISkullcandySessionFactory supplied ? supplied : new NativeSkullcandySessionFactory(NativeHyperXSessionFactory.FromTransport(transport));
    public ISkullcandySession Open(byte[] path) => new Session(factory.Open(path));
    private sealed class Session(IHyperXSession session) : ISkullcandySession
    {
        public int Write(ReadOnlySpan<byte> report) => session.Write(report);
        public byte[] GetInputReport(byte reportId, int length) => session.GetInputReport(reportId, length);
        public byte[] Read(int length, int timeoutMilliseconds) => session.Read(length, timeoutMilliseconds);
        public void Dispose() => session.Dispose();
    }
}
