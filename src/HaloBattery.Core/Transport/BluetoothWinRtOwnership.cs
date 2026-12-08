using System.Runtime.InteropServices;

namespace HaloBattery.Core.Transport;

/// <summary>Typed native boundary for deterministic ownership tests; each returned pointer owns one COM reference.</summary>
public interface IBluetoothWinRtApi
{
    void Initialize();
    void Uninitialize();
    nint GetFactory(bool lowEnergy);
    nint Start(nint factory, ulong address, bool lowEnergy);
    nint GetAsyncInfo(nint operation);
    int GetStatus(nint asyncInfo);
    int GetError(nint asyncInfo);
    void Cancel(nint asyncInfo);
    void WaitPending();
    nint GetResults(nint operation);
    BluetoothConnection ReadDevice(nint device, string address, bool lowEnergy);
    void CloseDevice(nint device);
    void CloseOperation(nint asyncInfo);
    void Release(nint pointer);
}

/// <summary>No pointer escapes this synchronous initialized-thread scope or reaches a managed finalizer.</summary>
public static class BluetoothWinRtOwnership
{
    public static BluetoothConnection Read(IBluetoothWinRtApi api, string address, bool lowEnergy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ulong nativeAddress = Convert.ToUInt64(address, 16);
        try { api.Initialize(); }
        catch (Exception error) { BluetoothNativeFailure.At(error, "RoInitialize(MTA)"); throw; }
        Exception? primaryFailure = null;
        try
        {
            return ReadInitialized(api, address, nativeAddress, lowEnergy, token);
        }
        catch (Exception error) { primaryFailure = error; throw; }
        finally
        {
            try { api.Uninitialize(); }
            catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "RoUninitialize")) { }
        }
    }

    internal static BluetoothConnection ReadInitialized(IBluetoothWinRtApi api, string address, ulong nativeAddress, bool lowEnergy, CancellationToken token)
    {
        string step = "RoGetActivationFactory(BluetoothDevice)";
        Exception? primaryFailure = null;
        try
        {
        nint factory = api.GetFactory(lowEnergy);
        try
        {
            step = "BluetoothDevice.FromBluetoothAddressAsync";
            nint operation = api.Start(factory, nativeAddress, lowEnergy);
            try
            {
                step = "QueryInterface(IAsyncInfo)";
                nint info = api.GetAsyncInfo(operation);
                bool terminal = false;
                try
                {
                    bool cancelRequested = false;
                    Exception? cancelFailure = null;
                    int status;
                    step = "IAsyncInfo.Status";
                    while ((status = api.GetStatus(info)) == 0)
                    {
                        if (token.IsCancellationRequested && !cancelRequested)
                        {
                            cancelRequested = true;
                            // Cancel may race completion or fail. It never authorizes
                            // early Close/Release; keep the same owned read until terminal.
                            try { api.Cancel(info); }
                            catch (Exception error)
                            {
                                BluetoothNativeFailure.At(error, "IAsyncInfo.Cancel");
                                cancelFailure = error;
                            }
                        }
                        api.WaitPending();
                    }
                    if (status is < 1 or > 3) throw new IOException("Invalid Bluetooth asynchronous status.");
                    terminal = true;
                    if (status == 2) throw new OperationCanceledException("Bluetooth native operation was cancelled.", cancelFailure,
                        token.IsCancellationRequested ? token : new CancellationToken(true));
                    if (status == 3)
                    {
                        step = "IAsyncInfo.ErrorCode";
                        int error = api.GetError(info);
                        step = "BluetoothDevice.FromBluetoothAddressAsync completion";
                        Marshal.ThrowExceptionForHR(error < 0 ? error : unchecked((int)0x80004005));
                    }

                    // Consume and release even a late successful result after caller cancellation.
                    step = "IAsyncOperation.GetResults";
                    nint device = api.GetResults(operation);
                    try
                    {
                        if (token.IsCancellationRequested) throw new OperationCanceledException("Bluetooth native read was cancelled.", cancelFailure, token);
                        step = "BluetoothDevice properties";
                        return device == 0 ? new(address, null, LowEnergy: lowEnergy) : api.ReadDevice(device, address, lowEnergy);
                    }
                    catch (Exception error) { BluetoothNativeFailure.At(error, step); primaryFailure ??= error; throw; }
                    finally
                    {
                        if (device != 0)
                            try { api.CloseDevice(device); }
                            catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "IClosable.Close(BluetoothDevice)")) { }
                            finally
                            {
                                try { api.Release(device); }
                                catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "IUnknown.Release(BluetoothDevice)")) { }
                            }
                    }
                }
                catch (Exception error) { BluetoothNativeFailure.At(error, step); primaryFailure ??= error; throw; }
                finally
                {
                    try { if (terminal) api.CloseOperation(info); }
                    catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "IAsyncInfo.Close")) { }
                    finally
                    {
                        try { api.Release(info); }
                        catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "IUnknown.Release(IAsyncInfo)")) { }
                    }
                }
            }
            catch (Exception error) { BluetoothNativeFailure.At(error, step); primaryFailure ??= error; throw; }
            finally
            {
                try { api.Release(operation); }
                catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "IUnknown.Release(IAsyncOperation)")) { }
            }
        }
        catch (Exception error) { BluetoothNativeFailure.At(error, step); primaryFailure ??= error; throw; }
        finally
        {
            try { api.Release(factory); }
            catch (Exception error) when (BluetoothNativeFailure.PreserveCleanup(ref primaryFailure, error, "IUnknown.Release(ActivationFactory)")) { }
        }
        }
        catch (Exception error) { BluetoothNativeFailure.At(error, step); throw; }
    }
}

