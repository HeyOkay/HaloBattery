using System.Runtime.CompilerServices;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// New Aurora consumers only. A typed access to the frozen forwarding cache
// preserves its actual backend identity, including injected/opaque transports.
// Raw signed results reuse the accepted provider-local HyperX session boundary;
// no native handle/opaque hid_device layout is borrowed or reflected over.
internal static class AuroraHidBackend
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "inner")]
    private static extern ref IHidTransport Inner(HidEnumerationCache cache);
    public static IHidTransport Unwrap(IHidTransport transport)
    {
        // Host has one cache, but nested deterministic test wrappers are valid.
        var seen = new HashSet<IHidTransport>(ReferenceEqualityComparer.Instance);
        while (transport is HidEnumerationCache cache && seen.Add(transport)) transport = Inner(cache);
        return transport;
    }
    public static bool IsNative(IHidTransport transport) => Unwrap(transport) is HidApiNative;
    public static IHyperXSessionFactory Sessions(IHidTransport transport) => NativeHyperXSessionFactory.FromTransport(Unwrap(transport));
}
