using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

internal static class ReceiverSelectorsTestWire
{
    public static HidDeviceInfo Dareu(string path = "c", int pid = 0x1074, bool reply = false) => Info(0x260d, pid, path, reply ? 0xff01 : 0xff02, reply ? 0 : 2);
    public static HidDeviceInfo IRocks(string path = "c", int pid = 0xc009, bool reply = false) => Info(0x14a5, pid, path, reply ? 0xff01 : 0xff02, reply ? 0 : 2);
    public static HidDeviceInfo Inphic(string path = "a", int pid = 0xfa65, int page = 0xa, int usage = 0) => Info(0x1d57, pid, path, page, usage);
    public static HidDeviceInfo Rapoo(string path = "a", int pid = 0x1413, int page = 0xff00, int usage = 2, int iface = 1) => Info(0x24ae, pid, path, page, usage, iface);
    public static byte[] CompxRequest(byte command = 4) { var r = Packet(17, 8, command); r[16] = command == 3 ? (byte)0x4a : (byte)0x49; return r; }
    public static byte[] CompxReply(byte level = 55, byte charge = 0, byte header = 9, byte command = 4, byte status = 0)
    { var r = Packet(17, header, command, status, 0, 0, command == 4 ? (byte)2 : (byte)1, level, charge); r[16] = (byte)((0x55 - r[..16].Sum(b => b)) & 255); return r; }
    public static byte[] InphicFrame(byte model = 0x95, byte level = 75, byte sub = 1) => [3, model, 0x40, sub, level];
    public static byte[] RapooFrame(byte level = 84, byte state = 1, bool bd = false) => bd ? new byte[] { 0xbd, 1, 0, 7, 0, 0x46, 0, state, level, 0xad, 0xcf, 0x7d } : new byte[] { 7, 2, 1, 0xd0, 7, 0xd0, 7, state, level, 0, 1, 1, 1 };
    public static byte[] Vt9(byte level = 100, byte state = 1) => [0xbb, 0xb0, 0x42, 0x20, 3, state, level];
    public static void DareuQuery(List<HidReplayStep> s, HidDeviceInfo c, HidDeviceInfo r, byte[]? answer)
    { s.Add(Open(r, "r")); s.Add(Open(c, "c")); s.Add(Read(17, 30, id: "r")); s.Add(Send(CompxRequest(), "c")); s.Add(Read(17, 250, answer, "r")); s.Add(Close("r")); s.Add(Close("c")); }
    public static void IRocksQuery(List<HidReplayStep> s, HidDeviceInfo c, HidDeviceInfo r, bool check = true, bool online = true, byte[]? power = null)
    {
        s.Add(Open(r, "r")); s.Add(Open(c, "c")); s.Add(Read(17, 30, id: "r"));
        if (check) { s.Add(Send(CompxRequest(3), "c")); s.Add(Read(17, 500, CompxReply(online ? (byte)1 : (byte)0, command: 3), "r")); if (!online) { s.Add(Close("r")); s.Add(Close("c")); return; } s.Add(Read(17, 30, id: "r")); }
        s.Add(Send(CompxRequest(), "c")); s.Add(Read(17, 250, power, "r")); s.Add(Close("r")); s.Add(Close("c"));
    }
    public static void Passive(List<HidReplayStep> s, HidDeviceInfo a, int length, byte[]? frame = null, int attempts = 1)
    { s.Add(Open(a)); for (int i = 0; i < attempts; i++) s.Add(Read(length, 250, frame)); s.Add(Close()); }
}
