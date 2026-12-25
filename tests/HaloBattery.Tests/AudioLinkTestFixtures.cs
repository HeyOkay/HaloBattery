using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

internal sealed class AudezeTestTransport(IEnumerable<TurtleBeachTestStep> script) : IHidTransport, ITurtleBeachSessionFactory
{
    private readonly Queue<TurtleBeachTestStep> steps = new(script); private readonly HashSet<string> opened = []; private readonly List<Exception> mismatches = [];
    public KeyboardTransactionsClock Clock { get; } = new();
    private TurtleBeachTestStep Take(TurtleBeachTestOperation op, string? id = null, byte[]? request = null)
    {
        try { Assert.NotEmpty(steps); var s = steps.Peek(); Assert.Equal(op, s.Operation); if (id is not null) Assert.Equal(id, s.Id); if (request is not null) Assert.Equal(s.Request, request); steps.Dequeue(); return s; }
        catch (Exception e) { mismatches.Add(e); throw; }
    }
    private static void Finish(TurtleBeachTestStep s) { s.After?.Invoke(); if (s.Failure is not null) throw s.Failure; }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Assert.Equal(0x3329, vendorId); Assert.Equal(0, productId); var s = Take(TurtleBeachTestOperation.Enumerate); Finish(s); return s.Infos; }
    public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("Audeze uses actual control GET_INPUT, no interrupt/feature surrogate.");
    public ITurtleBeachSession Open(byte[] path) { var s = Take(TurtleBeachTestOperation.Open, request: path); if (s.Failure is not null) { Finish(s); throw new InvalidOperationException("unreachable"); } Assert.True(opened.Add(s.Id)); var result = new Session(this, s.Id); Finish(s); return result; }
    public void Complete() { Assert.Empty(mismatches); Assert.Empty(steps); Assert.Empty(opened); }
    private sealed class Session(AudezeTestTransport owner, string id) : ITurtleBeachSession
    {
        public int Write(ReadOnlySpan<byte> report) { var s = owner.Take(TurtleBeachTestOperation.Write, id, report.ToArray()); Finish(s); return s.Result; }
        public byte[] GetInputReport(byte rid, int length) { Assert.Equal(7, rid); Assert.Equal(62, length); var s = owner.Take(TurtleBeachTestOperation.GetInput, id); Finish(s); return s.Response.ToArray(); }
        public void Dispose() { var s = owner.Take(TurtleBeachTestOperation.Close, id); Assert.True(owner.opened.Remove(id)); Finish(s); }
    }
}
internal static class AudioLinkTestWire
{
    public static HidDeviceInfo Audeze(string path = "a", int pid = 0x4b19, string product = "Audeze Maxwell HID") => Info(0x3329, pid, path, 0xff13, 1, product: product) with { SerialNumber = "SN" };
    public static HidDeviceInfo Fractal(string path = "a", bool cable = false) => Info(0x36bc, cable ? 0x2001 : 1, path, 0xff00, 1);
    public static HidDeviceInfo Jabra(string path = "a", int pid = 0x24c7) => Info(0x0b0e, pid, path, 0xff00, 1);
    public static HidDeviceInfo Jbl(string path = "a") => Info(0x0ecb, 0x2088, path, 0xff13, 1, 5);
    public static byte[] AudezeBatteryPacket() => Packet(62, 6, 7, 0x80, 5, 0x5a, 3, 0, 0xd6, 0x0c);
    // A real-shaped 5D battery result: `07 <len 9> 80 05 5D 05 00 D6 0C 00 00 <percent>`.
    public static byte[] AudezeBattery(byte level = 80) => Packet(62, 7, 9, 0x80, 5, 0x5d, 5, 0, 0xd6, 0x0c, 0, 0, level);
    public static byte[][] AudezeFullPackets() => new byte[][]
    {
        [6,8,128,5,90,4,0,1,9,32],[6,8,128,5,90,4,0,1,9,37],[6,7,128,5,90,3,0,7,28],[6,8,128,5,90,4,0,1,9,40],
        [6,8,128,5,90,4,0,131,44,1],[6,8,128,5,90,4,0,131,44,7],[6,7,0,5,90,3,0,7,28],[6,8,128,5,90,4,0,1,9,45],
        [6,8,128,5,90,4,0,1,9,44],[6,8,128,5,90,4,0,1,9],[6,8,128,5,90,4,0,131,44,11],[6,8,128,5,90,4,0,1,9,36],
        [6,8,128,5,90,4,0,1,9,47],[6,7,128,5,90,3,0,214,12],[6,8,128,5,90,4,0,1,9,34],[6,8,128,5,90,4,0,1,9],
        [6,8,128,5,90,4,0,131,44,11],[6,8,128,5,90,4,0,1,9,36],[6,8,128,5,90,4,0,1,9,44],[6,8,128,5,90,4,0,131,44,7]
    }.Select(prefix => Packet(62, prefix)).ToArray();
    public static byte[] FractalRequest(byte type, int length = 64) => Packet(length, 2, type, 0x21);
    public static byte[] FractalReply(byte type = 0xf1, byte level = 67, byte charging = 0, byte linked = 1) { var r = Packet(35, 2, type, 0x21); r[4] = linked; r[15] = level; r[23] = charging; return r; }
    public static byte[] JabraRequest(byte seq, byte cls = 0x12, byte op = 2) => Packet(64, 5, 4, 0, seq, 0x46, cls, op);
    public static byte[] JabraBattery(byte seq = 0x20, byte level = 21, byte flags = 4) => Packet(64, 5, 0, 4, seq, 0xca, 0x12, 2, flags, level, 0x0e, 0x8f);
    public static byte[] JabraNak(byte seq = 0x20) => [5, 0, 4, seq, 0xc0, 0xfe];
    public static byte[] JabraName(byte seq = 0x21, string text = "Jabra Evolve2 65") { var raw = System.Text.Encoding.UTF8.GetBytes(text); return Packet(64, [5, 0, 4, seq, (byte)(0xc0 | (7 + raw.Length)), 2, 0, (byte)raw.Length, .. raw]); }
    public static void AudezeShort(List<TurtleBeachTestStep> s, HidDeviceInfo a, byte level = 80)
    { s.Add(TurtleBeachTestWire.Open(a)); s.Add(TurtleBeachTestWire.Write(AudezeBatteryPacket())); s.Add(TurtleBeachTestWire.Input(AudezeBattery(level))); s.Add(TurtleBeachTestWire.Input()); s.Add(TurtleBeachTestWire.Input()); s.Add(TurtleBeachTestWire.Close()); }
    public static void AudezeEcho(List<TurtleBeachTestStep> s, HidDeviceInfo a, bool shortFirst)
    {
        s.Add(TurtleBeachTestWire.Open(a)); if (shortFirst) { s.Add(TurtleBeachTestWire.Write(AudezeBatteryPacket())); s.Add(TurtleBeachTestWire.Input(Packet(62, 7, 0, 0x80))); s.Add(TurtleBeachTestWire.Input()); s.Add(TurtleBeachTestWire.Input()); }
        foreach (var request in AudezeFullPackets()) { s.Add(TurtleBeachTestWire.Write(request)); s.Add(TurtleBeachTestWire.Input(Packet(62, 7, 0, request[2]))); } s.Add(TurtleBeachTestWire.Input()); s.Add(TurtleBeachTestWire.Input()); s.Add(TurtleBeachTestWire.Close());
    }
}
