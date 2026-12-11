using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Transport;

// Port of halo/hidp.py (#570): read the standard HID battery fields through Windows'
// own HID parser. Page 0x06 usage 0x20 (Battery Strength) or page 0x85 usage 0x65
// (Relative State of Charge) carry the level; page 0x85 usages 0x44/0x45/0x46/0xD0
// say charging, discharging, full or AC present. The report layout is never guessed:
// HidP_* says which report and field hold the usage, and only Get Feature / Get Input
// Report are used. Nothing is written to the device.

public sealed record StandardBattery(int Level, bool Charging, bool Full, bool ChargingKnown);

/// <summary>The fields of HIDP_VALUE_CAPS this reader uses (hidpi.h).</summary>
public readonly record struct HidpValueCap(ushort UsagePage, byte ReportId, ushort LinkCollection, ushort BitSize,
    int LogicalMin, int LogicalMax, ushort UsageMin, ushort UsageMax = 0, bool IsRange = false);

/// <summary>The fields of HIDP_BUTTON_CAPS this reader uses (hidpi.h).</summary>
public readonly record struct HidpButtonCap(ushort UsagePage, byte ReportId, bool IsRange, ushort UsageMin, ushort UsageMax);

/// <summary>One opened collection's parser calls (hid.dll HidP_*/HidD_* on Windows).
/// Statuses are NTSTATUS values; arrays hold only the entries the parser filled.</summary>
public interface IHidpReportParser
{
    int GetValueCaps(int reportType, int count, out HidpValueCap[] caps);
    int GetButtonCaps(int reportType, int count, out HidpButtonCap[] caps);
    int GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, byte[] report, out uint value);
    int GetUsages(int reportType, ushort usagePage, ushort linkCollection, byte[] report, int maximum, out ushort[] usages);
    int MaxUsageListLength(int reportType, ushort usagePage);
    /// <summary>One report from the device, or null: HidD_GetFeature or HidD_GetInputReport, read-only.</summary>
    byte[]? Fetch(int reportType, byte reportId, int length);
}

/// <summary>Reads one HID collection's standard battery fields; never writes.</summary>
public interface IStandardHidBatteryReader
{
    bool Available { get; }
    StandardBattery? Read(byte[] path, int vendorId = 0);
}

public static class StandardHidBattery
{
    // Battery Strength and Relative State of Charge are the two standard level usages.
    public static readonly IReadOnlyList<(ushort Page, ushort Usage)> LevelUsages = [(0x06, 0x20), (0x85, 0x65)];
    public const ushort ChargePage = 0x85;
    public static readonly IReadOnlyList<ushort> ChargeUsages = [0x44, 0x45, 0x46, 0xD0]; // charging, discharging, full, AC present
    public const int HidpSuccess = 0x00110000;
    public const int HidpInput = 0, HidpOutput = 1, HidpFeature = 2;

    public static bool IsLevelUsage(ushort page, ushort usage) => LevelUsages.Contains((page, usage));

    /// <summary>A raw HID value as a percentage, or null when it is not a sane level.
    /// Apple's Magic accessories report a plain percentage while declaring a 0-255
    /// range (Linux carries the same exception as HID_BATTERY_QUIRK_PERCENT).</summary>
    public static int? ScaleValue(long value, long logicalMin, long logicalMax, int vendorId = 0)
    {
        if (value < 0 || value > 0xFFFFFFFFL) return null;
        if (vendorId == 0x05AC && value <= 100) return (int)value;
        if (logicalMax > logicalMin)
            return (int)Math.Max(0, Math.Min(100, Math.Truncate((value - logicalMin) * 100 / (double)(logicalMax - logicalMin))));
        return value <= 100 ? (int)value : null;
    }

