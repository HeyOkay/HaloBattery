using System.Text;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers.Vendors.Controllers;

namespace HaloBattery.Core.Providers;

/// <summary>Python xinput.py parity: WGI is a controller identity, never an ordered slot list.</summary>
public sealed partial class ControllerProvider : IDeviceProvider, IProviderHealth
{
    private readonly IControllerSnapshotSource source;
    private readonly IHidTransport? hid;
    private readonly IClock clock;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly Dictionary<int, int> lastWirelessLevels = new();
    // Level a vendor reader read on battery, with the pad identity that reader verified in the same
    // answer (review on #791). The slot alone is not an identity: another pad can take it between
    // two polls without the slot ever being seen empty.
    private readonly Dictionary<int, (string Identity, int Level)> lastVendorLevels = new();
    private readonly Dictionary<int, double> waiting = new();
    private readonly HashSet<int> connected = [];
    private readonly Dictionary<int, ControllerId> slotProducts = new();
    private static readonly (int Percent, string Grade)[] Grades = [(5,"empty"),(20,"low"),(55,"medium"),(100,"full")];
    public ControllerProvider(IControllerSnapshotSource? source = null, IHidTransport? hid = null, IClock? clock = null)
    {
        this.clock = clock ?? new SystemClock();
        this.source = source ?? new ControllerNativeSource(this.clock);
        this.hid = hid ?? (source is null ? new HidApiNative() : null);
    }
    public string Name => "xinput";
    public bool Pending { get; private set; }
    public IReadOnlyList<string> Diagnostics { get; private set; } = [];
    public IReadOnlyList<string> ReadErrors { get; private set; } = [];
    public static int? CapacityLevel(object? remaining, object? full) => remaining is int r && full is int f && f > 0 && r >= 0 && r <= f ? (int)Math.Round(r * 100.0 / f, MidpointRounding.ToEven) : null;
    public static int? WgiLevel(WgiReading report)
    {
        int? level = report.StatusNormalized == "notpresent" ? null : CapacityLevel(report.Remaining, report.Full);
        if (report.VendorId == 0x3537 && report.ProductId == 0x1098 && report.StatusNormalized == "discharging" && report.Placeholder) return null;
        // providers/wgi.py (#665, a5ee85eb; fc2dc6fe keeps 109c): GameSir G7 Pro as 3537:6701 reports a
        // constant Discharging 100 of 1000 with no rate (10 %) whatever the charge. Only that exact
        // report on that identity is refused; its Xbox mode (3537:109c) report moves and is kept.
        if (report.VendorId == 0x3537 && report.ProductId == 0x6701 && report.Remaining is int remain && remain == 100
            && report.Full is int full && full == 1000 && report.Rate is null && report.StatusNormalized == "discharging") return null;
        return level;
    }
    public static (int Level, bool Charging, string Approx)? Interpret(int type, int grade, int? last)
    {
        if (type == 0) return null;
        if (type == 1) return (last ?? 100, true, "on cable, charging");
        if (type == 0xFF || grade is < 0 or > 3) return null;
        var value = Grades[grade];
        return (value.Percent, false, $"about {value.Percent}% ({value.Grade})");
    }
    public static bool IsXboxBluetooth(int vid, int pid) => vid == 0x045E && pid is 0x02E0 or 0x02FD or 0x0B05 or 0x0B0C or 0x0B13 or 0x0B20 or 0x0B21 or 0x0B22;
    [GeneratedRegex(@"\{0000(?:1124|1812)-0000-1000-8000-00805f9b34fb\}[^#]*?vid&([0-9a-f]+)_pid&([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex BluetoothPathRegex();
    [GeneratedRegex(@"vid[_&]([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex HidVidRegex();
    public static HashSet<(int Vid, int Pid)> BluetoothIds(IEnumerable<string> paths)
    {
        var output = new HashSet<(int,int)>();
        foreach (string path in paths) { var m = BluetoothPathRegex().Match(path); if (m.Success) output.Add((Convert.ToInt32(m.Groups[1].Value[^4..],16), Convert.ToInt32(m.Groups[2].Value,16))); }
        return output;
    }
    public static HashSet<int> BluetoothOnlyVids(IEnumerable<string> paths)
    {
        var bt = new HashSet<int>(); var other = new HashSet<int>();
        foreach (string path in paths)
        {
            var m = BluetoothPathRegex().Match(path);
            if (m.Success) { bt.Add(Convert.ToInt32(m.Groups[1].Value[^4..],16)); continue; }
            m = HidVidRegex().Match(path); if (m.Success) other.Add(Convert.ToInt32(m.Groups[1].Value,16));
        }
        bt.ExceptWith(other); return bt;
    }
    public static (string Name, int? Vid) ControllerName(IEnumerable<HidDeviceInfo> devices)
    {
        var list = devices.ToArray();
        if (list.Any(d => d.VendorId == 0x3537)) return ("GameSir controller",0x3537);
        if (list.Any(d => d.VendorId == 0x045E && (d.Product ?? "").Contains("controller",StringComparison.OrdinalIgnoreCase))) return ("Xbox controller",0x045E);
        return ("Gamepad", null);
    }
    public static bool FlydigiHidPresent(IEnumerable<HidDeviceInfo> infos) => infos.Any(d => d.VendorId == 0x045E && d.ProductId == 0x028E && ((d.Product ?? "").Contains("flydigi",StringComparison.OrdinalIgnoreCase) || (d.Product ?? "").Contains("vader",StringComparison.OrdinalIgnoreCase)));
    public void RecordConnections(IEnumerable<int> slots)
    {
        var current = slots.Where(s => s is >= 0 and < 4).ToHashSet();
        foreach (int slot in connected.Concat(lastWirelessLevels.Keys).Concat(lastVendorLevels.Keys).Concat(waiting.Keys).Distinct().Except(current).ToArray()) { lastWirelessLevels.Remove(slot); lastVendorLevels.Remove(slot); waiting.Remove(slot); }
        foreach (var slot in slotProducts.Keys.Except(current).ToArray()) slotProducts.Remove(slot);
        connected.Clear(); connected.UnionWith(current);
    }
    public async Task<IReadOnlySet<int>> ConnectedSlotsAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { var slots = await source.ConnectedSlotsAsync(cancellationToken).ConfigureAwait(false); RecordConnections(slots); return slots; }
        finally { pollGate.Release(); }
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Pending = false; ReadErrors = [];
            ControllerSnapshot snapshot;
            try { snapshot = await source.ReadAsync(cancellationToken).ConfigureAwait(false); }
            catch (Exception e) when (e is not OperationCanceledException) { ReadErrors = ["Controller native snapshot failed: " + e.GetType().Name]; throw; }
            cancellationToken.ThrowIfCancellationRequested();
            ReadErrors = snapshot.Errors?.ToArray() ?? [];
            var diag = new List<string>(ReadErrors);
            var slots = snapshot.Slots.Where(s => s.Connected && s.Slot is >= 0 and < 4).DistinctBy(s => s.Slot).OrderBy(s => s.Slot).ToArray();
            RecordConnections(slots.Select(s => s.Slot));
            if (slots.Length == 0) { Diagnostics = diag; return []; }
            foreach (var slot in slots)
            {
                if ((slot.Device?.Physical ?? slot.Hardware) is not { } id) continue;
                if (slotProducts.TryGetValue(slot.Slot, out var previous) && previous != id)
                {
                    lastWirelessLevels.Remove(slot.Slot);
                    lastVendorLevels.Remove(slot.Slot);
                    waiting.Remove(slot.Slot);
                }
                slotProducts[slot.Slot] = id;
            }
            diag.AddRange(WindowsGamingInputBattery.ReportDiagnostics(snapshot.Reports));
            var devices = new List<HidDeviceInfo>();
            if (hid is not null)
                foreach (ushort vid in new ushort[] {0x3537,0x045E})
                    try { devices.AddRange(hid.Enumerate(vid)); } catch (Exception e) when (e is not OperationCanceledException) { diag.Add("[XInput] HID naming: " + e.GetType().Name); }
            var (baseName, baseVid) = slots.Length > 1 ? ("Gamepad", (int?)null) : ControllerName(devices);
            WgiReading? own = slots.Length == 1 && snapshot.Reports.Count == 1 ? snapshot.Reports[0] : null;
            bool beitong = own is {VendorId:BeitongBatteryReader.Vid} && BeitongBatteryReader.IsSupported(own.ProductId);
            bool raikiri = own is {VendorId:RaikiriBatteryReader.Vid,ProductId:RaikiriBatteryReader.Pid};
            bool ultimate = own is {VendorId:EightbitdoUltimate2BatteryReader.Vid,ProductId:EightbitdoUltimate2BatteryReader.Pid};
            // #758: the Ultimate 2C receiver (310A) answered neither Ultimate 2 question on hardware, and
            // 8BitDo's own software reads no battery from it. It is named, never asked, and always takes
            // the explicit "battery level not reported" result below: neither Windows' 1000/1000
            // placeholder (whatever its status) nor XInput's "wired" answer becomes a level or a charging state.
            bool ultimate2c = own is {VendorId:EightbitdoUltimate2BatteryReader.Vid,ProductId:EightbitdoUltimate2BatteryReader.Ultimate2cPid};
            // #553: same arrangement for the 8BitDo Ultimate 3C+ dongle - one slot, one WGI report.
            bool ultimate3c = own is {VendorId:Eightbitdo3cBatteryReader.Vid,ProductId:Eightbitdo3cBatteryReader.Pid};
            // BatteryHub 1f964ae1 gamesir.cpp / gamesir_sapjoy.cpp: GameSir Nova, Nova Vision, T3XS, Cyclone 3,
            // N3S, NovaPro and Tarantula Pro, read from the 3537 collections enumerated above for naming.
            // #728: the LeadJoy receiver exposes only a placeholder over WGI.
            bool leadjoy = own is {VendorId:LeadjoyBatteryReader.Vid,ProductId:LeadjoyBatteryReader.Pid};
            bool gamesirVendor = own?.VendorId == GamesirVendorBatteryReader.Vid && GamesirVendorBatteryReader.IsSupported(own.ProductId);
            bool gamesir = own?.VendorId == GamesirBatteryReader.Vid && (GamesirBatteryReader.IsSupported(own.ProductId) || (own.ProductId == GamesirBatteryReader.WiredPid && hid is not null && new GamesirBatteryReader(hid).SupportedCollections().Count > 0));
            var eligible = snapshot.Reports.Where(r => r.VendorId is 0x045E or 0x3537 or FlydigiBatteryReader.Vid || (beitong && r.VendorId == BeitongBatteryReader.Vid && r.ProductId == own!.ProductId)).ToArray();
            // #596 (providers/xinput.py, 1c030920): a third-party Xbox-protocol pad can report a real
            // Windows.Gaming.Input percentage under its own vendor id while XInput says "disconnected"
            // or only "medium". With one slot and one report the pairing is exact; a remain=full=1000
            // placeholder is still not a measurement.
            if (eligible.Length == 0 && own is { Level: not null, Placeholder: false })
            {
                eligible = [own];
                diag.Add($"[XInput] slot {slots[0].Slot}: Windows.Gaming.Input report {own.VendorId:x4}:{own.ProductId:x4} accepted for the single controller");
            }
            WgiReading? rep = slots.Length == 1 && eligible.Length == 1 ? eligible[0] : null;
            if (eligible.Length > 0 && rep is null) diag.Add("[XInput] WGI list order is not slot identity; using per-slot battery grades.");
            ControllerBatteryReading? vendor = null;
            if (hid is not null && slots.Length == 1)
            {
                try
                {
                    if (raikiri) vendor = new RaikiriBatteryReader(hid).ReadConnected(diag);
                    else if (rep is {VendorId:FlydigiBatteryReader.Vid,ProductId:FlydigiBatteryReader.Apex5Pid}) vendor = new FlydigiBatteryReader(hid,clock).ReadApex5Connected(diag);
                    else if ((rep?.VendorId ?? baseVid) == FlydigiBatteryReader.Vid) vendor = new FlydigiBatteryReader(hid).ReadConnected(diag);
                    else if (beitong) vendor = new BeitongBatteryReader(hid).ReadConnected(own!.ProductId,diag);
                    else if (gamesir) vendor = new GamesirBatteryReader(hid).ReadConnected(diag);
                    else if (leadjoy) vendor = new LeadjoyBatteryReader(hid,clock).ReadConnected(diag);
                    else if (gamesirVendor) vendor = new GamesirVendorBatteryReader(hid,clock).ReadConnected(devices,own!.ProductId,diag);
                    else if (ultimate) vendor = new EightbitdoUltimate2BatteryReader(hid,clock).ReadConnected(diag);
                    else if (ultimate3c) vendor = new Eightbitdo3cBatteryReader(hid,clock).ReadConnected(diag);
                    else if (ultimate2c) diag.Add("[XInput] 8BitDo Ultimate 2C receiver (2dc8:310a): it has no battery readout, nothing is asked");
                }
                catch (Exception e) when (e is not OperationCanceledException) { diag.Add("[XInput] vendor battery: " + e.GetType().Name); }
            }
            // #553 (Python PR #721): a 3C+ next to other pads is the one slot whose XInput answer
            // says "wired" - a property of that slot, not a pairing of Windows' list with the slots.
            var pairing = PairUltimate3c(slots, snapshot.Reports);
            ControllerBatteryReading? ultimate3cReading = null;
            if (pairing.Ultimate3cSlot is int u3)
            {
                diag.Add($"[XInput] slot {u3}: the 8BitDo Ultimate 3C+ (the only \"wired\" slot, with its dongle connected)");
                if (pairing.NamedSlot is int other) diag.Add($"[XInput] slot {other}: the one other controller, named from the one other Windows.Gaming.Input report");
                if (hid is not null)
                    try { ultimate3cReading = new Eightbitdo3cBatteryReader(hid,clock).ReadConnected(diag); }
                    catch (Exception e) when (e is not OperationCanceledException) { diag.Add("[XInput] 8BitDo Ultimate 3C+ battery: " + e.GetType().Name); }
            }
            string[] paths = [];
            if (hid is not null)
                try { paths = hid is IHidPresenceSource presence ? presence.InterfacePaths()?.ToArray() ?? [] : hid.Enumerate().Select(d => Encoding.ASCII.GetString(d.Path)).ToArray(); }
                catch (Exception e) when (e is not OperationCanceledException) { diag.Add("[XInput] HID paths: " + e.GetType().Name); }
            var btIds = BluetoothIds(paths); var btOnly = BluetoothOnlyVids(paths);
            foreach (var d in devices)
                if (BluetoothPathRegex().IsMatch(Encoding.ASCII.GetString(d.Path)) && ((d.UsagePage == 1 && d.Usage is 4 or 5) || d.UsagePage >= 0xFF00)) btOnly.Add(d.VendorId);
            bool vader4 = FlydigiHidPresent(devices);
            var output = new List<DeviceStatus>();
            foreach (var slot in slots)
            {
                if (gamesirVendor) lastWirelessLevels.Remove(slot.Slot);
                var res = slot.BatteryAvailable ? Interpret(slot.BatteryType,slot.BatteryLevel,lastWirelessLevels.TryGetValue(slot.Slot,out int last) ? last : null) : null;
                WgiReading? report = rep?.Level is not null ? rep : null;
                if (beitong || gamesir) { if (report?.Placeholder == true) report = null; if (res?.Charging == true) res = null; }
                // BatteryHub gamesir.cpp: these pads are wired Xbox 360 pads to Windows, so a 1000/1000 report is
                // Windows' placeholder, never a level (the 1098 one was already refused by WgiLevel).
                if (gamesirVendor && report?.Placeholder == true) report = null;
                if (report is {Placeholder:true,Charging:false} && (report.VendorId == FlydigiBatteryReader.Vid || (vader4 && report.VendorId == 0x045E && report.ProductId == 0x028E))) report = null;
                // The Windows 1000/1000 placeholder must not turn a coarse XInput grade into
                // a precise 100% reading just because we filtered a keyboard out of the list.
                if (slot.Device is not null && report is { Placeholder: true, Charging: false } &&
                    res is { Charging: false }) report = null;
                string via = report is null && baseVid is int bv && btOnly.Contains(bv) ? "bluetooth" : "";
                string name = ultimate || ultimate2c ? EightbitdoUltimate2BatteryReader.NameFor(own!.ProductId) : report?.DisplayName is {Length:>0} display ? display : baseName;
                // #553: the identified 3C+ slot is read from its dongle; the one other pad left over
                // takes its report's name only - its level below stays its own slot's.
                bool is3c = slot.Slot == pairing.Ultimate3cSlot;
                var slotVendor = is3c ? ultimate3cReading : vendor;
                if (is3c) name = Eightbitdo3cBatteryReader.Name;
                else if (slot.Slot == pairing.NamedSlot && pairing.NamedSlotName is {Length:>0} pairedName) name = pairedName;
                if (!ultimate && !ultimate2c && !is3c && slot.Device?.Name is { } product) name = product;
                int? level = null; bool charging = false, known = true; string approx = "", message = "";
                Dictionary<string,object?> parameters = [];
                // #520/#553: an 8BitDo pad whose dongle gave no answer has only Windows' 1000/1000
                // placeholder (and XInput's "wired"); neither a level nor a charging state is published.
                if (is3c && slotVendor is null) diag.Add($"[XInput] slot {slot.Slot}: the 8BitDo pad did not answer its dongle (on its cable, or switched off): no level");
                if (slotVendor is null) lastVendorLevels.Remove(slot.Slot);
                if ((gamesirVendor && slotVendor is null && report is null && res?.Charging == true) ||
                    (slots.Length > 1 && res?.Charging == true && !is3c) || ((ultimate || ultimate2c || ultimate3c || leadjoy || is3c) && slotVendor is null))
                { known = false; approx = "connected, battery level not reported"; message = "state.unreported"; }
                else if (slotVendor is not null)
                {
                    level = slotVendor.Level; charging = slotVendor.Charging; known = slotVendor.ChargingKnown; approx = slotVendor.Approx; name = slotVendor.Name; waiting.Remove(slot.Slot);
                    // A pad that says "charging" without a percentage keeps the last level it reported on battery,
                    // but only when this answer names the same pad: the reader's own identity (the SAPJoy
                    // controller address) under the same VID:PID. Without a verified identity the level stays unknown.
                    string? identity = slotVendor.Identity is { Length: > 0 } id && own is not null ? $"{own.VendorId:x4}:{own.ProductId:x4}/{id}" : null;
                    if (level is null && charging)
                    {
                        if (identity is not null && lastVendorLevels.TryGetValue(slot.Slot, out var before) && before.Identity == identity) { level = before.Level; approx = $"charging (about {before.Level}% before it was plugged in)"; message = "state.charging_was"; parameters["level"] = before.Level; }
                        else { approx = "charging (level not reported while charging)"; message = "state.charging_level_unknown"; }
                    }
                    if (identity is not null && slotVendor.Level is int onBattery && !slotVendor.Charging) lastVendorLevels[slot.Slot] = (identity, onBattery);
                    else if (identity is null || (lastVendorLevels.TryGetValue(slot.Slot, out var kept) && kept.Identity != identity)) lastVendorLevels.Remove(slot.Slot);
                }
                else if (report is not null && (btIds.Contains((report.VendorId,report.ProductId)) || IsXboxBluetooth(report.VendorId,report.ProductId)))
                {
                    via = "bluetooth";
                    if (res is {Charging:false} coarse) { level = coarse.Level; approx = coarse.Approx + ", over Bluetooth"; message = "state.approx_grade"; parameters["level"] = level; parameters["grade"] = Grades.First(g => g.Percent == level).Grade; parameters["bluetooth"] = true; }
                    else { approx = "connected over Bluetooth; turn on \"Windows Bluetooth devices\" to see its battery"; message = "state.bluetooth_hint"; }
                }
                else if (report is not null)
                { level = report.Level; charging = report.Charging; known = report.StatusNormalized is "charging" or "discharging" or "idle"; waiting.Remove(slot.Slot); }
                else if (res is { } native)
                {
                    waiting.Remove(slot.Slot);
                    if (native.Charging && own?.StatusNormalized == "discharging") { approx = "connected, battery level not reported"; message = "state.unreported"; }
                    else { level = native.Level; charging = native.Charging; approx = native.Approx; message = charging ? "state.cable" : "state.approx_grade"; if (!charging) { parameters["level"] = level; parameters["grade"] = Grades.First(g => g.Percent == level).Grade; } }
                }
                else
                { double now = clock.UnixSeconds; if (!waiting.TryGetValue(slot.Slot,out double since)) waiting[slot.Slot] = since = now; Pending |= now - since < 120; approx = "connected, battery level not reported yet"; message = "state.pending"; }
                if (!gamesirVendor && level is not null && !charging) lastWirelessLevels[slot.Slot] = level.Value;
                output.Add(new("xinput:" + slot.Slot,name,level,charging,Source:Name,Approx:approx,Kind:"gamepad",Via:via,ChargingKnown:known,UiMessage:message,UiParams:parameters));
                diag.Add($"[XInput] slot {slot.Slot}: type={slot.BatteryType} grade={slot.BatteryLevel} -> {level?.ToString() ?? "unknown"}");
            }
            // Numbered only where two entries would read the same (#553). Every multi-slot name used
            // to be the generic one, so this numbers exactly as before unless a pad has its own name.
            string[] numbered = NumberCollidingNames(output.Select(d => d.Name).ToArray());
            for (int i = 0; i < output.Count; i++)
                if (!string.Equals(numbered[i], output[i].Name, StringComparison.Ordinal)) output[i] = output[i] with { Name = numbered[i] };
            Diagnostics = diag.ToArray(); return output;
        }
        finally { pollGate.Release(); }
    }
}
