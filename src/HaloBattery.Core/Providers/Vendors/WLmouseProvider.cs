using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Providers.Vendors;

// Source: providers/wlmouse.py; incconutwo/mouse-battery-tray (MIT),
// devices.py lines 80-85, 102-125 and 165-175:
// https://github.com/incconutwo/mouse-battery-tray/blob/main/devices.py#L80-L175
// Owner capture 2026-11-22: 36a7:a881 interface 2 ffff:0000,
// 00 a1 00 02 02 00 83 01 60 00 00 00 = 96%, charging.
// Only the sourced PIDs (KnownName) on ffff:0000 receive this feature query.
public sealed class WLmouseProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IWLmouseReportCaps? reportCaps;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When)? last;
    private string? rememberedName;
    private int silent;
    private (ushort ProductId, int Count)[]? silentSignature;
    private int skipped;
    public const ushort VendorId = 0x36a7;
    public const double AsleepKeepSeconds = 300;
    public const int BackoffFirst = 3, BackoffEvery = 5;
    public string Name => "wlmouse";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public WLmouseProvider(IHidTransport transport, IClock? clock = null, IWLmouseReportCaps? reportCaps = null)
    {
        this.transport = transport;
        this.clock = clock ?? new SystemClock();
        // hidapi exposes no opened-handle caps. Keep the optional Windows metadata
        // adaptation local to this provider; injected transports remain deterministic.
        this.reportCaps = reportCaps ?? (transport is HidApiNative or HidEnumerationCache ? new WLmouseWindowsReportCaps() : null);
    }

    private static string? KnownName(ushort pid) => pid switch
    {
        0xa887 => "WLmouse Beast X",
        0xa868 => "WLmouse Beast X Mini Pro",
        0xa880 or 0xa881 => "WLmouse Beast X Max",
        // #603: 8K receiver, 1.17 diagnostics (providers/wlmouse.py KNOWN).
        0xa878 => "WLmouse Sword X 8K",
        // #638: BatteryHub wlmouse.cpp table (providers/wlmouse.py KNOWN).
        0xa856 => "WLmouse Beast X V2",
        0xa860 or 0xa861 => "WLmouse Beast G",
        // #720: WL MOUSE HUB 1.0.47 model table (gm.wlmouse.gg/Config/env-models.json,
        // "BEAST X PRO": PIDWireless4K8K A870, PIDWired A871), the same entry shape as
        // the confirmed BEAST MAX and SWORD X. #720's diagnostics: A870 has ffff:0000 on
        // interface 2 and no heartbeat, so it showed nothing while it was unlisted.
        0xa870 or 0xa871 => "WLmouse Beast X Pro",
        // BatteryHub 1.1.4 src/drivers/wlmouse.cpp kModels @ 1f964ae1 (krisgfx9/Wireless-Device-
        // Battery-Monitor, GPL-3.0; clean-room port, protocol reference only): the same 0x83
        // feature query on ffff:0000. Beast X 8K receiver A883 verified there (mouse-gauge), the
        // Beast X Mini Pro cable A869 tested by an owner (BatteryHub issue #342), the Beast X
        // Pro cable seen charging; the rest are untested there.
        0xa879 => "WLmouse Sword X 8K",
        0xa883 or 0xa884 => "WLmouse Beast X 8K",
        0xa869 => "WLmouse Beast X Mini Pro",
        0xa885 or 0xa886 => "WLmouse Beast X Mini",
        // #881: WL MOUSE HUB's env-models.json lists A866 (PIDWireless4K8K) and A867 (PIDWired) as
        // the BEAST MIAO; its owner confirmed the level on the receiver and charging on the cable.
        0xa866 or 0xa867 => "WLmouse Beast Miao",
        _ => null
    };

    /// <summary>qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT; facts only, ids
    /// from WL MOUSE HUB's Config/env-models.json, untested there): more ids that take the same 0x83
    /// feature query on ffff:0000. Unlike the ids above, which share the one "wlmouse" icon (and its
    /// cable-wins rule, pinned by the recorded Python tests), each of these has its own icon
    /// (wlmouse:36a7&lt;pid&gt;) and its own asleep hold: every one is asked, and no cable folds into a
    /// receiver. The Huan and the Huan M share one 8K receiver (A863); which of the two cables is
    /// which model isn't known, so both get both names. The 1K receiver A882 stays out: the recorded
    /// Python tests use it as the unlisted id that must get no feature query.</summary>
    public static IReadOnlyDictionary<ushort, string> OwnIconIds { get; } = new Dictionary<ushort, string>
    {
        [0xa857] = "WLmouse Beast X V2 (wired)",
        [0xa863] = "WLmouse Huan / Huan M (receiver)", [0xa864] = "WLmouse Huan / Huan M (wired)", [0xa859] = "WLmouse Huan / Huan M (wired)",
        [0xa872] = "WLmouse Strider (receiver)", [0xa873] = "WLmouse Strider (wired)",
        [0xa874] = "WLmouse Ying (receiver)", [0xa875] = "WLmouse Ying (wired)",
    };
    public static string KeyFor(ushort pid) => $"wlmouse:36a7{pid:x4}";
    private readonly Dictionary<ushort, (int Level, bool Charging, double When)> ownLast = [];

    public static bool IsFeatureCollection(ushort pid, int? usagePage, int? usage) =>
        (KnownName(pid) is not null || OwnIconIds.ContainsKey(pid)) && usagePage == 0xffff && usage == 0;

    // providers/wlmouse.py RECEIVERS (a mouse on the cable has its own PID).
    public static bool IsReceiver(ushort pid, IReadOnlyList<HidDeviceInfo> ifaces) =>
        (ifaces.Count != 0 && (ifaces[0].Product ?? "").Contains("RECEIVER", StringComparison.OrdinalIgnoreCase)) || pid is 0xa887 or 0xa868 or 0xa880 or 0xa878 or 0xa856 or 0xa860
        // BatteryHub wlmouse.cpp receivers (A870 Beast X Pro, A883 Beast X 8K, A885 Beast X Mini).
        or 0xa870 or 0xa883 or 0xa885;

    // Only the documented shared-icon pairs (see KnownName and docs/protocols.md).
    // A valid wired sample can precede the firmware's charging bit by seconds.
    private static bool IsCableFor(ushort cable, ushort receiver) => (cable, receiver) is
        (0xa881, 0xa880) or (0xa861, 0xa860) or (0xa871, 0xa870) or (0xa879, 0xa878) or
        (0xa884, 0xa883) or (0xa869, 0xa868) or (0xa886, 0xa885);

    public static byte[] BuildQuery()
    {
        // ID 0, then Python QUERY (00 00 02 02 00 83), then 58 zeroes.
        var report = new byte[65];
        report[3] = 2;
        report[4] = 2;
        report[6] = 0x83;
        return report;
    }

    public static (int Level, bool Charging)? ParseFeature(ReadOnlySpan<byte> response)
    {
        for (var index = 5; index < response.Length - 2; index++)
            if (response[index] == 0x83 && response[index - 1] == 0 && response[index - 2] == 2 &&
                response[index - 5] is 0xa1 or 0xa2 && response[index + 2] <= 100)
                return (response[index + 2], response[index + 1] != 0);
        return null;
    }

    public static (int Level, bool Charging)? ParseHeartbeat(ReadOnlySpan<byte> data)
    {
        for (var offset = 0; offset <= 1; offset++)
            if (data.Length >= offset + 4 && data[offset] == 3 && data[offset + 1] == 0 && data[offset + 2] <= 100)
                return (data[offset + 2], data[offset + 3] != 0);
        return null;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            cancellationToken.ThrowIfCancellationRequested();
            // BatteryTray ids (OwnIconIds) first, each on its own icon; the rest below is unchanged.
            var own = await PollOwnIconsAsync(infos, cancellationToken).ConfigureAwait(false);
            infos = infos.Where(info => !OwnIconIds.ContainsKey(info.ProductId)).ToArray();
            if (infos.Count == 0) return own;

            // GroupBy and OrderBy are stable: equal receiver priority preserves
            // Python's insertion order, including the first charging reading.
            var groups = infos.GroupBy(info => info.ProductId).Select(group => (ProductId: group.Key, Ifaces: group.ToArray())).ToArray();
            var signature = groups.OrderBy(group => group.ProductId).Select(group => (group.ProductId, Count: group.Ifaces.Length)).ToArray();
            var fresh = last is { } cached && clock.UnixSeconds - cached.When < AsleepKeepSeconds;
            if (!fresh && silent >= BackoffFirst)
            {
                if (silentSignature is not null && silentSignature.SequenceEqual(signature) && skipped < BackoffEvery - 1)
                {
                    skipped++;
                    diagnostics.Add($"[WLmouse] silent for {silent} poll(s); next walk in up to {BackoffEvery - skipped} poll(s)");
                    return own;
                }
                skipped = 0;
            }

            var readings = new List<(int Level, bool Charging, ushort ProductId)>();
            foreach (var group in groups.OrderBy(group => IsReceiver(group.ProductId, group.Ifaces)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (readings.Count != 0 && IsReceiver(group.ProductId, group.Ifaces) &&
                    (readings[0].Charging || readings.Any(r => IsCableFor(r.ProductId, group.ProductId))))
                {
                    diagnostics.Add($"[WLmouse] pid={group.ProductId:x4}: mouse is on the cable, skipping the receiver");
                    continue;
                }
                var product = (group.Ifaces[0].Product ?? "").Trim();
                if (KnownName(group.ProductId) is { } known) rememberedName = known;
                else if (string.IsNullOrEmpty(rememberedName) && product.Length != 0)
                    rememberedName = product.Contains("wl", StringComparison.OrdinalIgnoreCase) ? product : "WLmouse " + product;
                diagnostics.Add($"[WLmouse] pid={group.ProductId:x4} product='{product}'");
                if (await ReadGroupAsync(group.Ifaces, cancellationToken).ConfigureAwait(false) is { } reading)
                    readings.Add((reading.Level, reading.Charging, group.ProductId));
            }
            cancellationToken.ThrowIfCancellationRequested();
            var name = rememberedName ?? "WLmouse";
            if (readings.Count != 0)
            {
                var reading = readings.OrderBy(value => !value.Charging).First();
                diagnostics.Add($"  -> using pid={reading.ProductId:x4}: {reading.Level}%{(reading.Charging ? " (charging)" : "")}");
                last = (reading.Level, reading.Charging, clock.UnixSeconds);
                silent = 0;
                silentSignature = null;
                skipped = 0;
                return [new("wlmouse", name, reading.Level, reading.Charging, true, Name), .. own];
            }
            silent++;
            silentSignature = signature;
            if (last is { } stale && clock.UnixSeconds - stale.When < AsleepKeepSeconds)
                return [new("wlmouse", name, stale.Level, stale.Charging, false, Name), .. own];
            return own;
        }
        finally { pollGate.Release(); }
    }

    // One status per present OwnIconIds id: its feature reading, or its last one greyed as asleep
    // for AsleepKeepSeconds. An id that is no longer enumerated forgets its reading. The kept
    // readings are replaced only after every id was asked, so a cancelled poll changes nothing.
    private async Task<IReadOnlyList<DeviceStatus>> PollOwnIconsAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken)
    {
        var result = new List<DeviceStatus>(); var kept = new Dictionary<ushort, (int Level, bool Charging, double When)>();
        foreach (var group in infos.Where(info => OwnIconIds.ContainsKey(info.ProductId)).GroupBy(info => info.ProductId).OrderBy(group => group.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = OwnIconIds[group.Key];
            diagnostics.Add($"[WLmouse] pid={group.Key:x4} product='{(group.First().Product ?? "").Trim()}' (own icon)");
            (int Level, bool Charging)? reading = null;
            foreach (var info in group.Where(info => IsFeatureCollection(info.ProductId, info.UsagePage, info.Usage)))
            {
                diagnostics.Add($"  iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
                if ((reading = await ReadFeatureAsync(info.Path, cancellationToken).ConfigureAwait(false)) is not null) break;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (reading is { } r)
            {
                kept[group.Key] = (r.Level, r.Charging, clock.UnixSeconds);
                result.Add(new(KeyFor(group.Key), name, r.Level, r.Charging, true, Name, Kind: "mouse"));
            }
            else if (ownLast.TryGetValue(group.Key, out var old) && clock.UnixSeconds - old.When < AsleepKeepSeconds)
            {
                kept[group.Key] = old;
                result.Add(new(KeyFor(group.Key), name, old.Level, false, false, Name, Kind: "mouse", Asleep: true));
            }
        }
        ownLast.Clear(); foreach (var (pid, value) in kept) ownLast[pid] = value;
        return result;
    }

    public async Task<(int Level, bool Charging)?> ReadGroupAsync(IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken cancellationToken = default)
    {
        foreach (var info in ifaces.Where(info => IsFeatureCollection(info.ProductId, info.UsagePage, info.Usage)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            diagnostics.Add($"  iface={info.InterfaceNumber} usage={info.UsagePage:x4}:{info.Usage:x4}");
            if (await ReadFeatureAsync(info.Path, cancellationToken).ConfigureAwait(false) is { } reading) return reading;
        }
        var listen = ifaces.Where(info => info.UsagePage >= 0xff00).Take(2).ToArray();
        foreach (var info in listen)
            if (await ReadPassiveAsync(info.Path, 2.0 / Math.Max(1, listen.Length), cancellationToken).ConfigureAwait(false) is { } reading) return reading;
        return null;
    }

    public async Task<(int Level, bool Charging)?> ReadFeatureAsync(byte[] path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    open: " + error.Message); return null; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var caps = ReportLengths(device, path);
            cancellationToken.ThrowIfCancellationRequested();
            int[] lengths = caps?.Feature == 65 ? [65] : [65, 64];
            try { device.SendFeatureReport(BuildQuery()); }
            catch (Exception error) when (VendorHid.IsIo(error)) { diagnostics.Add("    send: " + error.Message); }
            for (var attempt = 0; attempt < 15; attempt++)
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
                foreach (var length in lengths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    byte[] response;
                    try { response = device.GetFeatureReport(0, length); }
                    catch (Exception error) when (VendorHid.IsIo(error)) { continue; }
                    cancellationToken.ThrowIfCancellationRequested();
                    if (ParseFeature(response) is { } reading)
                    {
                        diagnostics.Add("    reply: " + VendorHid.Hex(response, 12));
                        return reading;
                    }
                }
            }
            diagnostics.Add("    no reply to request 0x83");
            return null;
        }
        finally { Close(device); }
    }

    public async Task<(int Level, bool Charging)?> ReadPassiveAsync(byte[] path, double seconds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IHidDevice? device = null;
        try
        {
            device = transport.OpenPath(path);
            cancellationToken.ThrowIfCancellationRequested();
            var caps = ReportLengths(device, path);
            cancellationToken.ThrowIfCancellationRequested();
            if (caps?.Input == 0)
            {
                diagnostics.Add("    passive read skipped: collection has no input reports");
                return null;
            }
            device.SetNonBlocking(true);
            var deadline = clock.UnixSeconds + seconds;
            while (clock.UnixSeconds < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] data;
                try { data = device.Read(64, 0); }
                catch (Exception error) when (VendorHid.IsIo(error)) { break; }
                cancellationToken.ThrowIfCancellationRequested();
                if (ParseHeartbeat(data) is { } reading)
                {
                    diagnostics.Add("    heartbeat: " + VendorHid.Hex(data, 8));
                    return reading;
                }
                await clock.DelayAsync(TimeSpan.FromMilliseconds(20), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (VendorHid.IsIo(error)) { return null; }
        finally { if (device is not null) Close(device); }
        return null;
    }

    private HidReportLengths? ReportLengths(IHidDevice device, byte[] path)
    {
        var lengths = device.GetReportLengths();
        if (lengths is not null || reportCaps is null) return lengths;
        try { return reportCaps.GetReportLengths(path); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Metadata unavailable is the legacy Python backend, never evidence
            // that a short feature report or an input report is supported.
            diagnostics.Add("    report lengths unavailable: " + error.Message);
            return null;
        }
    }

    private void Close(IHidDevice device)
    {
        try { device.Dispose(); }
        catch (Exception error) { diagnostics.Add("    close: " + error.Message); }
    }
}

// Optional typed metadata boundary, not a second data transport. Called only
// after the sourced candidate has successfully opened through IHidTransport.
public interface IWLmouseReportCaps
{
    HidReportLengths? GetReportLengths(byte[] path);
}

public sealed unsafe partial class WLmouseWindowsReportCaps : IWLmouseReportCaps
{
    // Same HIDP_CAPS layout/API as halo/hid_transport.py MetadataApi, without
    // HidD_SetNumInputBuffers (this handle is exclusively for read-only metadata).
    // https://learn.microsoft.com/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps
    // https://learn.microsoft.com/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getpreparseddata
    // https://learn.microsoft.com/windows-hardware/drivers/hid/opening-hid-collections
    public HidReportLengths? GetReportLengths(byte[] path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length is 0 or > 32767 || Array.IndexOf(path, (byte)0) >= 0)
            throw new ArgumentException("Invalid HID path.", nameof(path));
        var text = new UTF8Encoding(false, true).GetString(path);
        // DesiredAccess 0 permits collection metadata without read/write access;
        // share READ|WRITE, OPEN_EXISTING. Never borrow hidapi's internal handle.
        using var handle = CreateFile(text, 0, 3, 0, 3, 0, 0);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        nint preparsed = 0;
        try
        {
            if (HidD_GetPreparsedData(handle, out preparsed) == 0 || preparsed == 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (HidP_GetCaps(preparsed, out var caps) != 0x110000)
                throw new IOException("HidP_GetCaps failed.");
            return new(caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength);
        }
        finally { if (preparsed != 0) HidD_FreePreparsedData(preparsed); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Caps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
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
    [LibraryImport("hid.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int HidP_GetCaps(nint preparsed, out Caps caps);
}