// ABI source: Microsoft Windows SDK headers, mirrored by microsoft/win32metadata:
// https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/winrt/windows.devices.bluetooth.h
// IBluetoothDevice:2300-2352; IBluetoothDeviceStatics:2609-2628; IBluetoothClassOfDevice:2216-2232;
// IBluetoothLEDevice:3113-3163; IBluetoothLEDevice2:3190-3203; IBluetoothLEAppearance:2706-2719;
// IBluetoothLEDeviceStatics:3406-3421; IAsyncOperation<BluetoothDevice> C vtable:4337-4359
// (LE operation has the same IInspectable/put_Completed/get_Completed/GetResults order).
// asyncinfo.h:105-119 gives IAsyncInfo IID and Id/Status/ErrorCode/Cancel/Close order;
// windows.foundation.h:1166-1171 gives IClosable IID and Close. IUnknown occupies slots0-2,
// IInspectable slots3-5. We never install a Completed handler or create projected COM objects.
public sealed unsafe partial class BluetoothWinRtAbi : IBluetoothWinRtApi
{
    private static readonly Guid ClassicStatics = new("0991df51-57db-4725-bbd7-84f64327ec2c");
    private static readonly Guid LeStatics = new("c8cf1a19-f0b6-4bf0-8689-41303de2d9f4");
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid Closable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
    private static readonly Guid LeDevice2 = new("26f062b3-7aee-4d31-baba-b1b9775f5916");

    public void Initialize() => Marshal.ThrowExceptionForHR(RoInitialize(1));
    public void Uninitialize() => RoUninitialize();
    public void WaitPending() => Thread.Sleep(10);

