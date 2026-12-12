using HaloBattery.Core.Localization;
namespace HaloBattery.Tests;
public sealed class LabelTemplateTests
{
 [Fact] public void SettingsTemplatesAreNotFormattedBeforeTheirArgumentsExist()
 {
  var localizer=new Localizer();
  foreach(string language in localizer.Languages.Keys)
  {
   var labels=localizer.LabelTemplates(language);
   Assert.Contains("{name}",labels["menu.show"]);
   Assert.Equal(localizer.Languages["en"].Messages.Count,labels.Count);
  }
 }
}
