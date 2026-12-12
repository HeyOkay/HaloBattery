using System.Text.Json.Nodes;
using HaloBattery.Core.Presentation;
namespace HaloBattery.Settings;
internal sealed partial class UnifiedTrayHost
{
 private IReadOnlyList<TrayMenuEntry> BuildPreferencesFallback()
 {
  var config=runtime.Config;
  string language=config["language"]?.GetValue<string>()??"en";
  var disabled=(config["disabled_providers"] as JsonArray)?.OfType<JsonValue>()
   .Select(v=>v.TryGetValue<string>(out string? name)?name:null).OfType<string>()??[];
  return TrayPreferencesFallback.Build(localizer,language,config,
   localizer.Languages.Values.Select(value=>new SettingsCatalogChoice(value.Code,value.Name)).ToArray(),
   SettingsParityCatalog.Families(localizer,language,disabled),runtime.AutostartEnabled,
   new((key,value)=>runtime.SetSetting(key,value),runtime.SetProviderEnabled,runtime.SetAutostart,
    ()=>{_=ObserveSettingsActionAsync(()=>runtime.CheckUpdateAsync());}));
 }
}
