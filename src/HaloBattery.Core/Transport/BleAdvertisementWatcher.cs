using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HaloBattery.Core.Transport;

/// <summary>One data section of an advertisement: manufacturer-specific data (<see cref="Id"/> is
/// the company id, which Windows strips from <see cref="Data"/>) or 16-bit-UUID service data
/// (<see cref="Id"/> is the UUID, removed from <see cref="Data"/>).</summary>
public sealed record BleDataSection(ushort Id, byte[] Data);

/// <summary>What one received Bluetooth LE advertisement carried, copied out of WinRT on the
/// thread Windows called the handler on. <see cref="Address"/> is the 48-bit sender address and
/// <see cref="Rssi"/> its signal strength in dBm.</summary>
public sealed record BleAdvertisement(ulong Address, short Rssi,
    IReadOnlyList<BleDataSection> ManufacturerData, IReadOnlyList<BleDataSection> ServiceData)
{
    public IEnumerable<byte[]> Manufacturer(ushort companyId) =>
        ManufacturerData.Where(section => section.Id == companyId).Select(section => section.Data);
    public IEnumerable<byte[]> Service(ushort uuid16) =>
        ServiceData.Where(section => section.Id == uuid16).Select(section => section.Data);
}

/// <summary>The native boundary: one passive advertisement watcher, so tests can stand in for the radio.</summary>
public interface IBleAdvertisementWatcherApi
{
    /// <summary>Runs one passive watcher on the calling thread until <paramref name="stop"/> is
    /// cancelled. Calls <paramref name="started"/> once the scan runs and
    /// <paramref name="received"/> from Windows' threads, never after Run has returned. Throws
    /// when the watcher cannot start or Windows aborts it (Bluetooth off, radio gone).</summary>
    void Run(Action started, Action<BleAdvertisement> received, CancellationToken stop);
}

