using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class MouseActivityClock : IClock
{
    public long Milliseconds { get; set; }
    public bool AdvanceDelays { get; set; } = false;
    public Action? OnTimeRead { get; set; }
    public Action? AfterDelay { get; set; }
    public List<double> Delays { get; } = [];
    public double UnixSeconds { get { double result = 1000 + Milliseconds / 1000d; OnTimeRead?.Invoke(); return result; } }
    public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); if (AdvanceDelays) Milliseconds += (long)delay.TotalMilliseconds; AfterDelay?.Invoke(); return ValueTask.CompletedTask; }
}
internal sealed class MouseActivityCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path) { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo d, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(d.Path)] = new(input, output, feature);
}
internal sealed class MouseActivityTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public MouseActivityClock Clock { get; } = new();
    public MouseActivityCaps Caps { get; } = new();
    public bool AdvanceReadTime { get; set; } = false;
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
    private sealed class Device(IHidDevice inner, MouseActivityTransport owner) : IHidDevice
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
internal static class MouseActivityWire
{
    public static HidDeviceInfo Info(int vid,int pid,string path="a",int page=0xffff,int usage=1,int iface=1,string? product=null)=>new(Encoding.UTF8.GetBytes(path),(ushort)vid,(ushort)pid,null,0,null,product,(ushort)page,(ushort)usage,iface);
    public static HidDeviceInfo Nearlink(string path="a",bool cable=false)=>Info(0x373b,cable?0x108b:0x108c,path,cable?0xffb2:0xffb3);
    public static HidDeviceInfo Akko(string path="a",int page=0x8c,int pid=0x1087)=>Info(0x36eb,pid,path,page,1,3,"Akko S9 Ultra_Dongle");
    public static HidDeviceInfo Darmoshark(string path="a",bool cable=false,int iface=3)=>Info(0x1915,cable?0x073c:0x0723,path,0xff0a,1,iface,"1K NRF Receiver");
    // Literal source inputs in test_device_pr279_atk_nearlink.py, test_device_505_akko_s9.py, test_device_430_darmoshark.py.
    public static byte[] NearRequest(int code=1,int report=5){var r=new byte[64];r[0]=(byte)report;r[1]=(byte)(code&255);r[2]=(byte)((code>>8)&255);r[3]=0x1a;return r;}
    public static byte[] NearReply(byte level=91,byte power=0,int report=5,int command=0x1a,int code=1){var r=NearRequest(code,report);r[3]=(byte)command;r[8]=level;r[9]=power;return r;}
    public static byte[] AkkoRequest(int command){var r=new byte[64];r[0]=2;r[1]=(byte)command;r[2]=1;byte[] trailer=command==0x10?[0x4b,0x43]:[0x71,0x12];r[62]=trailer[0];r[63]=trailer[1];return r;}
    public static byte[] AkkoReply(int command,byte value=1,byte flag=0){var r=AkkoRequest(command);r[3]=flag;r[4]=value;int crc=0xffff;foreach(byte valueByte in r[..62]){crc^=valueByte;for(int bit=0;bit<8;bit++)crc=(crc&1)!=0?(crc>>1)^0x8005:crc>>1;}r[62]=(byte)(crc>>8);r[63]=(byte)crc;return r;}
    public static byte[] DarmQuery(bool wireless=true){var r=new byte[64];r[0]=wireless?(byte)0x41:(byte)1;r[2]=0x81;r[3]=1;r[63]=wireless?(byte)0xde:(byte)0x1e;return r;}
    public static byte[] DarmReply(byte level=67,bool v2=false){var r=new byte[64];r[0]=0x41;r[3]=1;if(v2){r[6]=0x15;r[7]=0x19;r[11]=level;}else r[6]=level;return r;}
    public static HidReplayStep Enum(ushort vid,params HidDeviceInfo[] infos)=>new(HidReplayOperation.Enumerate){VendorId=vid,Devices=infos};
    public static HidReplayStep Open(HidDeviceInfo d,string id="a")=>new(HidReplayOperation.OpenPath){DeviceId=id,Request=d.Path};
    public static HidReplayStep Write(byte[] request,int result=64,string id="a")=>new(HidReplayOperation.Write){DeviceId=id,Request=request,Result=result};
    public static HidReplayStep Read(byte[]? reply=null,int timeout=250,string id="a")=>new(HidReplayOperation.Read){DeviceId=id,Length=64,TimeoutMilliseconds=timeout,Response=reply??[]};
    public static HidReplayStep Close(string id="a")=>new(HidReplayOperation.Close){DeviceId=id};
    public static void NearQuery(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,int code=1,int report=5,string id="a"){s.Add(Open(d,id));s.Add(Read(timeout:30,id:id));s.Add(Write(NearRequest(code,report),id:id));s.Add(Read(reply,id:id));s.Add(Close(id));}
    public static void AkkoProbe(List<HidReplayStep> s,HidDeviceInfo d,byte[]? link,byte[]? battery=null,string id="a"){s.Add(Open(d,id));s.Add(Write(AkkoRequest(0x10),id:id));s.Add(Read(link,400,id));if(link is null){s.Add(Write(AkkoRequest(0x10),id:id));s.Add(Read(timeout:400,id:id));}else if(link[4]==1){s.Add(Write(AkkoRequest(0x12),id:id));s.Add(Read(battery,400,id));if(battery is null){s.Add(Write(AkkoRequest(0x12),id:id));s.Add(Read(timeout:400,id:id));}}s.Add(Close(id));}
    public static void DarmRead(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,string id="a"){s.Add(Open(d,id));s.Add(Write(DarmQuery(d.ProductId==0x0723),id:id));if(reply is null){for(int i=0;i<4;i++)s.Add(Read(timeout:500,id:id));}else s.Add(Read(reply,500,id));s.Add(Close(id));}
}
