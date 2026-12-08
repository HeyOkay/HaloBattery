using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

internal static class KeyboardReceiversTestWire
{
    public static HidDeviceInfo Aula(string path = "a") => Info(0x05ac, 0x024f, path, 0xff60, 0x61, 3, "F108Pro Dongle");
    public static HidDeviceInfo X66(string path = "a") => Info(0x0c45, 0xfefe, path, 0xff60, 0x61, 3, "X66 2.4G");
    public static HidDeviceInfo Atk(string path = "a", bool cable = false, string? product = null) => Info(0x320f, cable ? 0x5055 : 0x5088, path, 0xff1c, 0x92, 3, product ?? (cable ? "ATK V75X" : "ATK V75X 2.4G Dongle"));
    public static byte[] SonixRequest() { var r = Packet(33, 0, 0x20, 1); r[32] = 0x21; return r; }
    public static byte[] SonixReply(byte level = 33) { var r = Packet(33, 0, 0x20, 1, 0, level); r[32] = (byte)(r[..32].Sum(x => x) & 255); return r; }
    public static byte[] AtkRequest(int sequence = 1) => Packet(32, 4, (byte)sequence, (byte)(sequence >> 8), 0x1a);
    public static byte[] AtkReply(byte level = 59, byte state = 0, int sequence = 1) { var r = Packet(64, 4, (byte)sequence, (byte)(sequence >> 8), 0x1a); r[8] = level; r[9] = state; return r; }
    public static void AtkQuery(List<HidReplayStep> s, HidDeviceInfo a, byte level = 59, byte state = 0, int sequence = 1)
    { s.Add(Open(a)); s.Add(Write(AtkRequest(sequence))); s.Add(Read(64, 100, AtkReply(level, state, sequence))); s.Add(Close()); }
    public static void X66Query(List<HidReplayStep> s, HidDeviceInfo a, byte level = 59)
    { s.Add(Open(a)); s.Add(Write(SonixRequest())); s.Add(Read(33, 300, SonixReply(level))); s.Add(Close()); }
}
