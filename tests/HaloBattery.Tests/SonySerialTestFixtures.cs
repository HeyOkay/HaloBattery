using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

internal enum SonySerialTestOp { Ports, Open, Dtr, Rts, PurgeInput, PurgeOutput, Write, Waiting, Read, Close, HidEnumerate }
internal sealed record SonySerialTestStep(SonySerialTestOp Operation)
{
    public string Device { get; init; } = "COM7";
    public int Count { get; init; }
    public byte[]? Request { get; init; }
    public byte[] Response { get; init; } = [];
    public SonyInzonePort[] Ports { get; init; } = [];
    public HidDeviceInfo[] Infos { get; init; } = [];
    public Action? After { get; init; }
    public Exception? Failure { get; init; }
}
internal sealed class SonySerialTestRig(IEnumerable<SonySerialTestStep> script) : IHidTransport, ISonyInzoneSerialTransport
{
    private readonly Queue<SonySerialTestStep> steps = new(script); private readonly List<Exception> mismatches = []; private int opened;
    public KeyboardTransactionsClock Clock { get; } = new();
    public bool Available { get; set; } = true;
    private SonySerialTestStep Take(SonySerialTestOp op)
    { try { Assert.NotEmpty(steps); var s = steps.Peek(); Assert.Equal(op,s.Operation); steps.Dequeue(); return s; } catch(Exception e) {mismatches.Add(e);throw;} }
    private static void Finish(SonySerialTestStep s) {s.After?.Invoke();if(s.Failure is not null)throw s.Failure;}
    public IReadOnlyList<SonyInzonePort> Ports() {var s=Take(SonySerialTestOp.Ports);Finish(s);return s.Ports;}
    public ISonyInzoneSerialConnection Open(string device,int baudRate,int readTimeoutMilliseconds,int writeTimeoutMilliseconds)
    {var s=Take(SonySerialTestOp.Open);Assert.Equal(s.Device,device);Assert.Equal(115200,baudRate);Assert.Equal(200,readTimeoutMilliseconds);Assert.Equal(1000,writeTimeoutMilliseconds);if(s.Failure is not null){Finish(s);throw new InvalidOperationException("unreachable");}Assert.Equal(0,opened++);var port=new Port(this);Finish(s);return port;}
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId=0,ushort productId=0) {Assert.Equal(0x054c,vendorId);Assert.Equal(0,productId);var s=Take(SonySerialTestOp.HidEnumerate);Finish(s);return s.Infos;}
    public IHidDevice OpenPath(byte[] path)=>throw new InvalidOperationException("Serialfixture must never openHID.");
    public void Complete(){Assert.Empty(mismatches);Assert.Empty(steps);Assert.Equal(0,opened);}
    private sealed class Port(SonySerialTestRig owner):ISonyInzoneSerialConnection
    {
        public bool Dtr {set{Assert.True(value);var s=owner.Take(SonySerialTestOp.Dtr);Finish(s);}}
        public bool Rts {set{Assert.True(value);var s=owner.Take(SonySerialTestOp.Rts);Finish(s);}}
        public int InWaiting {get{var s=owner.Take(SonySerialTestOp.Waiting);Finish(s);return s.Count;}}
        public void ResetInputBuffer(){var s=owner.Take(SonySerialTestOp.PurgeInput);Finish(s);}
        public void ResetOutputBuffer(){var s=owner.Take(SonySerialTestOp.PurgeOutput);Finish(s);}
        public int Write(ReadOnlySpan<byte> bytes){var s=owner.Take(SonySerialTestOp.Write);Assert.Equal(s.Request,bytes.ToArray());Finish(s);return bytes.Length;}
        public byte[] Read(int count){var s=owner.Take(SonySerialTestOp.Read);Assert.Equal(s.Count,count);if(s.Response.Length==0)owner.Clock.Milliseconds+=200;Finish(s);return s.Response.ToArray();}
        public void Dispose(){var s=owner.Take(SonySerialTestOp.Close);Assert.Equal(1,owner.opened--);Finish(s);}
    }
}
internal static class SonySerialTestWire
{
    public static SonySerialTestStep Ports(params SonyInzonePort[] ports)=>new(SonySerialTestOp.Ports){Ports=ports};
    public static SonySerialTestStep Open(string device="COM7")=>new(SonySerialTestOp.Open){Device=device};
    public static SonySerialTestStep Step(SonySerialTestOp op)=>new(op);
    public static SonySerialTestStep Write(byte[] request)=>new(SonySerialTestOp.Write){Request=request};
    public static SonySerialTestStep Waiting(int count)=>new(SonySerialTestOp.Waiting){Count=count};
    public static SonySerialTestStep Read(int count,byte[]? reply=null)=>new(SonySerialTestOp.Read){Count=count,Response=reply??[]};
    public static SonySerialTestStep Hid(params HidDeviceInfo[] infos)=>new(SonySerialTestOp.HidEnumerate){Infos=infos};
    public static void Begin(List<SonySerialTestStep> s,string device="COM7")
    {s.Add(Open(device));s.Add(Step(SonySerialTestOp.Dtr));s.Add(Step(SonySerialTestOp.Rts));s.Add(Step(SonySerialTestOp.PurgeInput));s.Add(Step(SonySerialTestOp.PurgeOutput));s.Add(Write(AudioDialectTestWire.H9Init1()));s.Add(Write(AudioDialectTestWire.H9Init2()));s.Add(Write(AudioDialectTestWire.H9Query()));}
}
