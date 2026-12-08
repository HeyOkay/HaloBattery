using System.Runtime.InteropServices;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class TransportTests
{
    private sealed class FakeHidApi : IHidApi
    {
        public bool IncludesBusType { get; set; }
        public byte[]? Opened, Written, Feature;
        public byte RequestedId;
        public int Timeout, Closed, Freed;
        public nint Head;
        public int Count = 0;
        public byte[] Reply = [];
        public int? DescriptorCount;
        public Action? OnFree;
        public Action? OnRead;
        public nint Enumerate(ushort vid, ushort pid) => Head;
        public void FreeEnumeration(nint head)
        {
            Freed++;
            OnFree?.Invoke();
        }

        public nint OpenPath(byte[] bytes)
        {
            Opened = bytes.ToArray();
            return 1;
        }

        public void Close(nint handle) => Closed++;
        public int Write(nint h, byte[] report)
        {
            Written = report.ToArray();
            return Count;
        }

        public int SendFeatureReport(nint h, byte[] report)
        {
            Feature = report.ToArray();
            return Count;
        }

        public int GetFeatureReport(nint h, byte[] buffer)
        {
            RequestedId = buffer[0];
            Reply.AsSpan(0, Math.Min(Reply.Length, buffer.Length)).CopyTo(buffer);
            return Count;
        }

        public int ReadTimeout(nint h, byte[] buffer, int ms)
        {
            OnRead?.Invoke();
            Timeout = ms;
            Reply.AsSpan(0, Math.Min(Reply.Length, buffer.Length)).CopyTo(buffer);
            return Count;
        }

        public int SetNonBlocking(nint h, int value) => Count;
        public int? GetReportDescriptor(nint h, byte[] buffer)
        {
            Reply.AsSpan(0, Math.Min(Reply.Length, buffer.Length)).CopyTo(buffer);
            return DescriptorCount;
        }

        public string Error(nint h) => "fake native error";
    }

    [Fact]
    public void EnumerationCopiesPathsAndStringsBeforeFree()
    {
        var api = new FakeHidApi();
        nint path = Marshal.AllocHGlobal(4), name = Marshal.StringToHGlobalUni("Mouse"), node = Marshal.AllocHGlobal(Marshal.SizeOf<HidDeviceInfoNative>());
        Marshal.Copy(new byte[] { 0x80, 0xFE, 65, 0 }, 0, path, 4);
        Marshal.StructureToPtr(new HidDeviceInfoNative { Path = path, Product = name, VendorId = 0x1234, ProductId = 7, UsagePage = 0xFF00, InterfaceNumber = 2 }, node, false);
        api.Head = node;
        api.OnFree = () =>
        {
            Marshal.FreeHGlobal(path);
            Marshal.FreeHGlobal(name);
            Marshal.FreeHGlobal(node);
        };
        var result = Assert.Single(new HidApiNative(api).Enumerate());
        Assert.Equal(new byte[] { 0x80, 0xFE, 65 }, result.Path);
        Assert.Equal("Mouse", result.Product);
        Assert.Equal(0x1234, result.VendorId);
        Assert.Equal(1, api.Freed);
        Assert.False(result.BusTypePresent); // Old/fake prefixes never expose an unallocated tail.
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void EnumerationReadsBusTailOnlyForACapableBackend(int busType)
    {
        var api = new FakeHidApi { IncludesBusType = true };
        int offset = Marshal.OffsetOf<HidDeviceInfoNative>(nameof(HidDeviceInfoNative.Next)).ToInt32() + IntPtr.Size;
        nint path = Marshal.AllocHGlobal(2), node = Marshal.AllocHGlobal(offset + sizeof(int));
        Marshal.WriteByte(path, 0, 65); Marshal.WriteByte(path, 1, 0);
        Marshal.StructureToPtr(new HidDeviceInfoNative { Path = path }, node, false);
        Marshal.WriteInt32(node, offset, busType);
        api.Head = node;
        api.OnFree = () => { Marshal.FreeHGlobal(path); Marshal.FreeHGlobal(node); };
        var info = Assert.Single(new HidApiNative(api).Enumerate());
        Assert.True(info.BusTypePresent);
        Assert.Equal(busType, info.BusType);
        Assert.Equal(1, api.Freed);
    }

    [Fact]
    public void BrokenEnumerationStillFreesHead()
    {
        var api = new FakeHidApi();
        nint node = Marshal.AllocHGlobal(Marshal.SizeOf<HidDeviceInfoNative>());
        Marshal.StructureToPtr(new HidDeviceInfoNative { Path = 0 }, node, false);
        api.Head = node;
        api.OnFree = () => Marshal.FreeHGlobal(node);
        Assert.Throws<IOException>(() => new HidApiNative(api).Enumerate());
        Assert.Equal(1, api.Freed);
    }

    [Fact]
    public void EmptyEnumerationNeedsNoFree() => Assert.Empty(new HidApiNative(new FakeHidApi()).Enumerate());

    [Fact]
    public void ExactReportZeroAndShortNativeCountsArePreserved()
    {
        var api = new FakeHidApi
        {
            Count = 2
        };
        using var device = new HidApiNative(api).OpenPath([65, 0xFE]);
        Assert.Equal(new byte[] { 65, 0xFE, 0 }, api.Opened);
        Assert.Equal(2, device.Write([0, 0xAA, 0x10]));
        Assert.Equal(new byte[] { 0, 0xAA, 0x10 }, api.Written);
        Assert.Equal(2, device.SendFeatureReport([0, 0xF7, 0]));
        Assert.Equal(new byte[] { 0, 0xF7, 0 }, api.Feature);
    }

    [Fact]
    public void FeatureReadPreservesRequestedIdAndActualLength()
    {
        var api = new FakeHidApi
        {
            Count = 3,
            Reply = [5, 0, 75]
        };
        using var device = new HidApiNative(api).OpenPath([65]);
        Assert.Equal(new byte[] { 5, 0, 75 }, device.GetFeatureReport(5, 65));
        Assert.Equal(5, api.RequestedId);
    }

    [Fact]
    public void TimeoutErrorAndDataAreDifferent()
    {
        var api = new FakeHidApi();
        using var device = new HidApiNative(api).OpenPath([65]);
        Assert.Empty(device.Read(64, 15));
        Assert.Equal(15, api.Timeout);
        api.Count = -1;
        Assert.Contains("fake", Assert.Throws<IOException>(() => device.Read(64, 15)).Message);
        api.Count = 2;
        api.Reply = [0, 7];
        Assert.Equal(new byte[] { 0, 7 }, device.Read(64, 0));
    }

    [Fact]
    public void NativeErrorsAreNotSuccessfulWrites()
    {
        var api = new FakeHidApi
        {
            Count = -1
        };
        using var device = new HidApiNative(api).OpenPath([65]);
        Assert.Throws<IOException>(() => device.Write([0, 1]));
        Assert.Throws<IOException>(() => device.SendFeatureReport([0, 1]));
        Assert.Throws<IOException>(() => device.GetFeatureReport(0, 64));
    }

    [Fact]
    public void InvalidPathsAndTimeoutsNeverEnterNative()
    {
        var api = new FakeHidApi();
        var transport = new HidApiNative(api);
        Assert.Throws<ArgumentException>(() => transport.OpenPath([]));
        Assert.Throws<ArgumentException>(() => transport.OpenPath([65, 0, 66]));
        Assert.Null(api.Opened);
        using var device = transport.OpenPath([65]);
        Assert.Throws<ArgumentOutOfRangeException>(() => device.Read(64, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.GetFeatureReport(0, 0));
    }

    [Fact]
    public void ImpossibleReadCountsAreRefused()
    {
        var api = new FakeHidApi
        {
            Count = 65
        };
        using var device = new HidApiNative(api).OpenPath([65]);
        Assert.Throws<IOException>(() => device.Read(64, 1));
        Assert.Throws<IOException>(() => device.GetFeatureReport(0, 64));
    }

    [Fact]
    public void OptionalCapabilitiesAreNotGuessed()
    {
        var api = new FakeHidApi();
        using var device = new HidApiNative(api).OpenPath([65]);
        Assert.Null(device.GetReportDescriptor());
        Assert.Null(device.GetReportLengths());
        api.DescriptorCount = 3;
        api.Reply = [5, 1, 0];
        Assert.Equal(new byte[] { 5, 1, 0 }, device.GetReportDescriptor());
    }

    [Fact]
    public void DisposeIsIdempotentAndClosesBeforeRejectingFurtherUse()
    {
        var api = new FakeHidApi();
        var device = new HidApiNative(api).OpenPath([65]);
        device.Dispose();
        device.Dispose();
        Assert.Equal(1, api.Closed);
        Assert.Throws<ObjectDisposedException>(() => device.Read(64, 0));
        Assert.Throws<ObjectDisposedException>(() => device.GetReportLengths());
    }

    [Fact]
    public async Task DisposeWaitsForOwnedNativeRead()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var api = new FakeHidApi
        {
            OnRead = () =>
            {
                entered.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            }
        };
        var device = new HidApiNative(api).OpenPath([65]);
        var read = Task.Run(() => device.Read(64, 1));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        var dispose = Task.Run(device.Dispose);
        Assert.Equal(0, api.Closed);
        release.Set();
        await Task.WhenAll(read, dispose);
        Assert.Equal(1, api.Closed);
    }

    [Fact]
    public void SerialInvalidArgumentsDoNotOpenHardware()
    {
        var serial = new SerialTransport();
        Assert.Throws<ArgumentException>(() => serial.Open("", 9600));
        Assert.Throws<ArgumentOutOfRangeException>(() => serial.Open("not-opened", 0));
    }
}
