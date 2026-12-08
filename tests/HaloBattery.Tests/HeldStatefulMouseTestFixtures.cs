using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class HeldStatefulMouseClock : IClock
{
    public long Milliseconds { get; set; }
    public int TimeProbeStepMilliseconds { get; set; }
    public bool AdvanceDelays { get; set; } = false;
    public Action? OnTimeRead { get; set; }
    public Action? AfterDelay { get; set; }
    public List<double> Delays { get; } = [];
    public double UnixSeconds { get { double result = 1000 + Milliseconds / 1000d; Milliseconds += TimeProbeStepMilliseconds; OnTimeRead?.Invoke(); return result; } }
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); if (AdvanceDelays) Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class HeldStatefulMouseCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path) { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo d, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(d.Path)] = new(input, output, feature);
}
internal sealed class HeldStatefulMouseTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public HeldStatefulMouseClock Clock { get; } = new();
    public HeldStatefulMouseCaps Caps { get; } = new();
    public bool AdvanceReadTime { get; set; } = true;
    public Action? AfterOpen { get; set; }
    public Action? AfterRead { get; set; }
    public Action? AfterSend { get; set; }
    public Action? AfterWrite { get; set; }
    public Action? AfterClose { get; set; }
    public Action<ushort>? AfterEnumerate { get; set; }
    private T Checked<T>(Func<T> operation) { try { return operation(); } catch (InvalidOperationException e) { mismatches.Add(e); throw; } }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var result = Checked(() => inner.Enumerate(vendorId, productId)); AfterEnumerate?.Invoke(vendorId); return result; }
    public IHidDevice OpenPath(byte[] path) { var result = new Device(Checked(() => inner.OpenPath(path)), this); AfterOpen?.Invoke(); return result; }
    public void Complete() { Assert.Empty(mismatches); inner.AssertComplete(); }
    private sealed class Device(IHidDevice inner, HeldStatefulMouseTransport owner) : IHidDevice
    {
        private bool disposed;
        public int Write(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); var result=owner.Checked(() => inner.Write(copy)); owner.AfterWrite?.Invoke(); return result; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); var result = owner.Checked(() => inner.SendFeatureReport(copy)); owner.AfterSend?.Invoke(); return result; }
        public byte[] Read(int length, int timeoutMilliseconds)
        { var r = owner.Checked(() => inner.Read(length, timeoutMilliseconds)); if (owner.AdvanceReadTime) owner.Clock.Milliseconds += timeoutMilliseconds; owner.AfterRead?.Invoke(); return r; }
        public byte[] GetFeatureReport(byte id, int length) { var r = owner.Checked(() => inner.GetFeatureReport(id, length)); owner.AfterRead?.Invoke(); return r; }
        public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() { if (disposed) { var e = new InvalidOperationException("Duplicate cleanup."); owner.mismatches.Add(e); throw e; } disposed = true; owner.Checked(() => { inner.Dispose(); return 0; }); owner.AfterClose?.Invoke(); }
    }
}
internal static class HeldStatefulMouseWire
{
    public static HidDeviceInfo Info(int vid,int pid,string path="a",int page=0xffff,int usage=2,int iface=1)=>new(Encoding.UTF8.GetBytes(path),(ushort)vid,(ushort)pid,null,0,null,null,(ushort)page,(ushort)usage,iface);
    public static HidDeviceInfo FourK(string path="receiver",int pid=0x1970)=>Info(0x3367,pid,path,0xff01,2);
    public static HidDeviceInfo We(string path="receiver&col04",bool reply=false)=>Info(0x3367,0x1961,path,reply?0xff01:0xff02,reply?0:2);
    public static HidDeviceInfo Ulx(string path="vendor",int pid=0x0100,int usage=1)=>Info(0x361d,pid,path,0xff00,usage);
    public static byte[] A1Request(int command){var r=new byte[64];r[0]=0xa1;r[1]=(byte)command;return r;}
    public static byte[] A1Reply(byte level=75,byte status=1,int length=63){var r=new byte[length];if(length>0)r[0]=0xa1;if(length>1)r[1]=status;if(length>16)r[16]=level;return r;}
    public static byte[] A1Identity(int pid=0x1968){var r=A1Reply();r[16]=0x67;r[17]=0x33;r[18]=(byte)(pid&255);r[19]=(byte)(pid>>8);r[22]=1;r[23]=pid==0x1982?(byte)7:(byte)0x10;return r;}
    public static byte[] WeRequest(int command){var r=new byte[17];r[0]=8;r[1]=(byte)command;r[16]=(byte)((0x55-8-command)&255);return r;}
    public static byte[] WeReply(int command,params byte[] payload){var r=new byte[17];r[0]=9;r[1]=(byte)command;r[5]=(byte)payload.Length;payload.CopyTo(r,6);return WeChecksum(r);}
    public static byte[] WeChecksum(byte[] r){r[16]=(byte)((0x55-r[..16].Sum(b=>b))&255);return r;}
    public static byte[] UlxRequest(int command,byte[]? payload=null){payload??=[];var r=new byte[Math.Max(64,4+payload.Length)];r[0]=4;r[1]=(byte)(2+payload.Length);r[2]=(byte)(0x80|command);r[3]=(byte)payload.Length;payload.CopyTo(r,4);return r;}
    public static byte[] UlxFrame(int command,params byte[] payload)=>[5,(byte)(2+payload.Length),(byte)command,(byte)payload.Length,..payload,..new byte[8]];
    public static HidReplayStep Enum(ushort vid,params HidDeviceInfo[] infos)=>new(HidReplayOperation.Enumerate){VendorId=vid,Devices=infos};
    public static HidReplayStep Open(HidDeviceInfo d,string id="a")=>new(HidReplayOperation.OpenPath){DeviceId=id,Request=d.Path};
    public static HidReplayStep Write(byte[] request,int? result=null,string id="a")=>new(HidReplayOperation.Write){DeviceId=id,Request=request,Result=result??request.Length};
    public static HidReplayStep Send(byte[] request,int? result=null,string id="a")=>new(HidReplayOperation.SendFeatureReport){DeviceId=id,Request=request,Result=result??request.Length};
    public static HidReplayStep Feature(byte[]? reply=null,string id="a")=>new(HidReplayOperation.GetFeatureReport){DeviceId=id,ReportId=0xa1,Length=64,Response=reply??[]};
    public static HidReplayStep Read(byte[]? reply=null,int timeout=50,string id="a")=>new(HidReplayOperation.Read){DeviceId=id,Length=64,TimeoutMilliseconds=timeout,Response=reply??[]};
    public static HidReplayStep Close(string id="a")=>new(HidReplayOperation.Close){DeviceId=id};
    public static void FourKProbe(List<HidReplayStep> s,HidDeviceInfo d,byte[]? identity=null,byte[]? battery=null){s.Add(Enum(0x3367,d));s.Add(Open(d));s.Add(Send(A1Request(14)));s.Add(Feature(identity??A1Identity()));s.Add(Send(A1Request(180)));s.Add(Feature(battery??A1Reply()));s.Add(Close());}
    public static void WeQuery(List<HidReplayStep> s,int command,byte[]? reply=null,int count=17){s.Add(Send(WeRequest(command),count,"c"));if(count==17)s.Add(Read(reply,400,"r"));}
    public static void UlxAsk(List<HidReplayStep> s,int command,byte[]? payload,string id="a"){s.Add(Write(UlxRequest(command),id:id));if(payload is null){for(int i=0;i<10;i++)s.Add(Read(id:id));}else s.Add(Read(UlxFrame(command,payload),id:id));}
    public static void UlxRead(List<HidReplayStep> s,HidDeviceInfo d,byte level=80,byte charging=0,string id="a"){s.Add(Open(d,id));UlxAsk(s,36,[1],id);UlxAsk(s,38,[level,0,0x10],id);UlxAsk(s,37,[charging],id);s.Add(Close(id));}
}