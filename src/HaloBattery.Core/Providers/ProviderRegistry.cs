using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Earbuds;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers;

public sealed record ProviderRegistryOptions
{
    public bool BluetoothEnabled { get; init; } = true;
    public bool PlayStationFullMode { get; init; }
    public IReadOnlySet<string> DisabledProviders { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    /// <summary>Halo's data folder (ProfileResolver's, so portable mode and profiles apply). Readers that keep a
    /// small state file across restarts (the Perixx PERIBOARD's last level, #866) write it there; null keeps that
    /// state in memory only. Construction never touches it.</summary>
    public string? DataDirectory { get; init; }
}

/// <summary>Explicit admitted providers, in the relative order of providers/__init__.py.
/// Vendor controller readers are helpers owned by ControllerProvider; FlydigiProvider polls the
/// FlyDigi one directly only while no XInput slot is connected (#614).
/// Construction performs no enumeration, polling, file access or reflection scanning.</summary>
public static class ProviderRegistry
{
    public static IReadOnlyList<string> AdmittedNames { get; } = Array.AsReadOnly(new[]
        { "aula", "aula_f108", "crociris", "xiberia", "scyrox", "semico", "zebronics", "evga", "niceboy", "piao", "airpods", "fastpair", "huawei_buds", "pressplay", "lenovo_m410", "perixx", "ninjutso_sprime", "ninjutso_sprime", "moondrop", "msi", "machenike", "arbiter", "areson", "alienware", "alienware_aw920h", "akg", "endorfy", "evision", "compx", "aula_a7pro", "hecate", "pslink", "barracuda", "barracuda_x", "barracuda_x", "audeze", "razer", "wlmouse", "wraith", "mchose", "mchose_k99", "mchose_v9", "mchose_v9pro2", "vgn", "maono", "roccat", "roccat", "bluetooth", "xinput", "flydigi", "logitech", "logitech_g435_rtk", "logitech_g325", "logitech_centurion", "logitech_g321", "steelseries", "steelseries_elite", "jbl", "jbl", "jbl", "keychron",
          "nuphy", "darkrim", "atk_extra",
          "pulsar", "dareu", "hyperx", "hyperx_alpha2", "hyperx_cloud3", "hyperx_cloud_core", "hyperx_cloud3s", "playstation", "8bitdo", "nintendo", "shield", "asus", "glorious", "glorious", "gs3075t", "gs3104t", "lamzu_sw", "akko_s9", "gwolves", "lofree", "astro", "corsair", "kraken_v4", "cherry", "coolermaster", "royal_kludge", "zowie", "dji", "darmoshark", "darmoshark_telink", "lamzu", "lamzu", "lamzu", "io_aurora", "vaxee", "am_infinity", "blackshark_mtk", "nzxt", "steam", "inphic", "attackshark_r5", "irocks", "turtlebeach", "urx", "waizowl", "skullcandy", "rapoo", "ajazz", "sony_inzone", "sony_inzone", "sony_h9ii", "atk_nearlink", "fantech", "fantech", "finalmouse", "fractal", "atk_keyboard", "attackshark_x66", "attackshark_r11", "hyperx_alpha_wireless", "jabra", "hyperx_cloud_flight", "hyperx_ngenuity", "hyperx_ngenuity", "hyperx_haste", "monsgeek", "royuan", "royuan", "eweadn", "eweadn", "eweadn_ydx", "mchose_kb", "endgame_we", "endgame_4k", "plantronics", "phone_link", "blackshark_v3x", "ninjutso_sora_v3", "redsquare", "delux_m800", "powercolor_am10", "atk_n9", "atk_n9", "atk_n9", "sonix_kb", "ichip", "8bitdo", "dareu", "pmo", "aula", "mchose_kb", "vaxee", "mchose_v9", "mchose_kb", "thunderobot", "sinowealth", "fnatic", "motospeed", "roccat", "hyperx_cloud_flight", "hyperx_alpha_wireless", "eweadn_x87", "epos", "hid_battery" });

