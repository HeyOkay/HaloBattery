using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// DAREU keyboards. Clean-room port (protocol reference only, no code copied) of BatteryHub 1.1.4
// src/drivers/dareu.cpp at commit 1f964ae1 (GPL-3.0). Halo has not tested either keyboard.
// * EK75 Pro on its 2.4 GHz receiver 260D:0042 or USB cable 260D:0046 (BatteryHub: battery and
//   charging tested on both). DAREU's own web driver (dr.dareu.com, js/device/ohiddevice.js) "Togran"
//   protocol: 65-byte feature report 0A on the consumer-control collection (000C:0001):
//     request [0A][slot << 4][len][class][cmd] ..., then GET_FEATURE 0A until the reply has
//     (byte 1 & 0F) == 2 and echoes class and cmd (up to 15 reads, 30 ms apart)
//     slot 0, len 6, class 00 / A0 (receiver): [7] = slot count, then 3 bytes per slot from [8]:
//       present, device pid (big-endian)
//     slot n, len 4, class 07 / 80: [7] status (1 = charging), [8] level, [9] maximum (0 = 100)
//   The cable answers on slot 0 directly. Only an EK75 Pro (device pid 0046) in a receiver slot is
//   shown here; other paired devices are left alone. The cable is asked first and wins.
// * A84 260D:0022 (BatteryHub: untested). The official A84 driver's launcher (DeviceDriver.exe,
//   "DAREU A84 THREE MODE MECHANICAL KEYBOARD V1.6") sends one command on interface 0's keyboard
//   collection (0001:0006) with its 65-byte feature report: SET_FEATURE [00][04 F6 ..], discards
//   three GET_FEATURE 0 reads, then reads until byte 15 is nonzero; byte 5 is the level. No charging.
// * A980 Pro mouse on its 2.4 GHz receiver 260D:1131 or USB cable 260D:1148: the same Togran exchange
//   on the same 000C:0001 collection, from qu1ncky/BatteryTray src/providers/devices/mice_platforms.rs
//   @0d0cb99 (MIT; unverified there and in Halo). The cable answers on slot 0; on the receiver only a
//   slot holding device pid 1148 is read (BatteryTray reads any first mouse present; Halo stays with
//   the one model it names). Receiver and cable keep separate icons and both are asked.
public sealed class DareuKeyboardProvider : IDeviceProvider
{
    public const ushort VendorId = 0x260d, Ek75ReceiverPid = 0x0042, Ek75CablePid = 0x0046, A84Pid = 0x0022,
        A980ReceiverPid = 0x1131, A980CablePid = 0x1148;
    public const string A980Name = "DAREU A980 Pro";
    public const int FeatureLength = 65, TogranReads = 15;
    public const string Ek75Key = "dareu:260d:0042:0046", Ek75Name = "DAREU EK75 Pro", A84Key = "dareu:260d:0022", A84Name = "DAREU A84";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "dareu";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public DareuKeyboardProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }

    public static byte[] TogranRequest(int slot, int length, int cls, int cmd)
    {
        var r = new byte[FeatureLength]; r[0] = 0x0a; r[1] = (byte)(slot << 4); r[2] = (byte)length; r[3] = (byte)cls; r[4] = (byte)cmd; return r;
    }

    public static bool IsTogranReply(ReadOnlySpan<byte> r, int cls, int cmd) => r.Length >= 11 && r[0] == 0x0a && (r[1] & 0x0f) == 2 && r[3] == cls && r[4] == cmd;

    /// <summary>Percent and charging from a class 07 / 80 reply, or null when the level is above its maximum.</summary>
    public static (int Level, bool Charging)? ParseTogranBattery(ReadOnlySpan<byte> r)
    {
        if (!IsTogranReply(r, 0x07, 0x80)) return null;
        int max = r[9] != 0 ? r[9] : 100;
        return r[8] <= max ? (r[8] * 100 / max, r[7] == 1) : null;
    }

    /// <summary>Device pids of the occupied receiver slots, by slot number (1..5).</summary>
    public static IReadOnlyList<(int Slot, ushort Pid)> ParseSlots(ReadOnlySpan<byte> r)
    {
        var slots = new List<(int, ushort)>();
        if (!IsTogranReply(r, 0x00, 0xa0)) return slots;
        for (int slot = 1; slot <= r[7] && slot <= 5; slot++)
        {
            int at = 8 + (slot - 1) * 3;
            if (at + 2 >= r.Length) break;
            if (r[at] != 0) slots.Add((slot, (ushort)(r[at + 1] << 8 | r[at + 2])));
        }
        return slots;
    }

    public static byte[] A84Request() { var r = new byte[FeatureLength]; r[1] = 0x04; r[2] = 0xf6; return r; }

    public static int? ParseA84(ReadOnlySpan<byte> r) => r.Length >= 16 && r[15] != 0 && r[5] <= 100 ? r[5] : null;

    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        finally { gate.Release(); }
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);

    private HidDeviceInfo? Single(IReadOnlyList<HidDeviceInfo> infos, ushort pid, Func<HidDeviceInfo, bool> filter, CancellationToken token)
    {
        // BatteryHub reads only an unambiguous collection: one match per product id.
        var found = infos.Where(d => d.ProductId == pid && filter(d) && BatteryHubHid.Fits(caps, d, HidReportField.Feature, FeatureLength, token)).ToArray();
        if (found.Length > 1) diagnostics.Add($"  {pid:x4}: {found.Length} matching collections, not read");
        return found.Length == 1 ? found[0] : null;
    }

    private async Task<byte[]?> Togran(IHidDevice device, byte[] request, int cls, int cmd, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (BatteryHubHid.SendFeature(device, request, nativeWriteErrorsAsNegative) < 0) return null;
        for (int i = 0; i < TogranReads; i++)
        {
            await clock.DelayAsync(TimeSpan.FromMilliseconds(30), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested(); var r = device.GetFeatureReport(0x0a, FeatureLength); token.ThrowIfCancellationRequested();
            if (r.Length < 11) return null;
            if (IsTogranReply(r, cls, cmd)) return r;
        }
        return null;
    }

    private Task<(int Level, bool Charging)?> Ek75(byte[] path, bool cable, CancellationToken token) => Togran(path, cable, Ek75CablePid, token);

    /// <summary>Slot 0 on a cable; on a receiver the slot whose device pid is <paramref name="devicePid"/>.</summary>
    private async Task<(int Level, bool Charging)?> Togran(byte[] path, bool cable, ushort devicePid, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            int slot = 0;
            if (!cable)
            {
                var list = await Togran(device, TogranRequest(0, 6, 0x00, 0xa0), 0x00, 0xa0, token).ConfigureAwait(false);
                if (list is null) { diagnostics.Add("  no slot list"); return null; }
                var slots = ParseSlots(list);
                diagnostics.Add("  slots: " + string.Join(", ", slots.Select(s => $"{s.Slot}={s.Pid:x4}")));
                var mine = slots.FirstOrDefault(s => s.Pid == devicePid);
                if (mine.Slot == 0) return null;
                slot = mine.Slot;
            }
            var battery = await Togran(device, TogranRequest(slot, 4, 0x07, 0x80), 0x07, 0x80, token).ConfigureAwait(false);
            if (battery is null || ParseTogranBattery(battery) is not { } reading) { diagnostics.Add("  no battery reply"); return null; }
            diagnostics.Add($"  slot {slot} -> {reading.Level}% charging={reading.Charging}");
            return reading;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    private async Task<int?> A84(byte[] path, CancellationToken token)
    {
        IHidDevice device;
        token.ThrowIfCancellationRequested();
        try { device = transport.OpenPath(path); }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            if (BatteryHubHid.SendFeature(device, A84Request(), nativeWriteErrorsAsNegative) < 0) return null;
            await clock.DelayAsync(TimeSpan.FromMilliseconds(10), token).ConfigureAwait(false);
            for (int i = 0; i < 3; i++)       // the official driver discards these reads
            {
                token.ThrowIfCancellationRequested(); device.GetFeatureReport(0, FeatureLength);
                await clock.DelayAsync(TimeSpan.FromMilliseconds(10), token).ConfigureAwait(false);
            }
            for (int i = 0; i < 3; i++)
            {
                if (i != 0) await clock.DelayAsync(TimeSpan.FromMilliseconds(10), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); var r = device.GetFeatureReport(0, FeatureLength); token.ThrowIfCancellationRequested();
                if (r.Length < 16 || r[15] == 0) continue;
                diagnostics.Add("  A84 reply: " + VendorHid.Hex(r, 16));
                return ParseA84(r);
            }
            return null;
        }
        catch (Exception e) when (BatteryHubHid.IsIo(e)) { diagnostics.Add("  query: " + e.Message); return null; }
        finally { BatteryHubHid.Close(device); }
    }

    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var output = new List<DeviceStatus>();
        foreach (ushort pid in new[] { Ek75CablePid, Ek75ReceiverPid })
        {
            if (Single(infos, pid, d => d.UsagePage == 0x000c && d.Usage == 0x0001, token) is not { } d) continue;
            bool cable = pid == Ek75CablePid;
            diagnostics.Add($"[DAREU EK75 Pro] {pid:x4} iface={d.InterfaceNumber}");
            if (await Ek75(d.Path, cable, token).ConfigureAwait(false) is not { } reading) continue;
            output.Add(new(Ek75Key, Ek75Name, reading.Level, reading.Charging, true, Name, Kind: "keyboard", Via: cable ? "USB cable" : "2.4 GHz receiver"));
            break;
        }
        foreach (ushort pid in new[] { A980CablePid, A980ReceiverPid })
        {
            if (Single(infos, pid, d => d.UsagePage == 0x000c && d.Usage == 0x0001, token) is not { } d) continue;
            bool cable = pid == A980CablePid;
            diagnostics.Add($"[DAREU A980 Pro] {pid:x4} iface={d.InterfaceNumber}");
            if (await Togran(d.Path, cable, A980CablePid, token).ConfigureAwait(false) is { } reading)
                output.Add(new($"dareu:260d:{pid:x4}", A980Name, reading.Level, reading.Charging, true, Name, Kind: "mouse", Via: cable ? "USB cable" : "2.4 GHz receiver"));
        }
        if (Single(infos, A84Pid, d => d.InterfaceNumber == 0 && d.UsagePage == 0x0001 && d.Usage == 0x0006, token) is { } a84)
        {
            diagnostics.Add($"[DAREU A84] iface={a84.InterfaceNumber}");
            if (await A84(a84.Path, token).ConfigureAwait(false) is { } level)
                output.Add(new(A84Key, A84Name, level, false, true, Name, Kind: "keyboard", ChargingKnown: false));
        }
        return output;
    }
}
