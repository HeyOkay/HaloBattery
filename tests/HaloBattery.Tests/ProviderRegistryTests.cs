using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Config;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using NSubstitute;
using System.Text.Json.Nodes;

namespace HaloBattery.Tests;

public sealed class ProviderRegistryTests
{
    [Fact]
    public void TheFullRegistryStartsThePollingCoordinator()
    {
        // The #730/#784/#792/#794 test builds registered 129 readers and the coordinator then
        // threw "At most 128 distinct provider instances" at startup, before any window or
        // tray icon. Build the coordinator from the whole registry, as TrayApplication does.
        var providers = ProviderRegistry.Create(new() { BluetoothEnabled = true }, Substitute.For<IHidTransport>(),
            bluetooth: Substitute.For<IBluetoothSnapshotSource>(), controllers: Substitute.For<IControllerSnapshotSource>(),
            phones: () => throw new InvalidOperationException("must remain lazy"));
        Assert.True(providers.Count > 128, $"only {providers.Count} providers");
        using var polling = new PollingCoordinator(providers.Select(provider => new PollRegistration(provider, TimeSpan.FromSeconds(15))).ToArray());
    }

    [Fact]
    public void EveryAdmittedFamilyHasASettingsEntryAndLabelsInEveryCatalog()
    {
        // Bluetooth has its dedicated toggle; source-held Lamzu SW and Endgame 4K
        // stay outside the normal provider settings, as in SettingsBindingContractTests.
        var expected = ProviderRegistry.AdmittedNames.Where(name => name is not ("bluetooth" or "lamzu_sw" or "endgame_4k"))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, SettingsParityCatalog.FamilyNames.Order(StringComparer.Ordinal));
        var localizer = new Localizer();
        foreach (var language in localizer.Languages.Values)
            foreach (string name in expected)
                Assert.True(language.Messages["provider." + name] is JsonValue value && value.TryGetValue<string>(out string? label) && !string.IsNullOrWhiteSpace(label),
                    language.Code + " is missing provider." + name);
    }

    [Fact]
    public void GenericDefinitionAdmissionMatchesEmbeddedResourcesAndConcreteRegistrations()
    {
        const string prefix = "HaloBattery.ProtocolDefinitions.";
        var embedded = typeof(GenericHidDefinitions).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
            .Select(name => name[prefix.Length..^5]).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(GenericHidDefinitions.Names.Order(StringComparer.Ordinal), embedded);
        var generic = ProviderRegistry.Create(hid: Substitute.For<IHidTransport>()).OfType<GenericHidProtocolProvider>().ToArray();
        Assert.Equal(embedded, generic.Select(provider => provider.Definition.Name).Order(StringComparer.Ordinal));
        Assert.All(generic, provider => Assert.Equal(GenericHidDefinitions.Get(provider.Definition.Name).ProviderName ?? provider.Definition.Name, provider.Name));
    }

    [Fact]
    public void ExplicitAdmissionIsLazyAndDoesNotRunHardwareOrCacheReaders()
    {
        var hid = Substitute.For<IHidTransport>();
        var bluetooth = Substitute.For<IBluetoothSnapshotSource>();
        var controllers = Substitute.For<IControllerSnapshotSource>();
        int phoneReads = 0;
        var providers = ProviderRegistry.Create(hid: hid, bluetooth: bluetooth, controllers: controllers,
            phones: () => { phoneReads++; throw new IOException("must not read in a constructor"); });
        Assert.Equal(ProviderRegistry.AdmittedNames, providers.Select(provider => provider.Name));
        Assert.Equal(0, phoneReads);
        Assert.Empty(hid.ReceivedCalls());
        Assert.Empty(bluetooth.ReceivedCalls());
        Assert.Empty(controllers.ReceivedCalls());
        Assert.All(providers, provider => Assert.Empty(provider.LegacyKeyAliases));
    }

    [Fact]
    public void DisabledProvidersAndBluetoothFlagMatchPersistedNames()
    {
        var providers = ProviderRegistry.Create(new()
        {
            BluetoothEnabled = false,
            DisabledProviders = new HashSet<string> { "xinput", "8bitdo", "phone_link" }
        }, Substitute.For<IHidTransport>());
        Assert.Equal(new[] { "aula", "aula_f108", "crociris", "xiberia", "scyrox", "semico", "zebronics", "evga", "niceboy", "piao", "airpods", "fastpair", "huawei_buds", "pressplay", "lenovo_m410", "perixx", "ninjutso_sprime", "ninjutso_sprime", "moondrop", "msi", "machenike", "arbiter", "areson", "alienware", "alienware_aw920h", "akg", "endorfy", "evision", "compx", "aula_a7pro", "hecate", "pslink", "barracuda", "barracuda_x", "barracuda_x", "audeze", "razer", "wlmouse", "wraith", "mchose", "mchose_k99", "mchose_v9", "mchose_v9pro2", "vgn", "maono", "roccat", "roccat", "flydigi", "logitech", "logitech_g435_rtk", "logitech_g325", "logitech_centurion", "logitech_g321", "steelseries", "steelseries_elite", "jbl", "jbl", "jbl", "keychron",
            "nuphy", "darkrim", "atk_extra",
            "pulsar", "dareu", "hyperx", "hyperx_alpha2", "hyperx_cloud3", "hyperx_cloud_core", "hyperx_cloud3s", "playstation", "nintendo", "shield", "asus", "glorious", "glorious", "gs3075t", "gs3104t", "lamzu_sw", "akko_s9", "gwolves", "lofree", "astro", "corsair", "kraken_v4", "cherry", "coolermaster", "royal_kludge", "zowie", "dji", "darmoshark", "darmoshark_telink", "lamzu", "lamzu", "lamzu", "io_aurora", "vaxee", "am_infinity", "blackshark_mtk", "nzxt", "steam", "inphic", "attackshark_r5", "irocks", "turtlebeach", "urx", "waizowl", "skullcandy", "rapoo", "ajazz", "sony_inzone", "sony_inzone", "sony_h9ii", "atk_nearlink", "fantech", "fantech", "finalmouse", "fractal", "atk_keyboard", "attackshark_x66", "attackshark_r11", "hyperx_alpha_wireless", "jabra", "hyperx_cloud_flight", "hyperx_ngenuity", "hyperx_ngenuity", "hyperx_haste", "monsgeek", "royuan", "royuan", "eweadn", "eweadn", "eweadn_ydx", "mchose_kb", "endgame_we", "endgame_4k", "plantronics", "blackshark_v3x", "ninjutso_sora_v3", "redsquare", "delux_m800", "powercolor_am10", "atk_n9", "atk_n9", "atk_n9", "sonix_kb", "ichip", "dareu", "pmo", "aula", "mchose_kb", "vaxee", "mchose_v9", "mchose_kb", "thunderobot", "sinowealth", "fnatic", "motospeed", "roccat", "hyperx_cloud_flight", "hyperx_alpha_wireless", "eweadn_x87", "epos", "hid_battery" }, providers.Select(provider => provider.Name));
    }

    [Fact]
    public void EveryRegisteredReaderFitsInOnePollingCoordinator()
    {
        // Test builds with 129 readers exited silently at startup: the coordinator used to throw
        // "At most 128 distinct provider instances are supported" before any window or tray icon.
        var providers = ProviderRegistry.Create(hid: Substitute.For<IHidTransport>(), bluetooth: Substitute.For<IBluetoothSnapshotSource>(),
            controllers: Substitute.For<IControllerSnapshotSource>(), phones: () => throw new InvalidOperationException("must remain lazy"));
        Assert.True(providers.Count > 128, $"only {providers.Count} readers");
        using var polling = new PollingCoordinator(providers.Select(provider => new PollRegistration(provider)));
        Assert.Equal(providers.Count, polling.ProviderPollHeadTimings.Length);
    }

    [Fact]
    public async Task CachedAliasesKeepReadingsAndRejectAmbiguousAndMalformedMetadata()
    {
        var first = new AliasProvider("one", "one:new", new Dictionary<string, string> { ["old"] = "one:new" });
        using var polling = new PollingCoordinator([new(first)]);
        var snapshot = await polling.PollOnceAsync();
        Assert.Equal("one:new", snapshot.Aliases["old"]);
        Assert.Equal(55, Assert.Single(snapshot.Statuses).Level);
        Assert.Equal(1, first.Polls);
        _ = polling.Snapshot;
        Assert.Equal(1, first.Polls); // Metadata/snapshot reads never poll.

        first.BadMetadata = true;
        var malformed = await polling.PollOnceAsync(force: true);
        Assert.Empty(malformed.Aliases);
        Assert.Empty(malformed.Errors);
        Assert.True(Assert.Single(malformed.Statuses).Online);
    }

    [Fact]
    public async Task TwoOldKeysForOneCurrentIdentityDoNotMigrateChoices()
    {
        var provider = new AliasProvider("one", "current", new Dictionary<string, string>
            { ["old-a"] = "current", ["old-b"] = "current" });
        using var polling = new PollingCoordinator([new(provider)]);
        Assert.Empty((await polling.PollOnceAsync()).Aliases);
    }

    [Fact]
    public void CurrentChoicesWinAndExtensionMapsArePreservedDuringKeyMigration()
    {
        var config = JsonNode.Parse("""{"names":{"old":"old name","current":"current name"},"hidden":{"old":"hidden"},"extension":{"old":42}}""")!.AsObject();
        var aliases = new Dictionary<string, string> { ["old"] = "current" };
        Assert.True(DeviceKeyMigration.Apply(config, aliases));
        Assert.Equal("current name", config["names"]!["current"]!.GetValue<string>());
        Assert.Null(config["names"]!["old"]);
        Assert.Equal("hidden", config["hidden"]!["current"]!.GetValue<string>());
        Assert.Equal(42, config["extension"]!["old"]!.GetValue<int>());
        Assert.False(DeviceKeyMigration.Apply(config, aliases));
    }

    private sealed class AliasProvider(string name, string key, IReadOnlyDictionary<string, string> aliases) : IDeviceProvider
    {
        public int Polls;
        public bool BadMetadata;
        public string Name => name;
        public IReadOnlyList<string> Diagnostics => [];
        public IReadOnlyDictionary<string, string> LegacyKeyAliases => BadMetadata ? throw new IOException("bad metadata") : aliases;
        public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
        { Polls++; return Task.FromResult<IReadOnlyList<DeviceStatus>>([new(key, name, 55)]); }
    }
}
