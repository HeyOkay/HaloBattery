using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class VendorMouseQueryClock : IClock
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
internal sealed class VendorMouseQueryCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path) { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo d, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(d.Path)] = new(input, output, feature);
}
internal sealed class VendorMouseQueryTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public VendorMouseQueryClock Clock { get; } = new();
    public VendorMouseQueryCaps Caps { get; } = new();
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
    private sealed class Device(IHidDevice inner, VendorMouseQueryTransport owner) : IHidDevice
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
internal static class VendorMouseQueryWire
{
    public static HidDeviceInfo Info(int vid,int pid,string path="a",int page=0xffff,int usage=1,int iface=1,string? product=null)=>new(Encoding.UTF8.GetBytes(path),(ushort)vid,(ushort)pid,null,0,null,product,(ushort)page,(ushort)usage,iface);
    public static HidDeviceInfo Wraith(string path="a",bool cable=false)=>Info(0x093a,cable?0x622c:0x522c,path,0xff05);
    public static HidDeviceInfo Cw(string path="a",bool cable=false,int page=0xff00)=>Info(0x04a5,cable?0x8005:0x8006,path,page);
    public static HidDeviceInfo Dw(string path="c",bool reply=false,int pid=0x800a)=>Info(0x04a5,pid,path,reply?0xff04:0xff03);
    public static HidDeviceInfo Msi(int pid=0x1fc6,string path="a",int page=0xff,int usage=1,int iface=1)=>Info(0x0db0,pid,path,page,usage,iface,"MSI");
    public static HidDeviceInfo Moon(string path="dongle&col01",int iface=3)=>Info(0x35d8,0x0133,path,0xc,1,iface,"MOONDROP GM01 Pro");
    public static byte[] Packet(int length,params byte[] prefix){var r=new byte[length];prefix.CopyTo(r,0);return r;}
    public static byte[] CwRequest()=>Packet(65,0,0xa5,3);
    public static byte[] CwReply(int mv=3900,byte level=50)=>[(byte)(mv&255),(byte)(mv>>8),level];
    public static byte[] DwRequest()=>Packet(16,8,0xb4,0x15);
    public static byte[] DwReply(int mv=3900)=>[9,(byte)((mv/10)>>8),(byte)((mv/10)&255),0,0xc8];
    public static byte[] MsiRequest(int length=65)=>Packet(length,0,0x0f,0x20);
    public static byte[] ProRequest()=>Packet(65,0,0x0d,0xb0,1,0,0,0,5);
    public static byte[] MsiReply(byte level=86,bool charge=false){var r=Packet(32,0x0f,0x20);r[14]=(byte)(level|(charge?0x80:0));return r;}
    public static byte[] ProReply(byte level=86,byte power=2){var r=new byte[65];r[7]=5;r[9]=level;r[10]=power;return r;}
    public static byte[] MoonRequest(int command=0x27,int length=64)=>Packet(Math.Max(4,length),0x4b,0x80,(byte)command,0);
    public static byte[] MoonBattery(byte level=50,byte linked=1){var r=Packet(36,0x4b,0x80,0x27,6);r[8]=linked;r[9]=level;return r;}
    public static byte[] MoonLink(byte linked=1)=>Packet(36,0x4b,0x80,0x31,1,linked);
    public static HidReplayStep Enum(ushort vid,params HidDeviceInfo[] infos)=>new(HidReplayOperation.Enumerate){VendorId=vid,Devices=infos};
    public static HidReplayStep Open(HidDeviceInfo d,string id="a")=>new(HidReplayOperation.OpenPath){DeviceId=id,Request=d.Path};
    public static HidReplayStep Write(byte[] request,int? result=null,string id="a")=>new(HidReplayOperation.Write){DeviceId=id,Request=request,Result=result??request.Length};
    public static HidReplayStep Send(byte[] request,int? result=null,string id="a")=>new(HidReplayOperation.SendFeatureReport){DeviceId=id,Request=request,Result=result??request.Length};
    public static HidReplayStep Feature(byte[]? reply=null,int length=9,byte report=9,string id="a")=>new(HidReplayOperation.GetFeatureReport){DeviceId=id,ReportId=report,Length=length,Response=reply??[]};
    public static HidReplayStep Read(byte[]? reply=null,int length=64,int timeout=250,string id="a")=>new(HidReplayOperation.Read){DeviceId=id,Length=length,TimeoutMilliseconds=timeout,Response=reply??[]};
    public static HidReplayStep Close(string id="a")=>new(HidReplayOperation.Close){DeviceId=id};
    public static void CwRead(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,string id="a"){s.Add(Open(d,id));s.Add(Write(CwRequest(),id:id));s.Add(Read(reply,id:id));s.Add(Close(id));}
    public static void DwRead(List<HidReplayStep> s,HidDeviceInfo c,HidDeviceInfo r,byte[]? reply){s.Add(Open(r,"r"));s.Add(Open(c,"c"));s.Add(Write(DwRequest(),id:"c"));s.Add(Read(reply,16,id:"r"));s.Add(Close("r"));s.Add(Close("c"));}
    public static void ProQuery(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,string id="a"){s.Add(Open(d,id));s.Add(Write(ProRequest(),id:id));if(reply is null){for(int i=0;i<4;i++)s.Add(Read(length:65,id:id));}else s.Add(Read(reply,65,id:id));s.Add(Close(id));}
    public static void MoonRead(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,int length=64,string id="a"){s.Add(Open(d,id));s.Add(Write(MoonRequest(length:length),id:id));s.Add(Read(reply,id:id));s.Add(Close(id));}
}