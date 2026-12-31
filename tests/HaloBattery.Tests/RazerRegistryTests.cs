using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class RazerRegistryTests
{
    private static readonly HashSet<string> RazerNames = new(StringComparer.Ordinal)
        { "barracuda", "barracuda_x", "razer", "kraken_v4", "blackshark_mtk", "blackshark_v3x" };

    [Fact]
    public void ExactlySevenConcreteProvidersAreAdmittedInPythonOrderWithoutHelperPollers()
    {
        var native = Substitute.For<IHidTransport>();
        var providers = ProviderRegistry.Create(hid: native);
        // Two barracuda_x readers: the Macronix receiver and the YS-Tech receivers (#760).
        Assert.Equal(new[] { "barracuda", "barracuda_x", "barracuda_x", "razer", "kraken_v4", "blackshark_mtk", "blackshark_v3x" },
            providers.Where(provider => RazerNames.Contains(provider.Name)).Select(provider => provider.Name));
        Assert.DoesNotContain(providers, provider => provider.Name is "blackshark" or "blackshark2020" or "blackshark_v3");
        Assert.Contains(providers, provider => provider.Name == "steelseries");
        Assert.Contains(providers, provider => provider.Name == "steelseries_elite");
        Assert.Empty(native.ReceivedCalls());
    }

    [Fact]
    public void StartupDisableNamesExcludeEachConcreteRazerProvider()
    {
        var providers = ProviderRegistry.Create(new() { DisabledProviders = RazerNames }, Substitute.For<IHidTransport>());
        Assert.Equal(new[] { "aula", "aula_f108", "crociris", "xiberia", "scyrox", "semico", "zebronics", "evga", "niceboy", "piao", "airpods", "fastpair", "huawei_buds", "pressplay", "lenovo_m410", "perixx", "ninjutso_sprime", "ninjutso_sprime", "moondrop", "msi", "machenike", "arbiter", "areson", "alienware", "alienware_aw920h", "akg", "endorfy", "evision", "compx", "aula_a7pro", "hecate", "pslink", "audeze", "wlmouse", "wraith", "mchose", "mchose_k99", "mchose_v9", "mchose_v9pro2", "vgn", "maono", "roccat", "roccat", "bluetooth", "xinput", "flydigi", "logitech", "logitech_g435_rtk", "logitech_g325", "logitech_centurion", "logitech_g321", "steelseries", "steelseries_elite", "jbl", "jbl", "jbl", "keychron",
            "nuphy", "darkrim", "atk_extra",
            "pulsar", "dareu", "hyperx", "hyperx_alpha2", "hyperx_cloud3", "hyperx_cloud_core", "hyperx_cloud3s", "playstation", "8bitdo", "nintendo", "shield", "asus", "glorious", "glorious", "gs3075t", "gs3104t", "lamzu_sw", "akko_s9", "gwolves", "lofree", "astro", "corsair", "cherry", "coolermaster", "royal_kludge", "zowie", "dji", "darmoshark", "darmoshark_telink", "lamzu", "lamzu", "lamzu", "io_aurora", "vaxee", "am_infinity", "nzxt", "steam", "inphic", "attackshark_r5", "irocks", "turtlebeach", "urx", "waizowl", "skullcandy", "rapoo", "ajazz", "sony_inzone", "sony_inzone", "sony_h9ii", "atk_nearlink", "fantech", "fantech", "finalmouse", "fractal", "atk_keyboard", "attackshark_x66", "attackshark_r11", "hyperx_alpha_wireless", "jabra", "hyperx_cloud_flight", "hyperx_ngenuity", "hyperx_ngenuity", "hyperx_haste", "monsgeek", "royuan", "royuan", "eweadn", "eweadn", "eweadn_ydx", "mchose_kb", "endgame_we", "endgame_4k", "plantronics", "phone_link", "ninjutso_sora_v3", "redsquare", "delux_m800", "powercolor_am10", "atk_n9", "atk_n9", "atk_n9", "sonix_kb", "ichip", "8bitdo", "dareu", "pmo", "aula", "mchose_kb", "vaxee", "mchose_v9", "mchose_kb", "thunderobot", "sinowealth", "fnatic", "motospeed", "roccat", "hyperx_cloud_flight", "hyperx_alpha_wireless", "eweadn_x87", "epos", "hid_battery" }, providers.Select(provider => provider.Name));
    }

    [Fact]
    public async Task AuthoritativeCfgMgrAbsenceSkipsAllHidApiCallsForRazerCluster()
    {
        var native = Substitute.For<IHidTransport>();
        var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_046d&pid_c547#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        var providers = ProviderRegistry.Create(hid: cache).Where(provider => RazerNames.Contains(provider.Name)).ToArray();
        Assert.Equal(7, providers.Length);
        foreach (IDeviceProvider provider in providers) Assert.Empty(await provider.PollAsync());
        Assert.Empty(native.ReceivedCalls());
        Assert.Equal(7, cache.AbsentSkips);
    }
}

