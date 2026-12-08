using System.Security.Cryptography;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;

namespace HaloBattery.Tests;

internal sealed class ReceiverPushClock : IClock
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
internal sealed class ReceiverPushCaps : IGenericHidReportCaps
{
    public Dictionary<string, HidReportLengths?> Values { get; } = new(StringComparer.Ordinal);
    public List<byte[]> Calls { get; } = [];
    public Action? AfterGet { get; set; }
    public HidReportLengths? Get(byte[] path) { Calls.Add(path.ToArray()); var value = Values.GetValueOrDefault(Convert.ToHexString(path)); AfterGet?.Invoke(); return value; }
    public void Set(HidDeviceInfo d, int input = 0, int output = 0, int feature = 0) => Values[Convert.ToHexString(d.Path)] = new(input, output, feature);
}
internal sealed class ReceiverPushTransport(IEnumerable<HidReplayStep> script) : IHidTransport
{
    private readonly MockHidTransport inner = new(script);
    private readonly List<Exception> mismatches = [];
    public ReceiverPushClock Clock { get; } = new();
    public ReceiverPushCaps Caps { get; } = new();
    public bool AdvanceReadTime { get; set; } = true;
    public Action? AfterOpen { get; set; }
    public Action? AfterRead { get; set; }
    public Action? AfterSend { get; set; }
    public Action? AfterWrite { get; set; }
    public Action? AfterFeature { get; set; }
    public Action? AfterClose { get; set; }
    public Action<ushort>? AfterEnumerate { get; set; }
    private T Checked<T>(Func<T> operation) { try { return operation(); } catch (InvalidOperationException e) { mismatches.Add(e); throw; } }
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
    { var result = Checked(() => inner.Enumerate(vendorId, productId)); AfterEnumerate?.Invoke(vendorId); return result; }
    public IHidDevice OpenPath(byte[] path) { var result = new Device(Checked(() => inner.OpenPath(path)), this); AfterOpen?.Invoke(); return result; }
    public void Complete() { Assert.Empty(mismatches); inner.AssertComplete(); }
    private sealed class Device(IHidDevice inner, ReceiverPushTransport owner) : IHidDevice
    {
        private bool disposed;
        public int Write(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); var result=owner.Checked(() => inner.Write(copy)); owner.AfterWrite?.Invoke(); return result; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { byte[] copy = report.ToArray(); var result = owner.Checked(() => inner.SendFeatureReport(copy)); owner.AfterSend?.Invoke(); return result; }
        public byte[] Read(int length, int timeoutMilliseconds)
        { var r = owner.Checked(() => inner.Read(length, timeoutMilliseconds)); if (owner.AdvanceReadTime) owner.Clock.Milliseconds += timeoutMilliseconds; owner.AfterRead?.Invoke(); return r; }
        public byte[] GetFeatureReport(byte id, int length) { var r = owner.Checked(() => inner.GetFeatureReport(id, length)); owner.AfterFeature?.Invoke(); owner.AfterRead?.Invoke(); return r; }
        public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() { if (disposed) { var e = new InvalidOperationException("Duplicate cleanup."); owner.mismatches.Add(e); throw e; } disposed = true; owner.Checked(() => { inner.Dispose(); return 0; }); owner.AfterClose?.Invoke(); }
    }
}
internal static class ReceiverPushWire
{
    public static HidDeviceInfo Info(int vid,int pid,string path="a",int page=0xffff,int usage=2,int iface=2,string? product=null)=>new(Encoding.UTF8.GetBytes(path),(ushort)vid,(ushort)pid,null,0,null,product,(ushort)page,(ushort)usage,iface);
    public static HidDeviceInfo Ew(string path="a",bool cable=false,string? product="Wireless-Receiver")=>Info(cable?0x088d:0x089d,cable?0x062e:0x062f,path,0xff01,0x10,2,product);
    public static HidDeviceInfo Ydx(string instance="first",int collection=3)=>Info(0x04f3,0x026f,$@"\\?\hid#vid_04f3&pid_026f&mi_01&col0{collection}#8&{instance}&0&000{collection-1}#{{hid}}",0xa,0,1);
    public static HidDeviceInfo Aj(string path="a",bool cable=false,int page=0,int usage=0,int iface=2)=>Info(cable?0x248a:0x249a,cable?0x5d2e:0x5c2f,path,page,usage,iface,"Wireless-Receiver");
    public static HidDeviceInfo Alt(string path="alt",int pid=0x402d,int iface=2)=>Info(0x3151,pid,path,0xffff,2,iface);
    public static byte[] EwRequest(int command=0x30){var r=new byte[33];r[1]=(byte)command;return r;}
    public static byte[] EwInfo(byte level=70,byte charge=0,string id="M156"){var r=new byte[32];new byte[]{0x30,0,1,0x0b}.CopyTo(r,0);Encoding.ASCII.GetBytes(id).AsSpan(0,Math.Min(4,id.Length)).CopyTo(r.AsSpan(4));r[8]=1;r[9]=0x22;r[10]=0x95;r[11]=0xaa;r[12]=charge;r[13]=level;r[14]=1;return r;}
    public static byte[] EwSleep()=>[0x30,2,..new byte[30]];
    public static byte[] YdxStatus(byte level=70,byte charge=0,byte online=1){var r=new byte[32];new byte[]{4,online,0,1,level,charge,0,0,1,0x11}.CopyTo(r,0);return r;}
    public static byte[] InputDescriptor()=>Convert.FromHexString("060A000900A10185047508951F8102C0");
    public static byte[] FeatureDescriptor()=>Convert.FromHexString("060A000900A1017508951F8505B1028506B102C0");
    public static byte[] AjRequest(){var r=new byte[33];r[1]=0x10;return r;}
    public static byte[] AjInfo(byte level=75,byte flag=1){var r=new byte[32];Convert.FromHexString("1000010B4E3632350000110100").CopyTo(r,0);r[13]=level;r[14]=flag;r[31]=(byte)(r[4..31].Sum(b=>b)&255);return r;}
    public static byte[] Announce(byte level=75,byte live=1)=>[0xc0,live,level,..new byte[29]];
    public static byte[] SeriesRequest(int length){var r=new byte[length];r[1]=0xf7;return r;}
    public static byte[] SeriesReply(byte level=70)=>[5,0,0,level,1,0,1,2];
    public static HidReplayStep Enum(ushort vid,params HidDeviceInfo[] infos)=>new(HidReplayOperation.Enumerate){VendorId=vid,Devices=infos};
    public static HidReplayStep Open(HidDeviceInfo d,string id="a")=>new(HidReplayOperation.OpenPath){DeviceId=id,Request=d.Path};
    public static HidReplayStep Write(byte[] request,int? result=null,string id="a")=>new(HidReplayOperation.Write){DeviceId=id,Request=request,Result=result??request.Length};
    public static HidReplayStep Send(byte[] request,int? result=null,string id="a")=>new(HidReplayOperation.SendFeatureReport){DeviceId=id,Request=request,Result=result??request.Length};
    public static HidReplayStep Feature(byte report,int length,byte[]? reply=null,string id="a")=>new(HidReplayOperation.GetFeatureReport){DeviceId=id,ReportId=report,Length=length,Response=reply??[]};
    public static HidReplayStep Read(int length,int timeout,byte[]? reply=null,string id="a")=>new(HidReplayOperation.Read){DeviceId=id,Length=length,TimeoutMilliseconds=timeout,Response=reply??[]};
    public static HidReplayStep Lengths(int input=0,int output=0,int feature=0,string id="a")=>new(HidReplayOperation.GetReportLengths){DeviceId=id,ReportLengths=new(input,output,feature)};
    public static HidReplayStep Descriptor(byte[] descriptor,string id="a")=>new(HidReplayOperation.GetReportDescriptor){DeviceId=id,Length=4096,Response=descriptor};
    public static HidReplayStep Nonblock(bool value,string id="a")=>new(HidReplayOperation.SetNonBlocking){DeviceId=id,NonBlocking=value};
    public static HidReplayStep Close(string id="a")=>new(HidReplayOperation.Close){DeviceId=id};
    public static void EwRead(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,string id="a"){s.Add(Open(d,id));s.Add(Nonblock(true,id));if(reply is null){for(int i=0;i<3;i++){s.Add(Write(EwRequest(),id:id));s.Add(Read(33,120,EwSleep(),id));}}else{s.Add(Write(EwRequest(),id:id));s.Add(Read(33,120,reply,id));}s.Add(Close(id));}
    public static void AjAsk(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,string id="a"){s.Add(Open(d,id));s.Add(Write(AjRequest(),id:id));if(reply is null){for(int i=0;i<5;i++)s.Add(Read(33,250,id:id));}else s.Add(Read(33,250,reply,id));s.Add(Close(id));}
    public static void SeriesAsk(List<HidReplayStep> s,HidDeviceInfo d,byte[]? reply,string id="a"){s.Add(Open(d,id));foreach(int length in new[]{33,65,67}){s.Add(Send(SeriesRequest(length),id:id));foreach(int readLength in new[]{length,65,33}){s.Add(Feature(5,readLength,reply,id));if(reply is not null){s.Add(Close(id));return;}}}s.Add(Close(id));}
    public static void YdxSetup(List<HidReplayStep> s,HidDeviceInfo input,HidDeviceInfo feature,string prefix=""){s.Add(Open(input,prefix+"i"));s.Add(Lengths(input:32,id:prefix+"i"));s.Add(Open(feature,prefix+"f"));s.Add(Lengths(feature:32,id:prefix+"f"));s.Add(Nonblock(true,prefix+"i"));s.Add(Read(32,0,id:prefix+"i"));s.Add(Nonblock(false,prefix+"i"));s.Add(Feature(5,32,new byte[32],prefix+"f"));}
    public static void YdxClose(List<HidReplayStep> s,string prefix=""){s.Add(Close(prefix+"i"));s.Add(Close(prefix+"f"));}
}