    public nint GetFactory(bool lowEnergy)
    {
        string className = lowEnergy ? "Windows.Devices.Bluetooth.BluetoothLEDevice" : "Windows.Devices.Bluetooth.BluetoothDevice";
        nint text = 0, factory = 0;
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(className, (uint)className.Length, out text));
            int error = RoGetActivationFactory(text, lowEnergy ? LeStatics : ClassicStatics, out factory);
            return RequirePointer(error, ref factory);
        }
        finally { if (text != 0) WindowsDeleteString(text); }
    }

    public nint Start(nint factory, ulong address, bool lowEnergy)
    {
        nint operation = 0;
        // Classic: FromId, FromHostName, FromBluetoothAddress; LE: FromId, FromBluetoothAddress.
        int error = ((delegate* unmanaged[Stdcall]<nint, ulong, nint*, int>)Slot(factory, lowEnergy ? 7 : 8))(factory, address, &operation);
        return RequirePointer(error, ref operation);
    }

    public nint GetAsyncInfo(nint operation) => Query(operation, AsyncInfo);
    public int GetStatus(nint asyncInfo) => IntProperty(asyncInfo, 7);
    public int GetError(nint asyncInfo) => IntProperty(asyncInfo, 8);
    public void Cancel(nint asyncInfo) => Call(asyncInfo, 9);
    public void CloseOperation(nint asyncInfo) => Call(asyncInfo, 10);
    public nint GetResults(nint operation) => PointerProperty(operation, 8, allowNull: true);

    public BluetoothConnection ReadDevice(nint device, string address, bool lowEnergy)
    {
        bool connected = IntProperty(device, lowEnergy ? 9 : 12) == 1;
        string name = Name(device, lowEnergy ? 7 : 8);
        uint kind;
        if (lowEnergy)
        {
            nint extension = Query(device, LeDevice2);
            try
            {
                nint appearance = PointerProperty(extension, 7);
                try
                {
                    ushort raw = 0;
                    Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, ushort*, int>)Slot(appearance, 6))(appearance, &raw));
                    kind = raw;
                }
                finally { Release(appearance); }
            }
            finally { Release(extension); }
        }
        else
        {
            nint deviceClass = PointerProperty(device, 9);
            try { kind = unchecked((uint)IntProperty(deviceClass, 6)); }
            finally { Release(deviceClass); }
        }
        return new(address, connected, name, kind, lowEnergy);
    }

    public void CloseDevice(nint device)
    {
        nint closable = Query(device, Closable);
        try { Call(closable, 6); }
        finally { Release(closable); }
    }

    public void Release(nint pointer)
    {
        if (pointer != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(pointer, 2))(pointer);
    }

    private nint Query(nint pointer, Guid iid)
    {
        nint result = 0;
        int error = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(pointer, 0))(pointer, &iid, &result);
        return RequirePointer(error, ref result);
    }

    private nint PointerProperty(nint pointer, int slot, bool allowNull = false)
    {
        nint result = 0;
        int error = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pointer, slot))(pointer, &result);
        return RequirePointer(error, ref result, allowNull);
    }

    private nint RequirePointer(int error, ref nint result, bool allowNull = false)
    {
        if (error < 0 || (!allowNull && result == 0))
        {
            nint acquired = result;
            result = 0;
            Release(acquired);
            Marshal.ThrowExceptionForHR(error < 0 ? error : unchecked((int)0x80004003));
        }
        return result;
    }

    private static int IntProperty(nint pointer, int slot)
    {
        int result = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(pointer, slot))(pointer, &result));
        return result;
    }

    private static void Call(nint pointer, int slot) =>
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int>)Slot(pointer, slot))(pointer));

    private static string Name(nint device, int slot)
    {
        nint text = 0;
        try
        {
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(device, slot))(device, &text));
            char* buffer = WindowsGetStringRawBuffer(text, out uint length);
            return length == 0 ? "" : new string(buffer, 0, checked((int)length));
        }
        finally { if (text != 0) WindowsDeleteString(text); }
    }

    private static nint Slot(nint pointer, int slot) => (*(nint**)pointer)[slot];

    [LibraryImport("combase.dll")] private static partial int RoInitialize(uint initType);
    [LibraryImport("combase.dll")] private static partial void RoUninitialize();
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint className, in Guid iid, out nint factory);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, uint length, out nint value);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint value);
    [LibraryImport("combase.dll")] private static partial char* WindowsGetStringRawBuffer(nint value, out uint length);
}