    /// <summary>(charging, full) from the page-0x85 usages a report presents. AC present
    /// without "discharging" is external power, which every vendor tool shows as charging.</summary>
    public static (bool Charging, bool Full) ChargeFlags(IReadOnlySet<int> usages)
    {
        bool charging = usages.Contains(0x44) || usages.Contains(0x46) || (usages.Contains(0xD0) && !usages.Contains(0x45));
        return (charging, usages.Contains(0x46));
    }

    /// <summary>HidP_GetUsageValue returns the field's raw bits; a field with a negative
    /// logical minimum is two's complement in its own width, not in 32 bits.</summary>
    public static long Signed(long raw, int bits, long logicalMin)
    {
        if (logicalMin < 0 && bits is > 0 and < 32 && (raw & (1L << (bits - 1))) != 0) return raw - (1L << bits);
        if (logicalMin < 0 && bits == 32) return unchecked((int)(uint)raw);
        return raw;
    }

    /// <summary>The level (and charge state) from one report type, or null (hidp._read_report).</summary>
    public static StandardBattery? ReadReport(IHidpReportParser hid, int reportType, int length, int count, int vendorId, int buttonCount = 0)
    {
        if (hid.GetValueCaps(reportType, count, out var caps) != HidpSuccess) return null;
        foreach (var cap in caps.Take(count))
        {
            ushort usage = cap.UsageMin;
            if (!IsLevelUsage(cap.UsagePage, usage)) continue;
            var report = hid.Fetch(reportType, cap.ReportId, length);
            if (report is null) continue;
            if (hid.GetUsageValue(reportType, cap.UsagePage, cap.LinkCollection, usage, report, out uint value) != HidpSuccess) continue;
            long raw = Signed(value, cap.BitSize, cap.LogicalMin);
            if (ScaleValue(raw, cap.LogicalMin, cap.LogicalMax, vendorId) is not { } level) continue;
            var (usages, known) = ReadChargeUsages(hid, reportType, count, buttonCount, cap.ReportId, report, length);
            var (charging, full) = ChargeFlags(usages);
            return new(level, charging, full, known);
        }
        return null;
    }

    // Which reports carry a charge usage: report IDs with charge buttons, and
    // (report ID, link collection, usage) for charge values.
    private static (SortedSet<byte> Buttons, List<(byte ReportId, ushort Link, ushort Usage)> Values) ChargeDeclarations(
        IHidpReportParser hid, int reportType, int valueCount, int buttonCount)
    {
        var buttonIds = new SortedSet<byte>();
        var values = new List<(byte, ushort, ushort)>();
        if (buttonCount > 0 && hid.GetButtonCaps(reportType, buttonCount, out var buttons) == HidpSuccess)
            foreach (var cap in buttons.Take(buttonCount))
            {
                if (cap.UsagePage != ChargePage) continue;
                int low = cap.UsageMin, high = cap.IsRange ? cap.UsageMax : low;
                if (ChargeUsages.Any(usage => low <= usage && usage <= high)) buttonIds.Add(cap.ReportId);
            }
        if (valueCount > 0 && hid.GetValueCaps(reportType, valueCount, out var caps) == HidpSuccess)
            foreach (var cap in caps.Take(valueCount))
                if (cap.UsagePage == ChargePage && ChargeUsages.Contains(cap.UsageMin))
                    values.Add((cap.ReportId, cap.LinkCollection, cap.UsageMin));
        return (buttonIds, values);
    }