    public static IReadOnlyList<IDeviceProvider> Create(
        ProviderRegistryOptions? options = null, IHidTransport? hid = null, IClock? clock = null,
        IBluetoothSnapshotSource? bluetooth = null, IControllerSnapshotSource? controllers = null,
        Func<PhoneLinkSnapshot?>? phones = null)
    {
        options ??= new();
        var sharedHid = hid is HidEnumerationCache ? hid : new HidEnumerationCache(hid, clock: clock);
        var hyperXSessions = NativeHyperXSessionFactory.FromTransport(hid);
        // The Bluetooth reader publishes which devices are connected here; the HUAWEI FreeBuds
        // reader contacts only those (#663), and the AirPods reader shows only models connected
        // here. One monotonic time source for all three.
        var monotonic = ProviderMonotonic.Resolve(null, clock);
        var connectedBluetooth = new ConnectedBluetoothDevices(monotonic);
        List<IDeviceProvider> providers = [];
        void Admit(IDeviceProvider provider) { if (!options.DisabledProviders.Contains(provider.Name)) providers.Add(provider); }
        Admit(new GenericHidProtocolProvider("aula", sharedHid, clock));
        Admit(new AulaF108Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new CrocirisProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new XiberiaProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new ScyroxProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new SemicoProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GenericHidProtocolProvider("zebronics", sharedHid, clock));
        Admit(new EvgaProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new NiceboyProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new PiaoProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        // Experimental earbud readers (#40), off until turned on (ProviderPolicy.OptIn): they share
        // one passive Bluetooth LE advertisement watcher, which runs only while one of them is on.
        // AirPods advertisements count only while AirPods of that model are connected to this PC.
        Admit(new AirPodsProvider(monotonicSeconds: monotonic, connected: connectedBluetooth));
        Admit(new FastPairProvider());
        // Experimental, off until turned on (#663): asks the user's own connected FreeBuds for their
        // battery over Huawei's RFCOMM channel, at most once every 5 minutes.
        Admit(new HuaweiBudsProvider(connectedBluetooth, monotonicSeconds: monotonic));
        Admit(new GenericHidProtocolProvider("pressplay", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("lenovo_m410", sharedHid, clock));
        // #866: listens for the PERIBOARD-835 II's own level reports on its receiver; sends nothing.
        Admit(new PerixxProvider(sharedHid, clock, options.DataDirectory));
        Admit(new GenericHidProtocolProvider("ninjutso_sprime", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("ninjutso_ten", sharedHid, clock));
        Admit(new MoondropProvider(sharedHid, clock));
        Admit(new MsiProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("machenike", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("arbiter", sharedHid, clock));
        Admit(new AresonProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GenericHidProtocolProvider("alienware", sharedHid, clock));
        Admit(new AlienwareAw920hProvider(sharedHid, clock, hyperXSessions));
        Admit(new AkgProvider(sharedHid, clock, hyperXSessions));
        Admit(new EndorfyProvider(sharedHid, clock));
        Admit(new EvisionProvider(sharedHid, clock));
        Admit(new CompxMiceProvider(sharedHid, clock));
        Admit(new AulaA7ProProvider(sharedHid, clock));
        Admit(new HecateProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new PsLinkProvider(sharedHid));
        Admit(new BarracudaProvider(sharedHid, clock));
        Admit(new BarracudaXProvider(sharedHid, clock, listen: true));
        Admit(new BarracudaXYsTechProvider(sharedHid, clock, hyperXSessions));
        Admit(new AudezeProvider(sharedHid, clock, NativeTurtleBeachSessionFactory.FromTransport(hid)));
        Admit(new RazerProvider(sharedHid, clock));
        Admit(new WLmouseProvider(sharedHid, clock));
        Admit(new WraithProvider(sharedHid, clock));
        Admit(new MchoseProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new MchoseK99Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new MchoseV9Provider(sharedHid, clock));
        Admit(new MchoseV9Pro2Provider(sharedHid));
        Admit(new VgnProvider(sharedHid));
        Admit(new MaonoProvider(sharedHid, clock));
        Admit(new RoccatProvider(sharedHid, clock));
        // #856: the Kone XP Air on its 2.4 GHz dongle; shares the ROCCAT Settings toggle.
        Admit(new RoccatKoneXpAirProvider(sharedHid, clock));
        if (options.BluetoothEnabled) Admit(new BluetoothPnpProvider(bluetooth, clock, connectedBluetooth));
        Admit(new ControllerProvider(controllers, sharedHid, clock));
        Admit(new FlydigiProvider(sharedHid, clock));
        Admit(new LogitechProvider(sharedHid, clock));
        Admit(new LogitechG435RtkProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("logitech_g325", sharedHid, clock));
        Admit(new LogitechCenturionProvider(sharedHid, clock));
        Admit(new LogitechG321Provider(sharedHid, clock));
        Admit(new SteelSeriesProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative, sessions: hyperXSessions));
        Admit(new SteelSeriesEliteProvider(sharedHid, clock));
        // Python --probe explicitly listens for ten seconds; ordinary Watch starts immediately.
        Admit(new JblProvider(sharedHid, clock, listenFirst: Environment.GetCommandLineArgs().Contains("--probe", StringComparer.Ordinal) ? JblProvider.ProbeListenSeconds : 0));
        Admit(new GenericHidProtocolProvider("jbl_hidv3", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("jbl_quantum350", sharedHid, clock));
        Admit(new KeychronProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new NuphyProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new DarkrimProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new AtkExtraProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new PulsarProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new DareuProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new HyperXProvider(sharedHid, clock, hyperXSessions));
        Admit(new GenericHidProtocolProvider("hyperx_alpha2", sharedHid, clock));
        Admit(new HyperXCloud3Provider(sharedHid, clock, hyperXSessions));
        Admit(new HyperXCloudCoreProvider(sharedHid, clock, hyperXSessions));
        Admit(new HyperXCloud3SProvider(sharedHid, clock, hyperXSessions));
        Admit(new PlayStationProvider(sharedHid, clock, options.PlayStationFullMode));
        Admit(new EightBitDoProvider(sharedHid, clock));
        Admit(new NintendoProvider(sharedHid, clock));
        Admit(new ShieldProvider(sharedHid, clock));
        Admit(new AsusProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GloriousProvider(sharedHid, clock));
        Admit(new GloriousModelI2Provider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("gs3075t", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("gs3104t", sharedHid, clock));
        Admit(new LamzuSwProvider(sharedHid, clock));
        Admit(new AkkoS9Provider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("gwolves", sharedHid, clock));
        Admit(new LofreeProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative, hyzenWaitsForTyping: true));
        Admit(new GenericHidProtocolProvider("astro", sharedHid, clock));
        // The real GUI uses the default native backend; headless ProbeRunner passes
        // HidApiNative explicitly. Preserve Python's native write -1 convention
        // locally to Corsair without changing the shared transport or assuming
        // the backend hidden inside a caller-supplied cache.
        Admit(new CorsairProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new KrakenV4Provider(sharedHid, clock));
        Admit(new CherryProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GenericHidProtocolProvider("coolermaster", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("royal_kludge", sharedHid, clock));
        Admit(new ZowieProvider(sharedHid, clock));
        Admit(new DjiProvider(sharedHid, clock, sessions: NativeDjiUsbSessionFactory.FromTransport(hid)));
        Admit(new DarmosharkProvider(sharedHid, clock));
        Admit(new DarmosharkTelinkProvider(sharedHid, clock));
        Admit(new LamzuAtlantisProvider(sharedHid, clock));
        Admit(new LamzuProvider(sharedHid, clock));
        Admit(new LamzuDongleV2Provider(sharedHid, clock));
        Admit(new IoAuroraProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("vaxee", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("am_infinity", sharedHid, clock));
        Admit(new BlackSharkMtkProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("nzxt", sharedHid, clock));
        Admit(new SteamProvider(sharedHid, clock));
        Admit(new InphicProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("attackshark_r5", sharedHid, clock));
        Admit(new IRocksProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new TurtleBeachProvider(sharedHid, clock, sessions: NativeTurtleBeachSessionFactory.FromTransport(hid)));
        Admit(new GenericHidProtocolProvider("urx", sharedHid, clock));
        Admit(new WaizowlProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new SkullcandyProvider(sharedHid, clock, sessions: NativeSkullcandySessionFactory.FromTransport(hid)));
        Admit(new RapooProvider(sharedHid, clock));
        Admit(new AjazzProvider(sharedHid, clock));
        Admit(new SonyInzoneProvider(sharedHid, clock, serial: SonyInzoneSerialTransport.FromTransport(hid), nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new SonyInzoneMouseProvider(sharedHid, clock));
        Admit(new SonyH9IIProvider(sharedHid, clock));
        Admit(new AtkNearlinkProvider(sharedHid, clock));
        Admit(new FantechProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GenericHidProtocolProvider("fantech_raigor", sharedHid, clock));
        Admit(new FinalmouseProvider(sharedHid, clock));
        Admit(new FractalProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new AtkKeyboardProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new AttackSharkX66Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new AttackSharkR11Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GenericHidProtocolProvider("hyperx_alpha_wireless", sharedHid, clock));
        Admit(new JabraProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new GenericHidProtocolProvider("hyperx_cloud_flight", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("hyperx_ngenuity", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("hyperx_dart", sharedHid, clock));
        Admit(new HyperXHasteProvider(sharedHid, clock));
        Admit(new MonsgeekProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new RoyuanProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new RongyuanReceiverProvider(sharedHid, clock));
        Admit(new EweadnProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("eweadn_beiying", sharedHid, clock));
        Admit(new EweadnYdxProvider(sharedHid, clock));
        Admit(new MchoseKbProvider(sharedHid, clock));
        Admit(new EndgameWeProvider(sharedHid, clock));
        Admit(new Endgame4kProvider(sharedHid, clock));
        Admit(new PlantronicsProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new PhoneLinkProvider(phones, clock));
        Admit(new BlackSharkV3XProvider(sharedHid, clock));
        Admit(new GenericHidProtocolProvider("ninjutso_sora_v3", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("redsquare", sharedHid, clock));
        Admit(new DeluxM800Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new PowerColorAm10Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new AtkN9Provider(AtkN9SerialTransport.FromTransport(hid), clock));
        // N9 Pro cable and N9 Ultra (BatteryHub atk_serial.cpp): same family and Settings toggle
        Admit(new AtkN9Provider(AtkN9SerialTransport.FromTransport(hid), clock, models: AtkN9Provider.ExtraModels));
        // ATK N9 V2 dongles (BatteryHub hub_5565_headsets.cpp): HID, same family and Settings toggle
        Admit(new AtkN9V2Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        // BatteryHub keyboard ports (bh/keyboards): readers for ids no reader above claims.
        Admit(new SonixDongleProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new IchipKeyboardProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new EightBitDoRetro87Provider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new DareuKeyboardProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new PmoHubProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new AulaHeroProvider(sharedHid, clock, nativeWriteErrorsAsNegative: hid is null or HidApiNative));
        Admit(new MchoseKbAppleProvider(sharedHid, clock));
        // Pulsar eS Xlite / eS X2 (#794): the VAXEE exchange on vendor 0x3710 ids, in its own
        // definition so the VAXEE reader's 3057 enumeration stays unchanged; it shares the
        // "vaxee" Settings toggle through the definition's providerName.
        Admit(new GenericHidProtocolProvider("pulsar_es", sharedHid, clock));
        // FIFINE HT6 (3142:00C3): the MCHOSE X9's 55 65 01 status read, under the MCHOSE V9 Pro headset toggle; a class of
        // its own so the V9 Pro reader's pinned enumeration stays unchanged (BatteryTray port, bt/headsets).
        Admit(new FifineHt6Provider(sharedHid, clock));
        // VGN / iLovBee receivers on the same BY frame (BatteryTray aula_mchose.rs): same family and Settings toggle
        Admit(new MchoseKbVgnProvider(sharedHid, clock));
        // last (halo_battery.pyw make_providers): the fallback for devices no vendor driver above can read
        Admit(new GenericHidProtocolProvider("thunderobot", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("sinowealth", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("fnatic", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("motospeed", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("roccat_kone", sharedHid, clock));
        // Sibling definitions under another USB vendor id, sharing their family's toggle (bt/headsets): HP-era Cloud
        // Flight 03F0:0E90 and Kingston-era Cloud Alpha Wireless 0951:1743 / 1765.
        Admit(new GenericHidProtocolProvider("hyperx_cloud_flight_hp", sharedHid, clock));
        Admit(new GenericHidProtocolProvider("hyperx_alpha_kingston", sharedHid, clock));
        // #816: EWEADN X87 on the shared Sonix receiver 0C45:FEFE ("2.4G Dongle"), Huafenda status read.
        Admit(new GenericHidProtocolProvider("eweadn_x87", sharedHid, clock));
        // #854: EPOS | Sennheiser GSP 670 on its GSA 70 dongle (epos.json), its own family.
        Admit(new GenericHidProtocolProvider("epos", sharedHid, clock));
        Admit(new HidBatteryProvider(sharedHid));
        return providers.AsReadOnly();
    }
}
