using System.Text;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

// Literal captures and mapped passive fake inputs are independent of provider builders.
internal static class ControllerStreamWire
{
    public static HidDeviceInfo Shield(string path="usb-a",string? serial=null)=>new(Encoding.UTF8.GetBytes(path),0x0955,0x7214,serial,0,null,null,1,5,0);
    public static byte[] ShieldRequest(byte cmd){var r=new byte[33];r[0]=4;r[1]=cmd;return r;}
    public static byte[] ShieldBattery(byte level=73,int length=65){var r=new byte[length];r[0]=3;r[1]=7;if(length>14)r[14]=level;return r;}
    public static byte[] ShieldCharger(byte connected=1,byte type=2,byte state=2,int length=65){var r=new byte[length];r[0]=3;r[1]=58;r[3]=connected;r[4]=type;r[5]=state;return r;}
    public static byte[] ShieldBoard(string serial="controller0001",int length=65){var r=new byte[length];r[0]=3;r[1]=16;Encoding.ASCII.GetBytes(serial).AsSpan(0,Math.Min(14,serial.Length)).CopyTo(r.AsSpan(5));return r;}
    public static HidDeviceInfo Steam(string instance="puck",ushort pid=0x1304,int iface=2,ushort page=0xff00,ushort usage=1)=>new(Encoding.UTF8.GetBytes($@"\\?\hid#vid_28de&pid_{pid:x4}&mi_{iface:x2}#{instance}&0000#{{4d1e55b2-f16f-11cf-88cb-001111000030}}"),0x28de,pid,"duplicate-placeholder",0,null,null,page,usage,iface);
    public static byte[] SteamBattery(byte charge=1,byte level=95,int length=15){var r=new byte[length];if(length>0)r[0]=0x43;if(length>1)r[1]=charge;if(length>2)r[2]=level;return r;}
    public static byte[] DjiStatus()=>Convert.FromHexString("557604a65a020000005b03036600030000000020002100000000000000000000000000000000000000000000030000001e00000002010000001a982404010078000000000000000000000000000000000000000002020000001a9824044100780000000000000000000000000000000000000000c3f2");
    public static byte[] DjiTx2Off()=>Convert.FromHexString("555604675a020000005b03034600030000000020003100000000000000000000000000000000000000000000010000001e00000002010000001a9824040100780000000000000000000000000000000000000000755c");
    public static byte[] DjiIdentity()=>Convert.FromHexString("55b604125a020000005b0303a60001000000001200110302385043545036463031354d37415504000000000664636165396606000000000c444a49204d6963204d696e690101000000120011030242334d5450364a3031343838395804010000000630393935393906010000000e444a49204d6963204d696e6920320102000000120011030242334d5450364a3031345237584804020000000666653037333906020000000e444a49204d6963204d696e69203267d9");
}
internal sealed class SteamUnitSlot(params byte[][] frames)
{
    public Queue<byte[]> Frames {get;}=new(frames);
    public byte[]? Endless {get;set;}
    public Exception? OpenFailure {get;set;}
    public Exception? NonblockingFailure {get;set;}
    public Exception? ReadFailure {get;set;}
    public Exception? CloseFailure {get;set;}
    public int OpenDelayMs {get;set;}
    public int FrameDelayMs {get;set;}=4;
    public Action? AfterRead {get;set;}
    public Action? AfterClose {get;set;}
    public int Opens,Closes,Reads,NonblockingCalls;
}
internal sealed class SteamUnitBus:IHidTransport
{
    public HidDeviceInfo[] Infos {get;set;}=[];
    public Dictionary<string,SteamUnitSlot> Slots {get;}=new(StringComparer.Ordinal);
    public KeyboardTransactionsClock Clock {get;}=new();
    public List<(string Path,long Time)> ReadOrder {get;}=[];
    public int Enumerations,Writes;
    public SteamUnitSlot Add(HidDeviceInfo info,params byte[][] frames){var s=new SteamUnitSlot(frames);Slots.Add(Convert.ToHexString(info.Path),s);return s;}
    public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId=0,ushort productId=0){Assert.Equal(0x28de,vendorId);Assert.Equal(0,productId);Enumerations++;return Infos;}
    public IHidDevice OpenPath(byte[] path){var key=Convert.ToHexString(path);Assert.True(Slots.TryGetValue(key,out var s),"Unexpected passive path opened");Clock.Milliseconds+=s!.OpenDelayMs;s.Opens++;if(s.OpenFailure is not null)throw s.OpenFailure;return new Device(this,key,s);}
    public void Complete(){Assert.Equal(0,Writes);Assert.All(Slots.Values,s=>Assert.Equal(s.Opens-(s.OpenFailure is null?0:1),s.Closes));}
    private sealed class Device(SteamUnitBus bus,string key,SteamUnitSlot slot):IHidDevice
    {
        private bool disposed;
        public void SetNonBlocking(bool value){Assert.True(value);slot.NonblockingCalls++;if(slot.NonblockingFailure is not null)throw slot.NonblockingFailure;}
        public byte[] Read(int length,int timeoutMilliseconds){Assert.Equal(64,length);Assert.Equal(0,timeoutMilliseconds);slot.Reads++;bus.ReadOrder.Add((key,bus.Clock.Milliseconds));if(slot.ReadFailure is not null)throw slot.ReadFailure;var r=slot.Frames.Count>0?slot.Frames.Dequeue():slot.Endless??[];if(r.Length>0)bus.Clock.Milliseconds+=slot.FrameDelayMs;slot.AfterRead?.Invoke();return r.ToArray();}
        public void Dispose(){Assert.False(disposed);disposed=true;slot.Closes++;slot.AfterClose?.Invoke();if(slot.CloseFailure is not null)throw slot.CloseFailure;}
        public int Write(ReadOnlySpan<byte> report){bus.Writes++;throw new InvalidOperationException("Steam must never write.");}
        public int SendFeatureReport(ReadOnlySpan<byte> report)=>throw new InvalidOperationException("Steam must never send features.");
        public byte[] GetFeatureReport(byte id,int length)=>throw new InvalidOperationException("Steam must never query features.");
        public byte[]? GetReportDescriptor(int maximumLength=4096)=>throw new InvalidOperationException("No descriptor query.");
        public HidReportLengths? GetReportLengths()=>throw new InvalidOperationException("No report metadata query.");
    }
}
