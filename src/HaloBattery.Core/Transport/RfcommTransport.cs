using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace HaloBattery.Core.Transport;

/// <summary>A Bluetooth Classic RFCOMM client. Tests use a fake; only
/// <see cref="WinsockRfcommTransport"/> opens real sockets.</summary>
public interface IRfcommTransport
{
    /// <summary>Connects to <paramref name="channel"/> of the device at <paramref name="address"/>
    /// (the 48-bit Bluetooth address). Throws <see cref="TimeoutException"/> when the device does
    /// not answer within <paramref name="timeout"/>, <see cref="RfcommException"/> when the
    /// connection is refused or fails, and <see cref="OperationCanceledException"/> on cancellation;
    /// nothing is left open in any of those cases.</summary>
    Task<IRfcommConnection> ConnectAsync(ulong address, int channel, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>One open RFCOMM channel; disposing it closes the socket.</summary>
public interface IRfcommConnection : IDisposable
{
    /// <summary>Sends all of <paramref name="data"/>, or throws (timeout, failure, cancellation).</summary>
    Task SendAsync(byte[] data, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Reads what has arrived into <paramref name="buffer"/>: the byte count, or 0 when the
    /// device closed the channel. Throws <see cref="TimeoutException"/> when nothing arrives within
    /// <paramref name="timeout"/>.</summary>
    Task<int> ReceiveAsync(byte[] buffer, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>A Winsock failure of one step (socket, connect, send, receive), with its WSA error.</summary>
public sealed class RfcommException(string step, int error)
    : IOException($"RFCOMM {step} failed: {Describe(error)}")
{
    public string Step { get; } = step;
    public int Error { get; } = error;

    public static string Describe(int error) => error switch
    {
        10013 => "WSAEACCES 10013, access denied",
        10022 => "WSAEINVAL 10022, invalid argument",
        10047 => "WSAEAFNOSUPPORT 10047, no Bluetooth socket support",
        10048 => "WSAEADDRINUSE 10048, address in use",
        10049 => "WSAEADDRNOTAVAIL 10049, address not available",
        10050 => "WSAENETDOWN 10050, Bluetooth is off or unavailable",
        10051 => "WSAENETUNREACH 10051, network unreachable",
        10053 => "WSAECONNABORTED 10053, connection aborted",
        10054 => "WSAECONNRESET 10054, connection reset by the device",
        10060 => "WSAETIMEDOUT 10060, timed out",
        10061 => "WSAECONNREFUSED 10061, refused by the device",
        10064 => "WSAEHOSTDOWN 10064, device not reachable",
        10065 => "WSAEHOSTUNREACH 10065, device unreachable",
        10091 => "WSASYSNOTREADY 10091, network subsystem not ready",
        _ => "WSA error " + error.ToString(CultureInfo.InvariantCulture)
    };
}

/// <summary>
/// RFCOMM over Winsock: AF_BTH (32), SOCK_STREAM, BTHPROTO_RFCOMM (3), addressed with
/// SOCKADDR_BTH (ws2bth.h, packed: addressFamily, btAddr, serviceClassId, port = the channel).
/// The socket is non-blocking and every wait is a <c>select</c> of at most 100 ms, so a
/// cancellation or deadline is honoured within that slice and no call blocks a thread for the
/// whole timeout. Each connection holds its own WSAStartup reference and closes its socket once.
/// </summary>
public sealed unsafe partial class WinsockRfcommTransport : IRfcommTransport
{
    public static WinsockRfcommTransport Instance { get; } = new();

    private const int AfBth = 32, SockStream = 1, BthProtoRfcomm = 3;
    private const int SocketError = -1, WsaeWouldBlock = 10035;
    private const int SolSocket = 0xFFFF, SoError = 0x1007;
    private const int Fionbio = unchecked((int)0x8004667E);
    private static readonly nint InvalidSocket = -1;
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(100);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SockAddrBth
    {
        public ushort AddressFamily;
        public ulong Address;
        public Guid ServiceClassId;
        public uint Port;
    }

    // fd_set with room for one socket: Winsock reads only fd_count entries.
    [StructLayout(LayoutKind.Sequential)]
    private struct FdSet { public uint Count; public nint Socket; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeVal { public int Seconds; public int Microseconds; }

    private enum Wait { Read, Write }

    public Task<IRfcommConnection> ConnectAsync(ulong address, int channel, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (channel is < 1 or > 30) throw new ArgumentOutOfRangeException(nameof(channel));
        if (address == 0 || address > 0xFFFF_FFFF_FFFF) throw new ArgumentOutOfRangeException(nameof(address));
        return Task.Run<IRfcommConnection>(() => Connect(address, channel, timeout, cancellationToken), cancellationToken);
    }

    private static Connection Connect(ulong address, int channel, TimeSpan timeout, CancellationToken cancellationToken)
    {
        long deadline = Deadline(timeout);
        byte* data = stackalloc byte[512];   // WSADATA is 408 bytes on x64
        int started = WSAStartup(0x0202, data);
        if (started != 0) throw new RfcommException("startup", started);
        nint socket = InvalidSocket;
        bool handedOver = false;
        try
        {
            socket = OpenSocket(AfBth, SockStream, BthProtoRfcomm);
            if (socket == InvalidSocket) throw new RfcommException("socket", WSAGetLastError());
            uint nonBlocking = 1;
            if (IoctlSocket(socket, Fionbio, &nonBlocking) != 0) throw new RfcommException("socket", WSAGetLastError());
            var target = new SockAddrBth { AddressFamily = AfBth, Address = address, ServiceClassId = Guid.Empty, Port = (uint)channel };
            if (ConnectSocket(socket, &target, sizeof(SockAddrBth)) != 0)
            {
                int error = WSAGetLastError();
                if (error != WsaeWouldBlock) throw new RfcommException("connect", error);
                WaitFor(socket, Wait.Write, deadline, "connect", cancellationToken);
            }
            var connection = new Connection(socket);
            handedOver = true;
            return connection;
        }
        finally
        {
            // Refused, timed out or cancelled: nothing stays open.
            if (!handedOver)
            {
                if (socket != InvalidSocket) _ = CloseSocket(socket);
                _ = WSACleanup();
            }
        }
    }

    private static long Deadline(TimeSpan timeout) =>
        Stopwatch.GetTimestamp() + (long)(Math.Max(0, timeout.TotalSeconds) * Stopwatch.Frequency);

    /// <summary>Waits until the socket is readable/writable, the deadline passes (TimeoutException)
    /// or the token is cancelled; a pending connect that failed shows in the exception set.</summary>
    private static void WaitFor(nint socket, Wait wait, long deadline, string step, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long left = deadline - Stopwatch.GetTimestamp();
            if (left <= 0) throw new TimeoutException($"RFCOMM {step} timed out.");
            double seconds = Math.Min(Slice.TotalSeconds, (double)left / Stopwatch.Frequency);
            var time = new TimeVal { Seconds = 0, Microseconds = Math.Max(1000, (int)(seconds * 1_000_000)) };
            var ready = new FdSet { Count = 1, Socket = socket };
            var failed = new FdSet { Count = 1, Socket = socket };
            int count = wait == Wait.Read
                ? Select(0, &ready, null, &failed, &time)
                : Select(0, null, &ready, &failed, &time);
            if (count == SocketError) throw new RfcommException(step, WSAGetLastError());
            if (count == 0) continue;
            if (failed.Count > 0)
            {
                int error = 0, length = sizeof(int);
                if (GetSockOpt(socket, SolSocket, SoError, &error, &length) != 0) error = WSAGetLastError();
                throw new RfcommException(step, error);
            }
            if (ready.Count > 0) return;
        }
    }

    private sealed class Connection : IRfcommConnection
    {
        private nint socket;
        private int busy;

        public Connection(nint socket) => this.socket = socket;

        public Task SendAsync(byte[] data, TimeSpan timeout, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(data);
            return Task.Run(() => Exclusive(() =>
            {
                long deadline = Deadline(timeout);
                int sent = 0;
                while (sent < data.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int count;
                    fixed (byte* pointer = data) count = SendBytes(Open, pointer + sent, data.Length - sent, 0);
                    if (count == SocketError)
                    {
                        int error = WSAGetLastError();
                        if (error != WsaeWouldBlock) throw new RfcommException("send", error);
                        WaitFor(Open, Wait.Write, deadline, "send", cancellationToken);
                        continue;
                    }
                    sent += count;
                }
                return 0;
            }), cancellationToken);
        }

        public Task<int> ReceiveAsync(byte[] buffer, TimeSpan timeout, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (buffer.Length == 0) throw new ArgumentException("Empty receive buffer.", nameof(buffer));
            return Task.Run(() => Exclusive(() =>
            {
                long deadline = Deadline(timeout);
                while (true)
                {
                    WaitFor(Open, Wait.Read, deadline, "receive", cancellationToken);
                    int count;
                    fixed (byte* pointer = buffer) count = ReceiveBytes(Open, pointer, buffer.Length, 0);
                    if (count >= 0) return count;
                    int error = WSAGetLastError();
                    if (error != WsaeWouldBlock) throw new RfcommException("receive", error);
                }
            }), cancellationToken);
        }

        private nint Open
        {
            get
            {
                nint value = Volatile.Read(ref socket);
                ObjectDisposedException.ThrowIf(value == InvalidSocket, this);
                return value;
            }
        }

        // One call at a time; Dispose waits for none, because every call ends within a 100 ms slice
        // and callers dispose only after their call has returned.
        private T Exclusive<T>(Func<T> call)
        {
            if (Interlocked.Exchange(ref busy, 1) != 0) throw new InvalidOperationException("Another RFCOMM call is in progress.");
            try { return call(); }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Dispose()
        {
            nint value = Interlocked.Exchange(ref socket, InvalidSocket);
            if (value == InvalidSocket) return;
            _ = CloseSocket(value);
            _ = WSACleanup();
        }
    }

    [LibraryImport("ws2_32.dll")] private static partial int WSAStartup(ushort version, byte* data);
    [LibraryImport("ws2_32.dll")] private static partial int WSACleanup();
    [LibraryImport("ws2_32.dll")] private static partial int WSAGetLastError();
    [LibraryImport("ws2_32.dll", EntryPoint = "socket")] private static partial nint OpenSocket(int family, int type, int protocol);
    [LibraryImport("ws2_32.dll", EntryPoint = "ioctlsocket")] private static partial int IoctlSocket(nint socket, int command, uint* argument);
    [LibraryImport("ws2_32.dll", EntryPoint = "connect")] private static partial int ConnectSocket(nint socket, SockAddrBth* address, int length);
    [LibraryImport("ws2_32.dll", EntryPoint = "select")] private static partial int Select(int ignored, FdSet* read, FdSet* write, FdSet* error, TimeVal* timeout);
    [LibraryImport("ws2_32.dll", EntryPoint = "send")] private static partial int SendBytes(nint socket, byte* data, int length, int flags);
    [LibraryImport("ws2_32.dll", EntryPoint = "recv")] private static partial int ReceiveBytes(nint socket, byte* data, int length, int flags);
    [LibraryImport("ws2_32.dll", EntryPoint = "getsockopt")] private static partial int GetSockOpt(nint socket, int level, int name, int* value, int* length);
    [LibraryImport("ws2_32.dll", EntryPoint = "closesocket")] private static partial int CloseSocket(nint socket);
}
