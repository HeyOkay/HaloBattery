using System.IO.Ports;

namespace HaloBattery.Core.Transport;

public interface ISerialConnection : IDisposable
{
    int Read(byte[] buffer, int offset, int count);
    void Write(byte[] buffer, int offset, int count);
}

public interface ISerialTransport
{
    IReadOnlyList<string> PortNames();
    ISerialConnection Open(string portName, int baudRate, int readTimeoutMilliseconds = 500, int writeTimeoutMilliseconds = 500);
}

// Explicit open only; enumeration never activates a port and no protocol bytes are invented here.
public sealed class SerialTransport : ISerialTransport
{
    public IReadOnlyList<string> PortNames() => SerialPort.GetPortNames();
    public ISerialConnection Open(string portName, int baudRate, int readTimeoutMilliseconds = 500, int writeTimeoutMilliseconds = 500)
    {
        if (string.IsNullOrWhiteSpace(portName))
            throw new ArgumentException("A serial port is required.", nameof(portName));
        if (baudRate <= 0 || readTimeoutMilliseconds <= 0 || writeTimeoutMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(baudRate));
        var port = new SerialPort(portName, baudRate)
        {
            ReadTimeout = readTimeoutMilliseconds,
            WriteTimeout = writeTimeoutMilliseconds
        };
        try
        {
            port.Open();
            return new Connection(port);
        }
        catch
        {
            port.Dispose();
            throw;
        }
    }

    private sealed class Connection(SerialPort port) : ISerialConnection
    {
        private readonly object gate = new();
        private bool disposed;
        public int Read(byte[] buffer, int offset, int count)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return port.Read(buffer, offset, count);
            }
        }

        public void Write(byte[] buffer, int offset, int count)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                port.Write(buffer, offset, count);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                port.Dispose();
            }
        }
    }
}
