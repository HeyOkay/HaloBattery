using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

internal static class AudioDialectTestWire
{
    public static HidDeviceInfo H9II(string path = "a") => Info(0x054c, 0x0fa8, path, 0xff04, 1, 5);
    public static HidDeviceInfo H5(string path = "a") => Info(0x054c, 0x0ebf, path, 0xff04, 1, 5);
    public static HidDeviceInfo Poly(string path = "a", int pid = 0x02f7, int iface = 3) => Info(0x047f, pid, path, 0xffa2, 3, iface);
    public static HidDeviceInfo Skull(string path = "a", int pid = 0x3210) => Info(0x34f0, pid, path, 0xff13, 1, 5);
    public static byte[] H9IIRequest() => Packet(64, Convert.FromHexString("020c0100fc0896c34106010100a2"));
    public static byte[] H9IIStatus(byte level = 60, byte charge = 0) { var r = Packet(64, Convert.FromHexString("02000000000096c3410600000000003c")); r[14] = charge; r[15] = level; return r; }
    public static string H9IIKey(HidDeviceInfo d) { var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(d.Path).ToLowerInvariant()); return "sony_h9ii:" + Convert.ToHexString(SHA256.HashData(normalized)).ToLowerInvariant(); }
    public static byte[] H9Init1() => Convert.FromHexString("0100fc0896c321010101007d");
    public static byte[] H9Init2() => Convert.FromHexString("0100fc0896c341020101009e");
    public static byte[] H9Query() => Convert.FromHexString("0100fc0896c34104010100a0");
    public static byte[] SerialFrame(byte level = 73, byte status = 1) => [4, 0xff, 0x0b, 0, 0x96, 0xc3, 0x14, 4, 0, 0, 0, status, level, 0];
    public static byte[] H5Request() => Packet(64, Convert.FromHexString("020c0100fc0896c34104010201a2"));
    public static byte[] H5Reply(byte level = 50, byte status = 0, int tid = 0x0102)
    { var f = SerialFrame(level, status); f[8] = 0x10; f[9] = (byte)tid; f[10] = (byte)(tid >> 8); f[13] = (byte)(f[4..13].Sum(b => b) & 255); return Packet(64, [2, 14, .. f]); }
    public static byte[] PolyFrame(byte op = 1, byte group = 1, byte item = 2, byte address = 0x20) => Packet(64, 7, 1, 1, 0x10, op == 2 ? (byte)6 : (byte)7, address, 0, 0, op, group, item);
    public static byte[] PolyReply(byte op = 8, byte group = 1, byte item = 2, byte address = 2, byte level = 7, byte count = 11, byte charge = 0)
    { var r = Packet(64, 7, 1, 1, 0x10, 0x0b, address, 0, 0, op, group, item, level, count, charge, 0, 200, 1); return r; }
    public static byte[] SkullRequest() => Packet(62, Convert.FromHexString("060780055a0300d60c00"));
    public static byte[] SkullReply(byte level = 70) { var r = Packet(62, Convert.FromHexString("071080055b0300d60c00055d0500d60c00004600000000ff00000000000100")); r[18] = level; return r; }
    public static void H9IIQuery(List<HidReplayStep> s, HidDeviceInfo a, byte level = 60)
    { s.Add(Open(a)); s.Add(Read(64, 1)); s.Add(Write(H9IIRequest())); s.Add(Read(64, 25, H9IIStatus(level))); s.Add(Close()); }
    public static void H9IISilent(List<HidReplayStep> s, HidDeviceInfo a)
    { s.Add(Open(a)); s.Add(Read(64, 1)); s.Add(Write(H9IIRequest())); for (int n = 0; n < 39; n++) s.Add(Read(64, 25)); s.Add(Read(64, 24)); s.Add(Close()); }
    public static void PolyQuery(List<HidReplayStep> s, HidDeviceInfo a, byte level = 7)
    { s.Add(Open(a)); s.Add(Write([6, 1])); s.Add(Write(PolyFrame(address: 0))); s.Add(Read(64, 1000, PolyReply(address: 0))); s.Add(Write(PolyFrame())); s.Add(Read(64, 1000, PolyReply())); s.Add(Write(PolyFrame(2, 10, 26))); s.Add(Read(64, 1000, PolyReply(3, 10, 26, level: level))); s.Add(Close()); }
}