    // The page-0x85 charge usages that are set, and whether they could be read. Each
    // is read from the report the parser says carries it - the level's own report, or
    // another one fetched the same read-only way. A device without them, or one whose
    // charge report fails, is "not known" rather than "not charging".
    private static (HashSet<int> Found, bool Known) ReadChargeUsages(IHidpReportParser hid, int reportType, int valueCount, int buttonCount,
        byte levelId, byte[] levelReport, int length)
    {
        var (buttonIds, values) = ChargeDeclarations(hid, reportType, valueCount, buttonCount);
        var wanted = new SortedSet<byte>(buttonIds);
        foreach (var (reportId, _, _) in values) wanted.Add(reportId);
        if (wanted.Count == 0) return ([], false);
        var reports = new Dictionary<byte, byte[]?>();
        foreach (var reportId in wanted)
            reports[reportId] = reportId == levelId ? levelReport : hid.Fetch(reportType, reportId, length);
        var found = new HashSet<int>();
        bool known = false;
        int most = buttonIds.Count > 0 ? hid.MaxUsageListLength(reportType, ChargePage) : 0;
        foreach (var reportId in buttonIds)
        {
            if (reports.GetValueOrDefault(reportId) is not { } report || most == 0) continue;
            if (hid.GetUsages(reportType, ChargePage, 0, report, most, out var usages) != HidpSuccess) continue;
            known = true;
            foreach (var usage in usages.Take(most))
                if (ChargeUsages.Contains(usage)) found.Add(usage);
        }
        foreach (var (reportId, link, usage) in values)
        {
            if (reports.GetValueOrDefault(reportId) is not { } report) continue;
            if (hid.GetUsageValue(reportType, ChargePage, link, usage, report, out uint value) != HidpSuccess) continue;
            known = true;
            if (value != 0) found.Add(usage);
        }
        return (found, known);
    }
}

/// <summary>Windows hid.dll reader (hidp.read): opens the collection with desired access 0,
/// asks HidP_GetCaps for the feature then input report, and never raises.</summary>
public sealed unsafe partial class WindowsStandardHidBattery : IStandardHidBatteryReader
{
    public bool Available => OperatingSystem.IsWindows() && LayoutOk;

    // Windows' parser writes fixed-size native structures into the array we pass; a wrong
    // stride would turn every following entry into garbage, so refuse to run at all if
    // this build's layout differs from the documented one.
    internal static bool LayoutOk => sizeof(NativeValueCaps) == 72 && sizeof(NativeButtonCaps) == 72 && sizeof(NativeCaps) == 64;

    public StandardBattery? Read(byte[] path, int vendorId = 0)
    {
        if (!Available || path is null || path.Length == 0) return null;
        try
        {
            string text = Encoding.UTF8.GetString(path);
            if (text.Contains('\0')) return null;
            using var handle = CreateFile(text, 0, 3, 0, 3, 0, 0);
            if (handle.IsInvalid) return null;
            nint preparsed = 0;
            try
            {
                if (HidD_GetPreparsedData(handle, out preparsed) == 0 || preparsed == 0) return null;
                if (HidP_GetCaps(preparsed, out var caps) != StandardHidBattery.HidpSuccess) return null;
                var parser = new Parser(handle, preparsed);
                foreach (var (type, length, count, buttons) in new[]
                {
                    (StandardHidBattery.HidpFeature, (int)caps.FeatureReportByteLength, (int)caps.NumberFeatureValueCaps, (int)caps.NumberFeatureButtonCaps),
                    (StandardHidBattery.HidpInput, (int)caps.InputReportByteLength, (int)caps.NumberInputValueCaps, (int)caps.NumberInputButtonCaps),
                })
                {
                    if (length == 0 || count == 0) continue;
                    if (StandardHidBattery.ReadReport(parser, type, length, count, vendorId, buttons) is { } found) return found;
                }
                return null;
            }
            finally { if (preparsed != 0) HidD_FreePreparsedData(preparsed); }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return null; } // defensive boundary, as hidp.read
    }

