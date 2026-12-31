using System.Globalization;
using HaloBattery.Core.Localization;

namespace HaloBattery.Core.Presentation;

public sealed record SettingsCatalogChoice(object? Value, string Label);
public sealed record SettingsCatalogFamily(string Name, string Label, bool Enabled);

/// <summary>Source: halo/settings_host.py331-356, settings_model.py snapshot and Python PROVIDER_LABELS.
/// The 98 concrete provider instances comprise94 named families plus Bluetooth;
/// two source release-held families are not user-admissible. No provider is constructed here.</summary>
public static class SettingsParityCatalog
{
 // Python's setting name (#631, halo_battery.pyw DEFAULTS "update_auto"); see AutoUpdatePolicy.
 public const string AutoInstallKey=HaloBattery.Core.Updates.AutoUpdatePolicy.AutoKey;
 public static IReadOnlyList<string> PictogramIds {get;}=Array.AsReadOnly(new[]{"", "mouse", "keyboard", "microphone", "speaker", "webcam", "health", "smart_home", "watch", "display", "tracker", "phone", "headset", "gamepad", "bluetooth"});
 public static IReadOnlyList<string> FamilyNames {get;}=Array.AsReadOnly(new[]{"endgame_we", "8bitdo", "ajazz", "akko_s9", "alienware", "am_infinity", "arbiter", "areson", "astro", "asus", "atk_keyboard", "atk_nearlink", "audeze", "aula", "aula_f108", "barracuda", "barracuda_x", "blackshark_mtk", "blackshark_v3x", "cherry", "corsair", "coolermaster", "crociris", "dji", "akg", "alienware_aw920h", "aula_a7pro", "maono", "pslink", "evga", "niceboy", "piao", "airpods", "fastpair", "huawei_buds", "pressplay", "darmoshark", "darmoshark_telink", "delux_m800", "powercolor_am10", "dareu", "epos", "eweadn", "eweadn_ydx", "eweadn_x87", "fantech", "fnatic", "finalmouse", "flydigi", "fractal", "glorious", "gs3075t", "gs3104t", "gwolves", "hecate", "hid_battery", "hyperx", "hyperx_haste", "compx", "endorfy", "evision", "hyperx_alpha2", "hyperx_alpha_wireless", "hyperx_cloud3", "hyperx_cloud_core", "hyperx_cloud3s", "hyperx_cloud_flight", "hyperx_ngenuity", "inphic", "attackshark_r5", "io_aurora", "irocks", "kraken_v4", "jabra", "jbl", "keychron", "nuphy", "darkrim", "atk_extra", "lamzu", "lenovo_m410", "perixx", "machenike", "mchose_k99", "moondrop", "motospeed", "ninjutso_sprime", "roccat", "scyrox", "semico", "sonix_kb", "zebronics", "royal_kludge", "urx", "waizowl", "lofree", "logitech", "logitech_g321", "logitech_g325", "logitech_centurion", "logitech_g435_rtk", "mchose", "attackshark_x66", "attackshark_r11", "mchose_kb", "mchose_v9", "mchose_v9pro2", "vgn", "monsgeek", "royuan", "msi", "nintendo", "ninjutso_sora_v3", "nzxt", "plantronics", "phone_link", "playstation", "pulsar", "rapoo", "redsquare", "razer", "shield", "sinowealth", "skullcandy", "sony_inzone", "atk_n9", "sony_h9ii", "steam", "steelseries", "steelseries_elite", "thunderobot", "turtlebeach", "vaxee", "wlmouse", "wraith", "xiberia", "xinput", "zowie", "ichip", "pmo"});
 public static bool IsFamily(string name)=>FamilyNames.Contains(name,StringComparer.Ordinal);
 public static bool IsPictogram(string name)=>PictogramIds.Contains(name,StringComparer.Ordinal);
 public static bool IsBrand(string name)=>name is "default" or "xbox" or "playstation" or "nintendo";
 public static IReadOnlyList<SettingsCatalogChoice> Pictograms(Localizer loc,string language)=>PictogramIds.Select(value=>new SettingsCatalogChoice(value,loc.Translate(value.Length==0?"choice.auto":"icon."+value,language))).ToArray();
 public static IReadOnlyList<SettingsCatalogChoice> Brands(Localizer loc,string language)=>new[]{"default","xbox","playstation","nintendo"}.Select(value=>new SettingsCatalogChoice(value,loc.Translate("controller."+value,language))).ToArray();
 public static IReadOnlyList<SettingsCatalogChoice> Intervals(Localizer loc,string language,int current)
 {
  var values=new[]{15,30,60,120,300};var list=values.Select((value,index)=>new SettingsCatalogChoice(value,loc.Translate("interval."+index,language))).ToList();
  if(!values.Contains(current))list.Add(new(current,current.ToString(CultureInfo.InvariantCulture)+" s"));return list;
 }
 public static IReadOnlyList<SettingsCatalogChoice> Thresholds(Localizer loc,string language,int current)
 {
  var values=new[]{0,5,10,15,20,25,30};var list=values.Select(value=>new SettingsCatalogChoice(value,value==0?loc.Translate("choice.off",language):value.ToString(CultureInfo.InvariantCulture)+"%")).ToList();
  if(!values.Contains(current))list.Add(new(current,current.ToString(CultureInfo.InvariantCulture)+"%"));return list;
 }
 public static IReadOnlyList<SettingsCatalogChoice> IconThemes(Localizer loc,string language,string current)
 {
  var values=new[]{"auto","white","black"};var list=values.Select(value=>new SettingsCatalogChoice(value,loc.Translate("choice."+value,language))).ToList();
  if(!values.Contains(current,StringComparer.Ordinal))list.Add(new(current,current));return list;
 }
 /// <summary>"Ring colour" (#590): Default, By battery level, Windows accent colour, Custom.</summary>
 public static IReadOnlyList<SettingsCatalogChoice> RingColors(Localizer loc,string language)=>
  HaloBattery.Core.Rendering.RingColorSettings.Modes.Select(value=>new SettingsCatalogChoice(value,loc.Translate("choice."+value,language))).ToArray();
 public static IReadOnlyList<SettingsCatalogFamily> Families(Localizer loc,string language,IEnumerable<string> disabled)
 {
  var off=disabled as IReadOnlySet<string>??disabled.ToHashSet(StringComparer.Ordinal);
  return FamilyNames.Select(name=>new SettingsCatalogFamily(name,loc.Translate("provider."+name,language),!off.Contains(name))).OrderBy(x=>x.Label,StringComparer.OrdinalIgnoreCase).ToArray();
 }
 public static Dictionary<string,string> Labels(Localizer loc,string language)=>loc.LabelTemplates(language);
}
