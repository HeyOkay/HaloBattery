using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// GameSir pads that XInput lists as a wired Xbox 360 pad while their vendor HID collection
// answers a read-only battery query. Clean-room port of the protocol facts in BatteryHub
// (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at commit 1f964ae1: src/drivers/gamesir.cpp,
// src/drivers/gamesir_sapjoy.cpp, gamesir_sapjoy_protocol.{h,cpp} and docs/gamesir_sapjoy.md. No
// BatteryHub code is copied; it is a protocol reference only. Halo has not tested any of these
// pads on hardware.
//
//  * Nova (FF7A, no report id): request 00 01 01 ("device info", GameSir's own client query);
//    the answer starts 01 and byte 18 is the battery. Nova / Nova 2 / Nova 2 Lite: 0..100 percent,
//    FF = charging with no percentage. NOVA VISION and T3XS: bit 7 = charging, low 7 bits =
//    percent. BatteryHub: the Nova query is from two MIT tray apps (GamesirBatteryTray,
//    Gamesir-Nova-2-Lite-Battery-Detection); the NOVA VISION / T3XS bit 7 layout and the Cyclone 3 /
//    N3S query were read out of GameSir's client (BatteryHub issue #2787) and are untested there.
//  * Cyclone 3 / N3S (FF7A): request 00 20 00 04 24 ("BaseInfo"); the answer starts 20 00 23,
//    byte 21 = percent (0..100), byte 22 = 1 while on USB or the dock.
//  * SAPJoy (FFA0, output report 07 / 32 bytes, input report 06 / 64 bytes): GetDeviceInfo
//    07 03 0A 01 zero padded to 32 bytes; the answer is 06 <len> 0A 01 with byte 13 = battery
//    (0..100, FF = charging with no percentage, above 100 clamped to 100 as the vendor app does)
//    and bytes 7..12 the controller's address. BatteryHub confirmed it on a NovaPro (Super Nova)
//    receiver 3537:103E (96 % against the vendor app's 96 %); the NovaPro cable 100E and the
//    Tarantula Pro 1050 are untested there.
// Only these queries are sent. Unsolicited state frames on the same collections (F4 00 ..., gamepad
// reports) are skipped by the header checks.
public sealed class GamesirVendorBatteryReader(IHidTransport hid, IClock? clock = null)
{
    public const ushort Vid = 0x3537;
    public const ushort NovaPage = 0xFF7A, SapjoyPage = 0xFFA0;
    public enum Protocol { Nova, NovaBit7, Cyclone3, Sapjoy }
    public sealed record Model(string Name, Protocol Protocol, string Via);

    private const string Receiver = "2.4 GHz receiver", Cable = "USB cable", Either = "2.4 GHz receiver or USB";
    // The product ids BatteryHub lists for each protocol (gamesir.cpp IsNova / IsNovaBit7 /
    // IsCyclone3, gamesir_sapjoy.cpp's id list).
    private static readonly Dictionary<int, Model> Models = new()
    {
        [0x1098] = new("GameSir Nova", Protocol.Nova, Receiver),          // receiver with a pad linked
        [0x100F] = new("GameSir Nova", Protocol.Nova, Cable),             // Nova 2 Lite on its cable
        [0x1040] = new("GameSir Nova", Protocol.Nova, Receiver),          // Nova Lite 2 receiver (untested in BatteryHub)
        [0x1141] = new("GameSir Nova Vision", Protocol.NovaBit7, Cable),
        [0x10BD] = new("GameSir Nova Vision", Protocol.NovaBit7, Receiver),
        [0x105A] = new("GameSir T3XS", Protocol.NovaBit7, Cable),
        [0x10BE] = new("GameSir T3XS", Protocol.NovaBit7, Receiver),
        [0x10ED] = new("GameSir Cyclone 3", Protocol.Cyclone3, Either),
        [0x10EF] = new("GameSir Cyclone 3", Protocol.Cyclone3, Either),
        [0x10E8] = new("GameSir N3S", Protocol.Cyclone3, Either),
        [0x10E9] = new("GameSir N3S", Protocol.Cyclone3, Either),
        [0x100E] = new("GameSir controller", Protocol.Sapjoy, Cable),     // NovaPro on its cable
        [0x103E] = new("GameSir controller", Protocol.Sapjoy, Receiver),  // NovaPro or Tarantula Pro receiver
        [0x1050] = new("GameSir controller", Protocol.Sapjoy, Receiver),  // Tarantula Pro
    };

    public static bool IsSupported(int pid) => Models.ContainsKey(pid);
    public static Model? ModelFor(int pid) => Models.GetValueOrDefault(pid);

    public static byte[] NovaRequest => [0x00, 0x01, 0x01];
    public static byte[] Cyclone3Request => [0x00, 0x20, 0x00, 0x04, 0x24];
    public static byte[] SapjoyRequest => ControllerHid.Pad([0x07, 0x03, 0x0A, 0x01], 32);

    public const double AnswerTimeout = 0.8;
    private const int ReportSize = 64, ReadSliceMs = 50, MaxReads = 40;
    private readonly Func<double> monotonic = ProviderMonotonic.Resolve(null, clock);

