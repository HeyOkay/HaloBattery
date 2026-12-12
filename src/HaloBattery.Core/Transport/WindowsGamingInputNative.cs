using System.Runtime.InteropServices;

namespace HaloBattery.Core.Transport;

/// <summary>Each returned native pointer owns one reference, consumed on the initialized MTA.</summary>
internal interface IWindowsGamingInputApi
{
    void Initialize();
    void Uninitialize();
    nint GetControllers();
    uint Count(nint controllers);
    nint GetAt(nint controllers, uint index);
    bool IsGamepad(nint controller);
    WgiReading ReadReport(nint controller);
    WgiReading ReadIdentity(nint controller);
    void Release(nint pointer);
}

internal static class WindowsGamingInputNative
{
    internal static Task<WgiSnapshot> ReadAsync(IWindowsGamingInputApi api, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<WgiSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        // No COM pointer crosses an await or escapes this MTA. Only the completed
        // value snapshot crosses to the polling scheduler; cancellation drains cleanup.
        var thread = new Thread(() =>
        {
            try { completion.TrySetResult(Read(api, token, Wait)); }
            catch (OperationCanceledException error) { completion.TrySetCanceled(error.CancellationToken); }
            catch (Exception error) { completion.TrySetException(error); }
        }) { IsBackground = true, Name = "HaloBattery WGI MTA" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return completion.Task;
    }

    private static void Wait(TimeSpan duration, CancellationToken token)
    {
        if (token.WaitHandle.WaitOne(duration)) token.ThrowIfCancellationRequested();
    }

    internal static WgiSnapshot Read(IWindowsGamingInputApi api, CancellationToken token,
        Action<TimeSpan, CancellationToken> delay)
    {
        var reports = new List<WgiReading>();
        var errors = new List<string>();
        bool initialized = false;
        try
        {
            token.ThrowIfCancellationRequested();
            api.Initialize(); initialized = true;
            // Same initial discovery bound and settling delay as the accepted reader.
            for (int attempt = 0; attempt < 30; attempt++)
            {
                token.ThrowIfCancellationRequested();
                nint discovery = api.GetControllers();
                try { if (api.Count(discovery) != 0) break; }
                finally { api.Release(discovery); }
                delay(TimeSpan.FromMilliseconds(100), token);
            }
            delay(TimeSpan.FromMilliseconds(300), token);
            token.ThrowIfCancellationRequested();
            nint controllers = api.GetControllers();
            try
            {
                uint count = api.Count(controllers);
                for (uint index = 0; index < count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    nint controller = api.GetAt(controllers, index);
                    try
                    {
                        if (!api.IsGamepad(controller)) continue;
                        try { reports.Add(api.ReadReport(controller)); }
                        catch (Exception error) when (error is not OperationCanceledException)
                        {
                            errors.Add("WGI battery unavailable: " + error.GetType().Name);
                            reports.Add(api.ReadIdentity(controller));
                        }
                    }
                    finally { api.Release(controller); }
                }
            }
            finally { api.Release(controllers); }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { errors.Add("WGI unavailable: " + error.GetType().Name); }
        finally { if (initialized) api.Uninitialize(); }
        return new(reports, errors);
    }
}

// ABI source: installed Windows SDK 10.0.26100.0 winrt/windows.gaming.input.h:
// IRawGameControllerStatics:3023-3055; IRawGameController:2897-2934;
// IRawGameController2:2971-2985; IGameController:2429-2464;
// IGameControllerBatteryInfo:2492-2500; IGamepadStatics2:2667-2675;
// IVectorView<RawGameController> C vtable:5192-5222 (GetAt6, Size7).
// winrt/windows.devices.power.h:564-583 IBatteryReport and1294-1322 IReference<int>;
// winrt/windows.system.power.h:258-264 BatteryStatus. All slots include the six
// IUnknown/IInspectable entries. No RCW, projection or dynamic COM support is used.
internal sealed unsafe partial class WindowsGamingInputAbi : IWindowsGamingInputApi
{
    private static readonly Guid RawStatics = new("eb8d0792-e95a-4b19-afc7-0a59f8bf759e");
    private static readonly Guid GamepadStatics = new("42676dc5-0856-47c4-9213-b395504c3a3c");
    private static readonly Guid RawController2 = new("43c0c035-bb73-4756-a787-3ed6bea617bd");
    private static readonly Guid GameController = new("1baf6522-5f64-42c5-8267-b9fe2215bfbd");
    private static readonly Guid BatteryInfo = new("dcecc681-3963-4da6-955d-553f3b6f6161");
    private nint rawFactory, gamepadFactory;

    public void Initialize() => Marshal.ThrowExceptionForHR(RoInitialize(1));
    public void Uninitialize()
    {
        try { Release(gamepadFactory); Release(rawFactory); gamepadFactory = rawFactory = 0; }
        finally { RoUninitialize(); }
    }

    public nint GetControllers()
    {
        // Hold the activation factory across discovery waits so its discovery
        // state is not repeatedly torn down between empty snapshots.
        if (rawFactory == 0) rawFactory = Factory("Windows.Gaming.Input.RawGameController", RawStatics);
        return Pointer(rawFactory, 10);
    }

    public uint Count(nint controllers)
    {
        uint count = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(controllers, 7))(controllers, &count));
        return count;
    }

