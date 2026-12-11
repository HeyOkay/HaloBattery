using System.IO.Ports;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests;

// providers/atk_n9.py opens serial.Serial(device, 9600, timeout=0.1, write_timeout=0.5): 8N1, no
// flow control, and pyserial asserts DTR and RTS on open. SerialPort leaves both low by default.
public sealed class AtkN9SerialPortSettingsTests
{
    [Fact]
    public void ThePortIsConfiguredAsPyserialOpensIt()
    {
        using var port = AtkN9SerialTransport.CreatePort("COM250", 9600, 100, 500);
        Assert.False(port.IsOpen);
        Assert.Equal(("COM250", 9600, Parity.None, 8, StopBits.One, Handshake.None),
            (port.PortName, port.BaudRate, port.Parity, port.DataBits, port.StopBits, port.Handshake));
        Assert.Equal((100, 500), (port.ReadTimeout, port.WriteTimeout));
        Assert.True(port.DtrEnable);
        Assert.True(port.RtsEnable);
    }
}
