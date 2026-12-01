using System.Runtime.InteropServices;
using Windows.Gaming.Input;

namespace HaloBattery.Core.Transport;

public sealed record XInputReading(int Slot, bool Connected, byte BatteryType, byte BatteryLevel, bool BatteryAvailable = true);
public sealed record WgiReading(ushort VendorId, ushort ProductId, string Name, bool Wireless, string? Status, object? Remaining, object? Full, object? Rate = null);
public sealed record ControllerSnapshot(IReadOnlyList<XInputReading> Slots, IReadOnlyList<WgiReading> Reports, IReadOnlyList<string>? Errors = null);
public interface IControllerSnapshotSource
{
    Task<ControllerSnapshot> ReadAsync(CancellationToken cancellationToken);
}

public sealed class ControllerNativeSource : IControllerSnapshotSource
{
    public async Task<ControllerSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var slots = new List<XInputReading>();
        var errors = new List<string>();
        for (int slot = 0; slot < 4; slot++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reading = XInputNative.Read(slot);
                if (reading.Connected)
                    slots.Add(reading);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                errors.Add("XInput unavailable: " + e.GetType().Name);
                break;
            }
        }

        var reports = new List<WgiReading>();
        try
        {
            // WinRT discovery is asynchronous on first activation, as in providers/wgi.py.
            for (int i = 0; i < 30 && RawGameController.RawGameControllers.Count == 0; i++)
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            foreach (var controller in RawGameController.RawGameControllers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Gamepad.FromGameController(controller) is null)
                    continue;
                try
                {
                    var battery = controller.TryGetBatteryReport();
                    reports.Add(new(controller.HardwareVendorId, controller.HardwareProductId, controller.DisplayName, controller.IsWireless, battery?.Status.ToString(), battery?.RemainingCapacityInMilliwattHours, battery?.FullChargeCapacityInMilliwattHours, battery?.ChargeRateInMilliwatts));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    errors.Add("WGI battery unavailable: " + e.GetType().Name);
                    reports.Add(new(controller.HardwareVendorId, controller.HardwareProductId, controller.DisplayName, controller.IsWireless, null, null, null));
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            errors.Add("WGI unavailable: " + e.GetType().Name);
        }

        return new(slots, reports, errors);
    }
}

internal static partial class XInputNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LX, LY, RX, RY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Battery
    {
        public byte Type, Level;
    }

    public static XInputReading Read(int slot)
    {
        try
        {
            uint stateResult = GetState4((uint)slot, out _);
            uint batteryResult = GetBattery4((uint)slot, 0, out var batteryInfo);
            return new(slot, stateResult == 0, batteryInfo.Type, batteryInfo.Level, batteryResult == 0);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            uint stateResult = GetState3((uint)slot, out _);
            uint batteryResult = GetBattery3((uint)slot, 0, out var batteryInfo);
            return new(slot, stateResult == 0, batteryInfo.Type, batteryInfo.Level, batteryResult == 0);
        }
    }

    [LibraryImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetState4(uint slot, out State state);

    [LibraryImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetBattery4(uint slot, byte type, out Battery battery);

    [LibraryImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetState3(uint slot, out State state);

    [LibraryImport("xinput1_3.dll", EntryPoint = "XInputGetBatteryInformation")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetBattery3(uint slot, byte type, out Battery battery);
}
