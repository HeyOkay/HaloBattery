using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers;

/// <summary>Phase1 baseline OS battery adapter. Vendor HID protocols are deliberately deferred to provider waves.</summary>
public sealed class ControllerProvider(IControllerSnapshotSource? source = null) : IDeviceProvider, IProviderHealth
{
    private readonly IControllerSnapshotSource source = source ?? new ControllerNativeSource();
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly Dictionary<int, int> lastWirelessLevels = new();
    private static readonly (int Percent, string Grade)[] Grades = [(5, "empty"), (20, "low"), (55, "medium"), (100, "full")];
    public string Name => "xinput";
    public IReadOnlyList<string> Diagnostics { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> ReadErrors { get; private set; } = Array.Empty<string>();

    public static int? CapacityLevel(object? remaining, object? full)
    {
        if (remaining is not int remainingCapacity || full is not int fullCapacity || fullCapacity <= 0 || remainingCapacity < 0 || remainingCapacity > fullCapacity)
            return null;
        return (int)Math.Round(remainingCapacity * 100.0 / fullCapacity, MidpointRounding.ToEven);
    }

    public static int? WgiLevel(WgiReading report)
    {
        if (string.Equals(report.Status, "NotPresent", StringComparison.OrdinalIgnoreCase))
            return null;
        int? level = CapacityLevel(report.Remaining, report.Full);
        if (report.VendorId == 0x3537 && report.ProductId == 0x1098 && report.Remaining is int remainingCapacity && remainingCapacity == 1000 && report.Full is int fullCapacity && fullCapacity == 1000 && report.Rate is null && string.Equals(report.Status, "Discharging", StringComparison.OrdinalIgnoreCase))
            return null;
        return level;
    }

    private static bool XboxBluetooth(WgiReading report) => report.VendorId == 0x045E && new ushort[]
    {
        0x02E0,
        0x02FD,
        0x0B05,
        0x0B0C,
        0x0B13,
        0x0B20,
        0x0B21,
        0x0B22
    }.Contains(report.ProductId);
    private static string DisplayName(WgiReading report)
    {
        string name = report.Name.Trim();
        if (name.Contains("hid", StringComparison.OrdinalIgnoreCase) || new[]
        {
            "",
            "xbox controller",
            "xbox one controller",
            "controller (xbox one for windows)",
            "xbox wireless controller"
        }.Contains(name.ToLowerInvariant()))
            return report.VendorId switch
            {
                0x045E => "Xbox controller",
                0x3537 => "GameSir controller",
                _ => name.Length > 0 ? name : "Gamepad"
            };
        return name;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ReadErrors = Array.Empty<string>();
            ControllerSnapshot snapshot;
            try
            {
                snapshot = await source.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                ReadErrors = new[]
                {
                    "Controller native snapshot failed: " + exception.GetType().Name
                };
                throw;
            }

            cancellationToken.ThrowIfCancellationRequested();
            ReadErrors = snapshot.Errors?.ToArray() ?? Array.Empty<string>();
            var slots = snapshot.Slots
                .Where(slot => slot.Connected && slot.Slot is >= 0 and < 4)
                .GroupBy(slot => slot.Slot)
                .Select(group => group.First())
                .OrderBy(slot => slot.Slot)
                .ToArray();
            foreach (int slot in lastWirelessLevels.Keys.Except(slots.Select(s => s.Slot)).ToArray())
                lastWirelessLevels.Remove(slot);
            WgiReading? ownReport = slots.Length == 1 && snapshot.Reports.Count == 1 ? snapshot.Reports[0] : null;
            var diagnostics = new List<string>(snapshot.Errors ?? Array.Empty<string>());
            if (snapshot.Reports.Count > 0 && ownReport is null)
                diagnostics.Add("[XInput] WGI list order is not slot identity; using per-slot battery grades.");
            var output = new List<DeviceStatus>();
            foreach (var slot in slots)
            {
                string name = ownReport is null ? "Gamepad" : DisplayName(ownReport);
                if (slots.Length > 1)
                    name += " " + (output.Count + 1);
                int? level = null;
                bool charging = false, known = false;
                string approx = "", via = "", message = "state.unreported";
                bool trustedVendor = ownReport is not null && ownReport.VendorId is 0x045E or 0x3537;
                bool bluetooth = ownReport is not null && XboxBluetooth(ownReport);
                // GameSir Connect identities requiring the deferred vendor HID reader (providers/gamesir.py).
                bool needsVendor = ownReport?.VendorId == 0x3537 && new ushort[]
                {
                    0x100B,
                    0x0575,
                    0x10B7,
                    0x10B9,
                    0x10CB,
                    0x10CC,
                    0x10CD,
                    0x10CE,
                    0x10C5,
                    0x10C6,
                    0x10C7,
                    0x10C8,
                    0x10C9,
                    0x10CA
                }.Contains(ownReport.ProductId);
                int? preciseLevel = trustedVendor && !bluetooth && !needsVendor ? WgiLevel(ownReport!) : null;
                if (preciseLevel is not null)
                {
                    level = preciseLevel;
                    charging = string.Equals(ownReport!.Status, "Charging", StringComparison.OrdinalIgnoreCase);
                    known = new[]
                    {
                        "charging",
                        "discharging",
                        "idle"
                    }.Contains(ownReport.Status?.ToLowerInvariant());
                    message = "";
                }
                else if (slot.BatteryAvailable && slot.BatteryType is 2 or 3 && slot.BatteryLevel < Grades.Length)
                {
                    var grade = Grades[slot.BatteryLevel];
                    level = grade.Percent;
                    known = true;
                    approx = $"about {grade.Percent}% ({grade.Grade})";
                    message = "state.approx_grade";
                    if (bluetooth)
                    {
                        via = "bluetooth";
                        approx += ", over Bluetooth";
                    }
                }
                else if (slot.BatteryAvailable && slot.BatteryType == 1)
                {
                    // A receiver may impersonate a cable. Ambiguous pads or an own WGI discharging report cannot claim charging/full.
                    if (!needsVendor && slots.Length == 1 && (ownReport is null || string.Equals(ownReport.Status, "Charging", StringComparison.OrdinalIgnoreCase)))
                    {
                        level = lastWirelessLevels.GetValueOrDefault(slot.Slot, 100);
                        charging = true;
                        known = true;
                        approx = "on cable, charging";
                        message = "state.cable";
                    }
                }

                if (bluetooth)
                    via = "bluetooth";
                if (level is not null && !charging)
                    lastWirelessLevels[slot.Slot] = level.Value;
                Dictionary<string, object?>? parameters = message == "state.approx_grade"
                    ? new()
                    {
                        { "level", level },
                        { "grade", Grades[slot.BatteryLevel].Grade }
                    }
                    : null;
                if (bluetooth && parameters is not null)
                    parameters["bluetooth"] = true;
                output.Add(new(
                    "xinput:" + slot.Slot,
                    name,
                    level,
                    charging,
                    Source: Name,
                    Approx: approx,
                    Kind: "gamepad",
                    Via: via,
                    ChargingKnown: known,
                    UiMessage: message,
                    UiParams: parameters));
                diagnostics.Add($"[XInput] slot {slot.Slot}: type={slot.BatteryType} grade={slot.BatteryLevel} -> {level?.ToString() ?? "unknown"}");
            }

            Diagnostics = diagnostics.ToArray();
            return output;
        }
        finally
        {
            pollGate.Release();
        }
    }
}
