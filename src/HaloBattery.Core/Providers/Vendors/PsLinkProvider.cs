using System.ComponentModel;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>PlayStation PULSE Explore and PULSE Elite on the PlayStation Link adapter 054C:0ECC
/// (interface 3, usage FF01:0020, 64-byte feature reports). Read-only feature reports:
///     82  link state; byte 1 is 1 while a headset is connected
///     A0  ASCII name of the connected device, from byte 1
///     B0  device status; byte 55 holds the two earbud levels as nibbles
///         (low = left, high = right, each on a 0-15 scale)
/// PULSE Explore publishes the lower earbud; PULSE Elite uses byte 3 of report 82 instead,
/// also on a 0-15 scale. Charging is unknown for both. Other device names are not interpreted.
/// Sources: providers/pslink.py and tests/test_bh_batch4.py (Python #581 b90bf6b8 and
/// b7e2e4f9 "Add Sony PULSE Elite battery reporting"); BatteryHub 1.1.1
/// src/drivers/playstation_link.cpp (GPL-3.0-or-later; protocol reference only) for the
/// Explore; Jprnp/pslink-libusb app/PulseTray/WinUsbDevice.cs (MIT; protocol reference only)
/// for the Elite.</summary>
public sealed class PsLinkProvider : IDeviceProvider
{
    public const ushort Vid = 0x054c, Pid = 0x0ecc;
    public const int ReportLength = 64, LevelsAt = 55;
    public const byte LinkId = 0x82, NameId = 0xa0, StatusId = 0xb0;
    public const string DeviceNameExplore = "PULSE Explore", EliteName = "PULSE Elite";
    public const string Key = "pslink:0ecc", EliteKey = "pslink:0ecc:elite";
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps? caps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (string Key, string Name) lastModel = (Key, DeviceNameExplore);

    /// <param name="caps">Optional read-only report lengths; unknown is accepted as in Python.</param>
    public PsLinkProvider(IHidTransport transport, IGenericHidReportCaps? caps = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.caps = caps;
    }

    public string Name => "pslink";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();

    public static int NibbleToPercent(int nibble) => (nibble * 100 + 7) / 15;

    /// <summary>Approximate percent from a connected Elite's raw 82 report.</summary>
    public static int? ParseEliteLevel(ReadOnlySpan<byte> report)
    {
        if (report.Length < 4 || report[0] != LinkId || report[1] != 1) return null;
        int raw = report[3];
        return raw <= 15 ? NibbleToPercent(raw) : null;
    }

    /// <summary>The report with its id at byte 0, prepending it when the backend dropped it.</summary>
    public static byte[] Feature(ReadOnlySpan<byte> report, byte reportId) =>
        report.Length > 0 && report[0] == reportId ? report.ToArray() : [reportId, .. report];

    /// <summary>The ASCII name from byte 1 up to the first non-printable byte.</summary>
    public static string AsciiName(ReadOnlySpan<byte> report)
    {
        var b = Feature(report, NameId);
        var name = new StringBuilder();
        foreach (byte value in b.AsSpan(1))
        {
            if (value is < 0x20 or >= 0x7f) break;
            name.Append((char)value);
        }
        return name.ToString();
    }

    /// <summary>(left, right) percentages from a B0 status report, or null.</summary>
    public static (int Left, int Right)? ParseLevels(ReadOnlySpan<byte> report)
    {
        var b = Feature(report, StatusId);
        if (b.Length <= LevelsAt || b[0] != StatusId) return null;
        int levels = b[LevelsAt];
        return (NibbleToPercent(levels & 0x0f), NibbleToPercent(levels >> 4));
    }

    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;

    private HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var d in infos)
        {
            if (d.VendorId != Vid || d.ProductId != Pid || d.InterfaceNumber != 3 || d.UsagePage != 0xff01 || d.Usage != 0x0020) continue;
            int feature = caps?.Get(d.Path)?.Feature is int known and > 0 ? known : ReportLength;
            if (feature < ReportLength) continue;
            return d;
        }
        return null;
    }

    private byte[]? Get(IHidDevice dev, byte reportId, bool normalize = true)
    {
        byte[] report;
        try { report = dev.GetFeatureReport(reportId, ReportLength); }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add($"  feature {reportId:x2}: {error.Message}"); return null; }
        if (report.Length == 0) return null;
        return normalize ? Feature(report, reportId) : report;
    }

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear(); cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(Vid); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            var d = Pick(infos);
            if (d is null) return [];
            diagnostics.Add($"[PlayStation Link] pid={Pid:x4} iface={d.InterfaceNumber}");
            IHidDevice dev;
            try { cancellationToken.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open: " + error.Message); return []; }
            try { return Read(dev, cancellationToken); }
            finally { try { dev.Dispose(); } catch (Exception) { } }
        }
        finally { gate.Release(); }
    }

    private IReadOnlyList<DeviceStatus> Read(IHidDevice dev, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var rawLink = Get(dev, LinkId, normalize: false);
        var link = rawLink is null ? null : Feature(rawLink, LinkId);
        if (link is null || link.Length < 2)
        {
            diagnostics.Add("  no link-state report"); return [];
        }
        if (link[1] == 0)
        {
            diagnostics.Add("  adapter present, headset disconnected");
            return [new(lastModel.Key, lastModel.Name, null, false, false, "pslink", Kind: "headset", ChargingKnown: false)];
        }
        token.ThrowIfCancellationRequested();
        var nameReport = Get(dev, NameId);
        if (nameReport is null) return [];
        string model = AsciiName(nameReport);
        diagnostics.Add($"  name: {PythonRepr(model)}");
        if (model == EliteName)
        {
            lastModel = (EliteKey, EliteName);
            var level = ParseEliteLevel(rawLink);
            if (level is null) { diagnostics.Add("  no valid Elite battery level"); return []; }
            diagnostics.Add($"  estimated {level}% ({rawLink![3]}/15)");
            return [new(EliteKey, EliteName, level, Source: "pslink", Kind: "headset", ChargingKnown: false)];
        }
        if (model != DeviceNameExplore)
        {
            diagnostics.Add("  another PlayStation Link device; layout unknown"); return [];
        }
        lastModel = (Key, DeviceNameExplore);
        token.ThrowIfCancellationRequested();
        var status = Get(dev, StatusId);
        if (status is null) return [];
        var levels = ParseLevels(status);
        if (levels is null) { diagnostics.Add("  status: " + ProviderFormatting.Hexdump(status, 8)); return []; }
        var (left, right) = levels.Value;
        diagnostics.Add($"  left {left}%, right {right}% -> {Math.Min(left, right)}%");
        return [new(Key, DeviceNameExplore, Math.Min(left, right), false, true, "pslink", Kind: "headset", ChargingKnown: false)];
    }

    // Python's repr() of a printable-ASCII str (AsciiName stops at the first non-printable byte).
    private static string PythonRepr(string value)
    {
        string escaped = value.Replace("\\", "\\\\");
        return value.Contains('\'') && !value.Contains('"') ? "\"" + escaped + "\"" : "'" + escaped.Replace("'", "\\'") + "'";
    }
}