/// <summary>
/// Windows' BluetoothLEAdvertisementWatcher in passive mode: it reports what devices broadcast to
/// everyone anyway, sends no scan request and never connects to anything (#40).
/// ABI source: installed Windows SDK 10.0.26100.0 winrt/windows.devices.bluetooth.advertisement.h:
/// IBluetoothLEAdvertisementWatcher IID 2483, vtable 6704-6753 (get_Status 10, put_ScanningMode 12,
/// Start 17, Stop 18, add_Received 19, remove_Received 20); IBluetoothLEAdvertisementReceivedEventArgs
/// IID 2254, vtable 6294-6319 (get_RawSignalStrengthInDBm 6, get_BluetoothAddress 7,
/// get_Advertisement 10); IBluetoothLEAdvertisement IID 1590, vtable 5115-5150 (get_ManufacturerData
/// 11, GetSectionsByType 14); IBluetoothLEManufacturerData IID 2744, vtable 7170-7193 (get_CompanyId
/// 6, get_Data 8); IBluetoothLEAdvertisementDataSection IID 1748, vtable 5392-5415 (get_Data 8);
/// IVector/IVectorView C vtables 4556 / 4010 (GetAt 6, get_Size 7); the Received delegate
/// TypedEventHandler&lt;BluetoothLEAdvertisementWatcher, BluetoothLEAdvertisementReceivedEventArgs&gt;
/// IID 1151, vtable 4862-4874 (Invoke 3). windows.storage.streams.h:1324 IBuffer (get_Length 7);
/// robuffer.h:27 IBufferByteAccess (Buffer 3); um/objidl.h:1216 IAgileObject.
/// The Received delegate is a small native COM object (vtable of [UnmanagedCallersOnly] functions)
/// with its own reference count: it lives exactly as long as Windows or this class holds it, so
/// a call that is still on its way when the watcher stops finds valid code and a detached sink.
/// No projection, RCW or dynamic COM support is used; NativeAOT and trim safe.
/// </summary>
public sealed unsafe partial class BleAdvertisementWatcherAbi : IBleAdvertisementWatcherApi
{
    private const string WatcherClass = "Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher";
    private static readonly Guid IidWatcher = new("a6ac336f-f3d3-4297-8d6c-c81ea6623f40");
    private static readonly Guid IidReceivedArgs = new("27987ddf-e596-41be-8d43-9e6731d4a913");
    private static readonly Guid IidAdvertisement = new("066fb2b7-33d1-4e7d-8367-cf81d0f79653");
    private static readonly Guid IidManufacturerData = new("912dba18-6963-4533-b061-4694dafb34e5");
    private static readonly Guid IidDataSection = new("d7213314-3a43-40f9-b6f0-92bfefc34ae3");
    private static readonly Guid IidBuffer = new("905a0fe0-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidBufferByteAccess = new("905a0fef-bc53-11df-8c49-001e4fc686da");
    internal static readonly Guid IidUnknown = new("00000000-0000-0000-c000-000000000046");
    internal static readonly Guid IidAgileObject = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90");
    /// <summary>The parameterised delegate IID; <see cref="ReceivedHandlerSignature"/> hashed with the
    /// WinRT rule gives the same value (pinned in a test).</summary>
    internal static readonly Guid IidReceivedHandler = new("90eb4eca-d465-5ea0-a61c-033c8c5ecef2");
    internal const string ReceivedHandlerSignature =
        "pinterface({9de1c534-6ae1-11e0-84e1-18a905bcc53f};" +
        "rc(Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher;{a6ac336f-f3d3-4297-8d6c-c81ea6623f40});" +
        "rc(Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementReceivedEventArgs;{27987ddf-e596-41be-8d43-9e6731d4a913}))";

    private const int ScanningModePassive = 0;
    private const byte ServiceData16 = 0x16;          // AD type: Service Data - 16-bit UUID
    private const int MaxSections = 8, MaxData = 255;
    private const int StatusCreated = 0, StatusStarted = 1;
    internal static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(5);

    internal static string StatusName(int status) => status switch
    {
        0 => "created", 1 => "started", 2 => "stopping", 3 => "stopped", 4 => "aborted",
        _ => "status " + status.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    public void Run(Action started, Action<BleAdvertisement> received, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(started); ArgumentNullException.ThrowIfNull(received);
        Marshal.ThrowExceptionForHR(RoInitialize(1));                 // RO_INIT_MULTITHREADED
        var sink = new ReceivedSink(received);
        nint watcher = 0, handler = 0;
        long token = 0;
        bool registered = false;
        try
        {
            watcher = Activate(WatcherClass, IidWatcher);
            Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(watcher, 12))(watcher, ScanningModePassive), "put_ScanningMode");
            handler = ReceivedHandler.Create(sink);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)Slot(watcher, 19))(watcher, handler, &token), "add_Received");
            registered = true;
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(watcher, 17))(watcher), "Start");
            // Start returns before the scan runs: the watcher reports "created" for a moment.
            long deadline = Environment.TickCount64 + (long)StartGrace.TotalMilliseconds;
            int status;
            while ((status = Status(watcher)) == StatusCreated && Environment.TickCount64 < deadline)
                if (stop.WaitHandle.WaitOne(50)) return;
            if (status != StatusStarted)
                throw new IOException($"The Bluetooth LE advertisement watcher is {StatusName(status)} (Bluetooth off?).");
            started();
            while (!stop.WaitHandle.WaitOne(1000))
                if ((status = Status(watcher)) != StatusStarted)
                    throw new IOException($"The Bluetooth LE advertisement watcher is {StatusName(status)} (Bluetooth off?).");
        }
        finally
        {
            // Nothing is delivered once this returns, even by a call Windows has already begun.
            sink.Detach();
            if (watcher != 0)
            {
                try { ((delegate* unmanaged[Stdcall]<nint, int>)Slot(watcher, 18))(watcher); }
                finally
                {
                    try { if (registered) ((delegate* unmanaged[Stdcall]<nint, long, int>)Slot(watcher, 20))(watcher, token); }
                    finally { Release(watcher); }
                }
            }
            ReceivedHandler.Release(handler);
            RoUninitialize();
        }
    }

    private static int Status(nint watcher)
    {
        int status = -1;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(watcher, 10))(watcher, &status) < 0 ? -1 : status;
    }

    /// <summary>What one Received event carries, or null when it has no manufacturer or
    /// 16-bit service data. Releases every reference it takes; never throws.</summary>
    internal static BleAdvertisement? Read(nint args)
    {
        nint eventArgs = Query(args, IidReceivedArgs);
        if (eventArgs == 0) return null;
        nint advertisement = 0;
        try
        {
            short rssi = 0; ulong address = 0;
            if (((delegate* unmanaged[Stdcall]<nint, short*, int>)Slot(eventArgs, 6))(eventArgs, &rssi) < 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, ulong*, int>)Slot(eventArgs, 7))(eventArgs, &address) < 0) return null;
            advertisement = Pointer(eventArgs, 10);
            if (advertisement == 0) return null;
            var manufacturer = new List<BleDataSection>();
            nint vector = Pointer(advertisement, 11);
            if (vector != 0)
                try { Sections(vector, IidManufacturerData, manufacturer, companyIdSlot: 6); }
                finally { Release(vector); }
            var services = new List<BleDataSection>();
            nint view = 0;
            if (((delegate* unmanaged[Stdcall]<nint, byte, nint*, int>)Slot(advertisement, 14))(advertisement, ServiceData16, &view) >= 0 && view != 0)
                try { Sections(view, IidDataSection, services, companyIdSlot: null); }
                finally { Release(view); }
            return manufacturer.Count == 0 && services.Count == 0 ? null : new(address, rssi, manufacturer, services);
        }
        finally
        {
            Release(advertisement);
            Release(eventArgs);
        }
    }

    // IVector<BluetoothLEManufacturerData> or IVectorView<BluetoothLEAdvertisementDataSection>:
    // both have GetAt at 6 and get_Size at 7, and each element a get_Data at 8.
    private static void Sections(nint vector, Guid iid, List<BleDataSection> into, int? companyIdSlot)
    {
        uint size = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(vector, 7))(vector, &size) < 0) return;
        for (uint index = 0; index < Math.Min(size, (uint)MaxSections); index++)
        {
            nint item = 0;
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(vector, 6))(vector, index, &item) < 0 || item == 0) continue;
            nint section = Query(item, iid);
            Release(item);
            if (section == 0) continue;
            try
            {
                ushort id = 0;
                if (companyIdSlot is int slot && ((delegate* unmanaged[Stdcall]<nint, ushort*, int>)Slot(section, slot))(section, &id) < 0) continue;
                nint buffer = Pointer(section, 8);
                if (buffer == 0) continue;
                byte[]? data;
                try { data = Bytes(buffer); }
                finally { Release(buffer); }
                if (data is null) continue;
                if (companyIdSlot is not null) into.Add(new(id, data));
                else if (data.Length >= 2) into.Add(new((ushort)(data[0] | data[1] << 8), data[2..]));   // UUID little endian
            }
            finally { Release(section); }
        }
    }

    private static byte[]? Bytes(nint buffer)
    {
        nint ibuffer = Query(buffer, IidBuffer);
        if (ibuffer == 0) return null;
        try
        {
            uint length = 0;
            if (((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(ibuffer, 7))(ibuffer, &length) < 0) return null;
            if (length == 0) return [];
            nint access = Query(ibuffer, IidBufferByteAccess);
            if (access == 0) return null;
            try
            {
                byte* bytes = null;
                if (((delegate* unmanaged[Stdcall]<nint, byte**, int>)Slot(access, 3))(access, &bytes) < 0 || bytes == null) return null;
                return new ReadOnlySpan<byte>(bytes, (int)Math.Min(length, (uint)MaxData)).ToArray();
            }
            finally { Release(access); }
        }
        finally { Release(ibuffer); }
    }

    private static nint Activate(string name, Guid iid)
    {
        nint text = 0, instance = 0;
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(name, (uint)name.Length, out text));
            Check(RoActivateInstance(text, out instance), "RoActivateInstance(BluetoothLEAdvertisementWatcher)");
            if (instance == 0) throw new IOException("RoActivateInstance(BluetoothLEAdvertisementWatcher) returned nothing.");
            nint result = Query(instance, iid);
            return result != 0 ? result : throw new IOException("The advertisement watcher has no IBluetoothLEAdvertisementWatcher.");
        }
        finally
        {
            Release(instance);
            if (text != 0) WindowsDeleteString(text);
        }
    }

    private static void Check(int hr, string step)
    {
        if (hr < 0) throw new IOException($"{step} failed: 0x{hr:X8}.", Marshal.GetExceptionForHR(hr));
    }

    private static nint Query(nint pointer, Guid iid)
    {
        if (pointer == 0) return 0;
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(pointer, 0))(pointer, &iid, &result);
        if (hr >= 0) return result;
        Release(result);
        return 0;
    }

    private static nint Pointer(nint pointer, int slot)
    {
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pointer, slot))(pointer, &result);
        if (hr >= 0) return result;
        Release(result);
        return 0;
    }

    private static void Release(nint pointer)
    {
        if (pointer != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(pointer, 2))(pointer);
    }

    private static nint Slot(nint pointer, int slot) => (*(nint**)pointer)[slot];

    /// <summary>Managed end of one watcher's Received handler. Detach waits for a delivery in
    /// progress and drops every later one.</summary>
    internal sealed class ReceivedSink(Action<BleAdvertisement> received)
    {
        private readonly object gate = new();
        private Action<BleAdvertisement>? target = received;
        public bool Attached { get { lock (gate) return target is not null; } }
        public void Deliver(BleAdvertisement advertisement)
        {
            lock (gate) target?.Invoke(advertisement);
        }
        public void Detach() { lock (gate) target = null; }
    }

    /// <summary>The COM object Windows calls: IUnknown + Invoke, agile, reference counted. Its
    /// memory is freed by the last Release; the static vtable lives for the process.</summary>
    internal static class ReceivedHandler
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Instance
        {
            public nint* Vtable;
            public int References;
            public nint Sink;            // GCHandle of the ReceivedSink
        }

        private static readonly nint* Vtable = CreateVtable();

        private static nint* CreateVtable()
        {
            var table = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
            table[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&QueryInterface;
            table[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef;
            table[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ReleaseCom;
            table[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&Invoke;
            return table;
        }

        /// <summary>A new handler holding one reference, owned by the caller.</summary>
        public static nint Create(ReceivedSink sink)
        {
            var instance = (Instance*)NativeMemory.AllocZeroed((nuint)sizeof(Instance));
            instance->Vtable = Vtable;
            instance->References = 1;
            instance->Sink = GCHandle.ToIntPtr(GCHandle.Alloc(sink));
            return (nint)instance;
        }

        public static void Release(nint handler) { if (handler != 0) ReleaseThis(handler); }

        internal static int References(nint handler) => Volatile.Read(ref ((Instance*)handler)->References);

        // Calls through the object's own vtable, as Windows makes them (tests).
        internal static int CallQueryInterface(nint handler, Guid iid, out nint result)
        {
            nint value = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(handler, 0))(handler, &iid, &value);
            result = value;
            return hr;
        }
        internal static uint CallAddRef(nint handler) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(handler, 1))(handler);
        internal static uint CallRelease(nint handler) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(handler, 2))(handler);
        internal static int CallInvoke(nint handler, nint sender, nint args) =>
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(handler, 3))(handler, sender, args);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterface(nint self, Guid* iid, nint* result)
        {
            if (result == null) return unchecked((int)0x80004003);   // E_POINTER
            if (iid != null && (*iid == IidUnknown || *iid == IidAgileObject || *iid == IidReceivedHandler))
            {
                Interlocked.Increment(ref ((Instance*)self)->References);
                *result = self;
                return 0;
            }
            *result = 0;
            return unchecked((int)0x80004002);                       // E_NOINTERFACE
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRef(nint self) => (uint)Interlocked.Increment(ref ((Instance*)self)->References);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ReleaseCom(nint self) => ReleaseThis(self);

        private static uint ReleaseThis(nint self)
        {
            var instance = (Instance*)self;
            int left = Interlocked.Decrement(ref instance->References);
            if (left == 0)
            {
                GCHandle.FromIntPtr(instance->Sink).Free();
                NativeMemory.Free(instance);
            }
            return (uint)Math.Max(left, 0);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int Invoke(nint self, nint sender, nint args)
        {
            // Windows calls this on one of its pool threads: copy the bytes out and return.
            // Nothing may cross back into Windows as an exception.
            try
            {
                if (args == 0 || GCHandle.FromIntPtr(((Instance*)self)->Sink).Target is not ReceivedSink sink || !sink.Attached) return 0;
                if (Read(args) is { } advertisement) sink.Deliver(advertisement);
            }
            catch (Exception) { }
            return 0;
        }
    }

    [LibraryImport("combase.dll")] private static partial int RoInitialize(uint initType);
    [LibraryImport("combase.dll")] private static partial void RoUninitialize();
    [LibraryImport("combase.dll")] private static partial int RoActivateInstance(nint activatableClassId, out nint instance);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, uint length, out nint value);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint value);
}
