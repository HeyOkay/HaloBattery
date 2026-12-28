using System.Text;

namespace HaloBattery.Core.Providers.Generic;

/// <summary>Explicit embedded-resource admission. No resource/assembly/type scan,
/// file-path fallback, dynamic expressions or reflection-based serialization.</summary>
public static class GenericHidDefinitions
{
    public static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(new[]
    {
        "am_infinity", "arbiter", "gwolves", "machenike", "ninjutso_sora_v3",
        "ninjutso_sprime", "redsquare", "royal_kludge",
        "alienware", "astro", "attackshark_r5", "aula", "coolermaster", "gs3075t", "gs3104t", "hyperx_alpha2", "logitech_g325",
        "hyperx_alpha_wireless", "hyperx_alpha_kingston", "hyperx_cloud_flight", "hyperx_cloud_flight_hp", "hyperx_ngenuity", "jbl_hidv3", "jbl_quantum350", "nzxt", "urx", "vaxee",
        "zebronics",
        "pressplay",
        "lenovo_m410",
        "ninjutso_ten", "roccat_kone", "eweadn_x87", "fantech_raigor", "hyperx_dart", "eweadn_beiying", "thunderobot", "sinowealth", "fnatic", "motospeed",
        "pulsar_es", "epos"
    });
    private static readonly IReadOnlyDictionary<string, Lazy<HidProtocolDefinition>> Definitions =
        new Dictionary<string, Lazy<HidProtocolDefinition>>(StringComparer.Ordinal)
        {
            ["am_infinity"] = new(() => Load("am_infinity")),
            ["arbiter"] = new(() => Load("arbiter")),
            ["gwolves"] = new(() => Load("gwolves")),
            ["machenike"] = new(() => Load("machenike")),
            ["ninjutso_sora_v3"] = new(() => Load("ninjutso_sora_v3")),
            ["ninjutso_sprime"] = new(() => Load("ninjutso_sprime")),
            ["redsquare"] = new(() => Load("redsquare")),
            ["royal_kludge"] = new(() => Load("royal_kludge")),
            ["alienware"] = new(() => Load("alienware")),
            ["astro"] = new(() => Load("astro")),
            ["attackshark_r5"] = new(() => Load("attackshark_r5")),
            ["aula"] = new(() => Load("aula")),
            ["coolermaster"] = new(() => Load("coolermaster")),
            ["gs3075t"] = new(() => Load("gs3075t")),
            ["gs3104t"] = new(() => Load("gs3104t")),
            ["hyperx_alpha2"] = new(() => Load("hyperx_alpha2")),
            ["logitech_g325"] = new(() => Load("logitech_g325")),
            ["hyperx_alpha_wireless"] = new(() => Load("hyperx_alpha_wireless")),
            ["hyperx_cloud_flight"] = new(() => Load("hyperx_cloud_flight")),
            ["hyperx_cloud_flight_hp"] = new(() => Load("hyperx_cloud_flight_hp")),
            ["hyperx_alpha_kingston"] = new(() => Load("hyperx_alpha_kingston")),
            ["hyperx_ngenuity"] = new(() => Load("hyperx_ngenuity")),
            ["jbl_hidv3"] = new(() => Load("jbl_hidv3")),
            ["jbl_quantum350"] = new(() => Load("jbl_quantum350")),
            ["nzxt"] = new(() => Load("nzxt")),
            ["urx"] = new(() => Load("urx")),
            ["vaxee"] = new(() => Load("vaxee")),
            ["zebronics"] = new(() => Load("zebronics")),
            ["pressplay"] = new(() => Load("pressplay")),
            ["lenovo_m410"] = new(() => Load("lenovo_m410")),
            ["ninjutso_ten"] = new(() => Load("ninjutso_ten")),
            ["roccat_kone"] = new(() => Load("roccat_kone")),
            ["eweadn_x87"] = new(() => Load("eweadn_x87")),
            ["fantech_raigor"] = new(() => Load("fantech_raigor")),
            ["hyperx_dart"] = new(() => Load("hyperx_dart")),
            ["eweadn_beiying"] = new(() => Load("eweadn_beiying")),
            ["thunderobot"] = new(() => Load("thunderobot")),
            ["sinowealth"] = new(() => Load("sinowealth")),
            ["fnatic"] = new(() => Load("fnatic")),
            ["motospeed"] = new(() => Load("motospeed")),
            ["pulsar_es"] = new(() => Load("pulsar_es")),
            ["epos"] = new(() => Load("epos"))
        };

    public static HidProtocolDefinition Get(string name) => Definitions.TryGetValue(name, out var item)
        ? item.Value : throw new KeyNotFoundException("Unregistered HID protocol definition: " + name);

    private static HidProtocolDefinition Load(string name)
    {
        // Fixed manifest-resource name is trim-safe; never discover executable types.
        using var stream = typeof(GenericHidDefinitions).Assembly.GetManifestResourceStream(
            "HaloBattery.ProtocolDefinitions." + name + ".json")
            ?? throw new InvalidDataException("Missing embedded HID definition: " + name);
        using var text = new StreamReader(stream, new UTF8Encoding(false, true));
        var definition = ProtocolJson.Deserialize(text.ReadToEnd());
        if (definition.Name != name) throw new InvalidDataException("HID definition identity mismatch.");
        return definition;
    }
}
