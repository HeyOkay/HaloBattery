namespace HaloBattery.Core.Providers.Vendors;

// Sole wire/identity authority: immutable providers/turtlebeach.py,
// tests/test_device_pr194_turtlebeach.py and test_release_device_policy.py.
// Named sources: Swarm II capture issue173 packets150(SInf)/616(GSI), reporter
// diagnostics issue173 and PR194 review (fresh token INFERRED, reporter-confirmed);
// PaulRichez issue211 Stealth700 RACE/CoAP captures; confirmed AtlasAir issue310
// e5a43e0 uses SInf/GSI only; Xbox ProII issue401/PR423 shares captured requests.
// PC ProII dock 2287: id from Turt FINDINGS.md @e74a5bf (Swarm II product catalogue: "PC base, Charging Dock")
// and the Diagnostics of a connected dock (FF13:0001 on interface 3). Turt reads GSI 240/250 from it.
// Stealth600X2232 is release-held. Ordinary PollAsync NEVER opens it.
public sealed partial class TurtleBeachProvider
{
    public const ushort VendorId = 0x10f5;
    public const ushort VendorUsagePage = 0xff13;
    public const ushort VendorUsage = 1;
    public const int MessageSize = 62;
    public const byte ReportIdIn = 7;
    public const byte OutReportId = 6;
    public const int RaceCoapClientEnable = 0x9942;
    public const int RaceCoapUsb = 0x9902;
    public const int SinfReads = 10, MaxReads = 16, FreshShortReads = 5, TotalReads = 32, CoapReads = 30;
    public const double PacketDelay = .060, CoapEnablePause = .3, CoapPollDelay = .03, AsleepKeep = 300;
    public const string FamilyKey = "turtlebeach:stealthpro2", Stealth700Key = "turtlebeach:stealth700", AtlasKey = "turtlebeach:atlasair";
    public static IReadOnlyDictionary<ushort, string> Known { get; } = new Dictionary<ushort, string>
    {
        [0x229b] = "Turtle Beach Stealth Pro II",
        [0x229e] = "Turtle Beach Stealth Pro II",
        [0x2285] = "Turtle Beach Stealth Pro II Xbox",
        [0x2287] = "Turtle Beach Stealth Pro II PC",
        [0x2250] = "Turtle Beach Stealth 700 Gen 3",
        [0x2251] = "Turtle Beach Stealth 700 Gen 3",
        [0x2253] = "Turtle Beach Stealth 700 Gen 3 headset",
        // 86c6c7b8: the PC transmitter ("Stealth 700PC Gen 3"); BatteryHub's turtlebeach.cpp shows the
        // same FF13:0001 62-byte collection at interface 3, so the same CoAP tunnel applies.
        [0x2262] = "Turtle Beach Stealth 700 Gen 3 (PC)",
        // #856: the PlayStation transmitter ("Stealth 700P Gen 3"). The reporter's Diagnostics show the same
        // FF13:0001 collection on interface 3 next to a consumer 000C:0001 one. lykosapps/Neap FINDINGS.md
        // @42b514d2 (GPL-3.0, facts only) lists the 700's PC, PlayStation and Xbox versions in Swarm II's
        // catalogue as the same Airoha chip family, so the same CoAP tunnel applies. Level confirmed on hardware
        // there; charging is not reported ("250" stays "0" while it charges).
        [0x226b] = "Turtle Beach Stealth 700 Gen 3 (PlayStation)",
        [0x225e] = "Turtle Beach Atlas Air",
        [0x2232] = "Turtle Beach Stealth 600X Gen 3",
        // #935: a second Stealth 600X Gen 3 transmitter ("Stealth 600X Gen 3", FF13:0001 62-byte collection on
        // interface 3 next to a consumer 000C:0001 one, same layout as 2232). Read with GET /GSI only, the request
        // an owner captured from Swarm II reading the 2232 (krisgfx9/Wireless-Device-Battery-Monitor issue #243,
        // driver src/drivers/turtlebeach.cpp @c46ba832, GPL-3.0, facts only): no SInf, no RACE 0x9942 enable.
        // battery-hub/battery-hub src/main/hid/drivers/audeze.js @b4062f7d records Swarm II's device list putting
        // 223C and 2232 on the same STEALTH_600 plugin (a lead only). Level and charging confirmed on a 223C in #935.
        [0x223c] = "Turtle Beach Stealth 600X Gen 3",
    };
    public static IReadOnlySet<ushort> EnabledPids { get; } = new HashSet<ushort> { 0x229b, 0x229e, 0x2285, 0x2287, 0x2250, 0x2251, 0x2253, 0x2262, 0x226b, 0x225e, 0x223c };
    public static IReadOnlySet<ushort> CoapPids { get; } = new HashSet<ushort> { 0x2250, 0x2251, 0x2253, 0x2262, 0x226b };
    public static IReadOnlySet<ushort> DualPids { get; } = new HashSet<ushort> { 0x225e, 0x2232, 0x223c };
    public static IReadOnlySet<ushort> CoapFallbackPids { get; } = new HashSet<ushort> { 0x2232 };
    // Ids that get only the GSI record ask (and its fresh-token retry), never the SInf opener or the CoAP tunnel.
    public static IReadOnlySet<ushort> GsiOnlyPids { get; } = new HashSet<ushort> { 0x223c };
    // Ids that are only written to on FF13:0001 at ControlInterface (or an unexposed interface number), with no
    // fallback to another FF13 usage or another vendor page. Both reporters' files list FF13:0001 on interface 3
    // next to a consumer 000C:0001 one: the 223C in #935 and the PlayStation transmitter 226B in #856. The Stealth
    // Pro II PC charging dock 2287 (#919) takes the same gate: its owner's Diagnostics list FF13:0001 on interface 3,
    // and no other collection of it was ever written to. The older ids keep their fallbacks.
    public static IReadOnlySet<ushort> ExactCollectionPids { get; } = new HashSet<ushort> { 0x223c, 0x226b, 0x2287 };
    public const int ControlInterface = 3;
    public static IReadOnlyDictionary<ushort, string> DualKeys { get; } = new Dictionary<ushort, string> { [0x225e] = AtlasKey, [0x2232] = "turtlebeach:stealth600x", [0x223c] = "turtlebeach:stealth600x" };
    public static byte[] AskSinf() => Convert.FromHexString("061800055a140002994801c04a0100000000000000610053496e660000000000000000000000000000000000000000000000000000000000000000000000");
    public static byte[] AskGsi() => Convert.FromHexString("061800055a140002994801441404000000000000006100534753490000000000000000000000000000000000000000000000000000000000000000000000");
    public static byte[] AskGsiFresh() => Convert.FromHexString("061800055a140002994801441101000000000000006100534753490000000000000000000000000000000000000000000000000000000000000000000000");
}