    /// <summary>Nova device-info answer: byte 0 is 01, byte 18 the battery. Returns null for any
    /// other frame or a level outside the documented values.</summary>
    public static ControllerBatteryReading? ParseNova(ReadOnlySpan<byte> frame, Model model)
    {
        if (frame.Length < 19 || frame[0] != 0x01) return null;
        byte value = frame[18];
        if (model.Protocol == Protocol.NovaBit7)
        {
            int level = value & 0x7F;
            return level <= 100 ? new(level, (value & 0x80) != 0, "", model.Name) : null;
        }
        if (value == 0xFF) return new(null, true, "", model.Name);
        return value <= 100 ? new(value, false, "", model.Name) : null;
    }

    /// <summary>Cyclone 3 / N3S BaseInfo answer: 20 00 23, byte 21 percent, byte 22 = 1 on USB.</summary>
    public static ControllerBatteryReading? ParseCyclone3(ReadOnlySpan<byte> frame, Model model) =>
        frame.Length >= 35 && frame[0] == 0x20 && frame[1] == 0x00 && frame[2] == 0x23 && frame[21] <= 100
            ? new(frame[21], frame[22] == 1, "", model.Name) : null;

    /// <summary>SAPJoy GetDeviceInfo answer. The declared length counts itself (report id
    /// excluded), must cover the battery and type bytes and fit in the read.</summary>
    public static ControllerBatteryReading? ParseSapjoy(ReadOnlySpan<byte> frame, string name)
    {
        if (frame.Length < 15 || frame[0] != 0x06 || frame[2] != 0x0A || frame[3] != 0x01) return null;
        if (frame[1] < 14 || frame[1] + 1 > frame.Length) return null;
        byte battery = frame[13];
        string? identity = SapjoyIdentity(frame);
        if (battery == 0xFF) return new(null, true, "", name, Identity: identity);
        return new(Math.Min((int)battery, 100), false, "", name, Identity: identity);
    }

    public static string SapjoyAddress(ReadOnlySpan<byte> frame) => frame.Length >= 13 ? Convert.ToHexString(frame[7..13]) : "";

    /// <summary>The controller address as the pad's identity, so a kept level is only reused for the
    /// pad that reported it. An all-zero or all-FF address names no pad.</summary>
    public static string? SapjoyIdentity(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 13) return null;
        var address = frame[7..13];
        return address.IndexOfAnyExcept((byte)0x00) < 0 || address.IndexOfAnyExcept((byte)0xFF) < 0 ? null : "sapjoy:" + Convert.ToHexString(address);
    }

    /// <summary>Reads the pad behind <paramref name="pid"/> from the collections the caller already
    /// enumerated for vendor 3537; nothing else is enumerated or opened.</summary>
    public ControllerBatteryReading? ReadConnected(IEnumerable<HidDeviceInfo> infos, int pid, List<string> diag)
    {
        if (ModelFor(pid) is not { } model) return null;
        ushort page = model.Protocol == Protocol.Sapjoy ? SapjoyPage : NovaPage;
        var candidates = infos.Where(d => d.VendorId == Vid && d.ProductId == pid && d.UsagePage == page && d.Path is { Length: > 0 }).ToArray();
        if (candidates.Length == 0) { diag.Add($"[GameSir] {pid:x4}: no 0x{page:X4} vendor collection"); return null; }
        foreach (var info in candidates)
            if (Read(info, model, diag) is { } reading) return reading;
        return null;
    }

    private ControllerBatteryReading? Read(HidDeviceInfo info, Model model, List<string> diag)
    {
        string name = model.Protocol == Protocol.Sapjoy && !string.IsNullOrWhiteSpace(info.Product) ? info.Product.Trim() : model.Name;
        byte[] request = model.Protocol switch { Protocol.Cyclone3 => Cyclone3Request, Protocol.Sapjoy => SapjoyRequest, _ => NovaRequest };
        IHidDevice dev;
        try { dev = ControllerHid.Open(hid, info.Path); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add($"[GameSir] {info.ProductId:x4} open: {e.Message}"); return null; }
        using (dev)
        {
            ControllerHid.Drain(dev, ReportSize, 16);
            int sent;
            try { sent = dev.Write(request); }
            catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add($"[GameSir] {info.ProductId:x4} write failed: {e.Message}"); return null; }
            if (sent < 0) { diag.Add($"[GameSir] {info.ProductId:x4} write refused ({sent})"); return null; }
            double deadline = monotonic() + AnswerTimeout;
            // The read count also bounds a clock that stands still.
            for (int reads = 0; reads < MaxReads; reads++)
            {
                int left = (int)((deadline - monotonic()) * 1000);
                if (left < 1) break;
                byte[] frame;
                try { frame = dev.Read(ReportSize, Math.Min(left, ReadSliceMs)); }
                catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add($"[GameSir] {info.ProductId:x4} read failed: {e.Message}"); return null; }
                if (frame.Length == 0) continue;
                var reading = model.Protocol switch
                {
                    Protocol.Cyclone3 => ParseCyclone3(frame, model),
                    Protocol.Sapjoy => ParseSapjoy(frame, name),
                    _ => ParseNova(frame, model),
                };
                if (reading is null) continue;
                string address = model.Protocol == Protocol.Sapjoy ? ", address " + SapjoyAddress(frame) : "";
                diag.Add($"[GameSir] {info.ProductId:x4} {model.Protocol}: {(reading.Level is int l ? l + "%" : "no level")}{(reading.Charging ? ", charging" : "")}{address}");
                return reading;
            }
            diag.Add($"[GameSir] {info.ProductId:x4}: no battery answer within 0.8 s");
            return null;
        }
    }
}