    public nint GetAt(nint controllers, uint index)
    {
        nint result = 0;
        int error = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(controllers, 6))(controllers, index, &result);
        return RequirePointer(error, ref result);
    }

    public bool IsGamepad(nint controller)
    {
        if (gamepadFactory == 0) gamepadFactory = Factory("Windows.Gaming.Input.Gamepad", GamepadStatics);
        nint gameController = Query(controller, GameController);
        try
        {
            nint gamepad = 0;
            int error = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(gamepadFactory, 6))(gamepadFactory, gameController, &gamepad);
            gamepad = RequirePointer(error, ref gamepad, allowNull: true);
            try { return gamepad != 0; }
            finally { Release(gamepad); }
        }
        finally { Release(gameController); }
    }

    public WgiReading ReadIdentity(nint controller)
    {
        ushort product = UInt16(controller, 9), vendor = UInt16(controller, 10);
        nint extended = Query(controller, RawController2);
        string name;
        try { name = String(extended, 8); }
        finally { Release(extended); }
        nint gameController = Query(controller, GameController);
        bool wireless;
        try
        {
            byte value = 0;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(gameController, 13))(gameController, &value));
            wireless = value != 0;
        }
        finally { Release(gameController); }
        return new(vendor, product, name, wireless, null, null, null);
    }

    public WgiReading ReadReport(nint controller)
    {
        nint batteryInfo = Query(controller, BatteryInfo);
        try
        {
            nint report = Pointer(batteryInfo, 6, allowNull: true);
            try
            {
                var identity = ReadIdentity(controller);
                if (report == 0) return identity;
                return identity with
                {
                    Status = StatusName(Int32(report, 10)),
                    Remaining = NullableInt32(report, 9),
                    Full = NullableInt32(report, 8),
                    Rate = NullableInt32(report, 6)
                };
            }
            finally { Release(report); }
        }
        finally { Release(batteryInfo); }
    }

    internal static string StatusName(int value) => value switch
    {
        0 => "NotPresent", 1 => "Discharging", 2 => "Idle", 3 => "Charging",
        _ => value.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    private int? NullableInt32(nint report, int slot)
    {
        nint reference = Pointer(report, slot, allowNull: true);
        try { return reference == 0 ? null : Int32(reference, 6); }
        finally { Release(reference); }
    }

    private nint Factory(string name, Guid iid)
    {
        nint text = 0, factory = 0;
        try
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(name, (uint)name.Length, out text));
            int error = RoGetActivationFactory(text, iid, out factory);
            return RequirePointer(error, ref factory);
        }
        finally { if (text != 0) WindowsDeleteString(text); }
    }

    private nint Query(nint pointer, Guid iid)
    {
        nint result = 0;
        int error = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(pointer, 0))(pointer, &iid, &result);
        return RequirePointer(error, ref result);
    }

    private nint Pointer(nint pointer, int slot, bool allowNull = false)
    {
        nint result = 0;
        int error = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pointer, slot))(pointer, &result);
        return RequirePointer(error, ref result, allowNull);
    }

    private nint RequirePointer(int error, ref nint result, bool allowNull = false)
    {
        if (error < 0 || (!allowNull && result == 0))
        {
            nint acquired = result; result = 0; Release(acquired);
            Marshal.ThrowExceptionForHR(error < 0 ? error : unchecked((int)0x80004003));
        }
        return result;
    }

    private static ushort UInt16(nint pointer, int slot)
    {
        ushort value = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, ushort*, int>)Slot(pointer, slot))(pointer, &value));
        return value;
    }

    private static int Int32(nint pointer, int slot)
    {
        int value = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(pointer, slot))(pointer, &value));
        return value;
    }

    private static string String(nint pointer, int slot)
    {
        nint text = 0;
        try
        {
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pointer, slot))(pointer, &text));
            char* buffer = WindowsGetStringRawBuffer(text, out uint length);
            return length == 0 ? "" : new string(buffer, 0, checked((int)length));
        }
        finally { if (text != 0) WindowsDeleteString(text); }
    }

    public void Release(nint pointer)
    {
        if (pointer != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(pointer, 2))(pointer);
    }

    private static nint Slot(nint pointer, int slot) => (*(nint**)pointer)[slot];
    [LibraryImport("combase.dll")] private static partial int RoInitialize(uint initType);
    [LibraryImport("combase.dll")] private static partial void RoUninitialize();
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, uint length, out nint value);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint value);
    [LibraryImport("combase.dll")] private static partial char* WindowsGetStringRawBuffer(nint value, out uint length);
}