    private sealed class Parser(SafeFileHandle handle, nint preparsed) : IHidpReportParser
    {
        public int GetValueCaps(int reportType, int count, out HidpValueCap[] caps)
        {
            var native = new NativeValueCaps[count];
            ushort used = (ushort)count;
            int status;
            fixed (NativeValueCaps* pointer = native) status = HidP_GetValueCaps(reportType, pointer, ref used, preparsed);
            caps = native.Take(Math.Min(count, used)).Select(cap => new HidpValueCap(cap.UsagePage, cap.ReportID, cap.LinkCollection, cap.BitSize,
                cap.LogicalMin, cap.LogicalMax, cap.UsageMin, cap.UsageMax, cap.IsRange != 0)).ToArray();
            return status;
        }
        public int GetButtonCaps(int reportType, int count, out HidpButtonCap[] caps)
        {
            var native = new NativeButtonCaps[count];
            ushort used = (ushort)count;
            int status;
            fixed (NativeButtonCaps* pointer = native) status = HidP_GetButtonCaps(reportType, pointer, ref used, preparsed);
            caps = native.Take(Math.Min(count, used)).Select(cap => new HidpButtonCap(cap.UsagePage, cap.ReportID, cap.IsRange != 0, cap.UsageMin, cap.UsageMax)).ToArray();
            return status;
        }
        public int GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, byte[] report, out uint value)
        {
            fixed (byte* pointer = report) return HidP_GetUsageValue(reportType, usagePage, linkCollection, usage, out value, preparsed, pointer, (uint)report.Length);
        }
        public int GetUsages(int reportType, ushort usagePage, ushort linkCollection, byte[] report, int maximum, out ushort[] usages)
        {
            var buffer = new ushort[maximum];
            uint used = (uint)maximum;
            int status;
            fixed (ushort* list = buffer)
            fixed (byte* pointer = report)
                status = HidP_GetUsages(reportType, usagePage, linkCollection, list, ref used, preparsed, pointer, (uint)report.Length);
            usages = buffer.Take((int)Math.Min((uint)maximum, used)).ToArray();
            return status;
        }
        public int MaxUsageListLength(int reportType, ushort usagePage) => (int)HidP_MaxUsageListLength(reportType, usagePage, preparsed);
        public byte[]? Fetch(int reportType, byte reportId, int length)
        {
            var report = new byte[length];
            report[0] = reportId;
            fixed (byte* pointer = report)
            {
                byte ok = reportType == StandardHidBattery.HidpFeature
                    ? HidD_GetFeature(handle, pointer, (uint)length)
                    : HidD_GetInputReport(handle, pointer, (uint)length);
                return ok == 0 ? null : report;
            }
        }
    }

    // https://learn.microsoft.com/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeCaps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    // https://learn.microsoft.com/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_value_caps
    // The Range/NotRange union shares its first two USAGEs, so UsageMin is the NotRange usage.
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeValueCaps
    {
        public ushort UsagePage; public byte ReportID, IsAlias;
        public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute, HasNull, Reserved;
        public ushort BitSize, ReportCount;
        public fixed ushort Reserved2[5];
        public uint UnitsExp, Units;
        public int LogicalMin, LogicalMax, PhysicalMin, PhysicalMax;
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }

    // https://learn.microsoft.com/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_button_caps
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeButtonCaps
    {
        public ushort UsagePage; public byte ReportID, IsAlias;
        public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute;
        public ushort ReportCount, Reserved2;
        public fixed uint Reserved[9];
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("hid.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial byte HidD_GetPreparsedData(SafeFileHandle handle, out nint preparsed);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial byte HidD_FreePreparsedData(nint preparsed);
    [LibraryImport("hid.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial byte HidD_GetFeature(SafeFileHandle handle, byte* report, uint length);
    [LibraryImport("hid.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial byte HidD_GetInputReport(SafeFileHandle handle, byte* report, uint length);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int HidP_GetCaps(nint preparsed, out NativeCaps caps);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int HidP_GetValueCaps(int reportType, NativeValueCaps* caps, ref ushort length, nint preparsed);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int HidP_GetButtonCaps(int reportType, NativeButtonCaps* caps, ref ushort length, nint preparsed);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value, nint preparsed, byte* report, uint length);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort* usageList, ref uint usageLength, nint preparsed, byte* report, uint length);
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint HidP_MaxUsageListLength(int reportType, ushort usagePage, nint preparsed);
}
