using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// #770: SteelSeries Apex Pro TKL Wireless (2023) on its 2.4 GHz receiver 1038:1630. Listen-only:
// nothing is written. The receiver's FFC1:0001 collection (interface 4, 65-byte input reports)
// holds a battery report "12 VV" that a control-input read (HidD_GetInputReport, report 0)
// returns as 00 12 VV. VV is coded like the battery byte of SteelSeries' wireless mice in
// rivalcfg (ParseAerox3Values): bit 7 = charging, (low 7 bits - 1) * 5 = percent, 1..21.
// Other key/lighting events replace that report (00 BC 00 ...), so the last battery report is
// kept for up to an hour. Protocol facts: an owner's --listen log of 1038:1630 on FFC1:0001
// (00 12 13 = 90 %, BatteryHub-Rust issue ferloom/Wireless-Device-Battery-Monitor#1212) and
// rivalcfg's level coding; no code was copied.
// On its USB cable the keyboard also enumerates as 1038:1632 with the same collections, next to
// the receiver (#770: absent in the reporter's first Diagnostics, present once the cable was in).
// The receiver's report did not turn to charging on the cable, so while 1632 is present the icon
// shows charging; 1632's own FFC1 report is read the same listen-only way and, if it carries a
// battery report, its level wins. 1632's report carries the charging bit (00 12 94 in #770), so a
// reading taken while the cable was in is kept with that fact: after unplugging, a held reading
// keeps its level but not its charging, whichever of the two reported it.
public sealed partial class SteelSeriesProvider
{
    public const ushort ApexUsagePage = 0xffc1;
    public const int ApexReportLength = 65;
    public const double ApexHoldSeconds = 3600;
    public static IReadOnlyDictionary<ushort, string> ApexKeyboards { get; } = new Dictionary<ushort, string>
    { [0x1630] = "SteelSeries Apex Pro TKL Wireless" };
    /// <summary>Receiver id -> the same keyboard's id on its USB cable.</summary>
    public static IReadOnlyDictionary<ushort, ushort> ApexCables { get; } = new Dictionary<ushort, ushort> { [0x1630] = 0x1632 };
    /// <summary>The last battery report per receiver, and whether the cable was in when it was read.</summary>
    private readonly Dictionary<ushort, (int Level, bool Charging, bool OnCable, double When)> apexLast = [];

    /// <summary>The level and charging flag of an Apex battery report <c>00 12 VV</c>, or null.</summary>
    public static (int Level, bool Charging)? ParseApex(ReadOnlySpan<byte> r)
    {
        if (r.Length < 3 || r[0] != 0 || r[1] != 0x12) return null;
        int v = r[2] & 0x7f; return v is >= 1 and <= 21 ? ((v - 1) * 5, (r[2] & 0x80) != 0) : null;
    }

    /// <param name="pid">The receiver id; the icon is always keyed on it.</param>
    /// <param name="mine">The receiver's collections (empty when only the cable is plugged in).</param>
    /// <param name="cable">The keyboard's collections on its USB cable (empty when it is not).</param>
    private DeviceStatus? PollApex(ushort pid, IReadOnlyList<HidDeviceInfo> mine, IReadOnlyList<HidDeviceInfo> cable, CancellationToken token)
    {
        string name = ApexKeyboards[pid]; Note($"[SteelSeries] pid={pid:x4} '{name}' (keyboard, listen only)");
        (int Level, bool Charging)? reading = null;
        if (mine.Count > 0) reading = ReadApex(mine, "", token);
        bool onCable = cable.Count > 0;
        if (onCable)
        {
            Note($"  on its USB cable ({ApexCables[pid]:x4}): shown as charging");
            if (ReadApex(cable, "cable ", token) is { } wired) reading = wired;
        }
        string key = $"steelseries:{pid:x4}";
        if (reading is { } now)
        {
            apexLast[pid] = (now.Level, now.Charging, onCable, clock.UnixSeconds);
            return new(key, name, now.Level, now.Charging || onCable, true, Name, Kind: "keyboard");
        }
        if (apexLast.TryGetValue(pid, out var old) && clock.UnixSeconds - old.When < ApexHoldSeconds)
        {
            Note("  no battery report right now; keeping the last one");
            // a charging bit read with the cable in belongs to the cable: once it is gone, keep only the level
            bool heldCharging = old.Charging && !old.OnCable;
            if (old.Charging && old.OnCable && !onCable) Note("  the kept report's charging came with the cable, which is unplugged: not shown");
            return new(key, name, old.Level, heldCharging || onCable, true, Name, Kind: "keyboard");
        }
        Note("  no battery report right now and none kept"); return null;
    }

    /// <summary>One listen-only control-input read of the FFC1 collection among <paramref name="infos"/>.</summary>
    private (int Level, bool Charging)? ReadApex(IReadOnlyList<HidDeviceInfo> infos, string label, CancellationToken token)
    {
        var d = infos.FirstOrDefault(i => i.UsagePage == ApexUsagePage && i.Usage == 1);
        if (d is null) { Note($"  no {label}usage ffc1:0001 collection: nothing opened"); return null; }
        IHyperXSession? session = null;
        try
        {
            token.ThrowIfCancellationRequested(); session = sessions.Open(d.Path); token.ThrowIfCancellationRequested();
            var report = session.GetInputReport(0, ApexReportLength); token.ThrowIfCancellationRequested();
            Note($"  {label}input report: " + Hex(report, 8)); return ParseApex(report);
        }
        catch (Exception e) when (IsIo(e)) { Note($"  {label}input report: " + e.Message); return null; }
        finally { if (session is not null) try { session.Dispose(); } catch (Exception) { } }
    }
}
