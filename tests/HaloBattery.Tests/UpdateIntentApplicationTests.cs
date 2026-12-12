using System.Text.Json.Nodes;
using HaloBattery.Core.Updates;
using HaloBattery.Tray.Shell;
namespace HaloBattery.Tests;
public sealed class UpdateIntentApplicationTests
{
 [Theory]
 [InlineData("D:\\stage\\attempt-one",true)]
 [InlineData("d:/stage/attempt-one/",true)]
 [InlineData("D:\\stage\\attempt-two",false)]
 [InlineData("D:\\stage\\attempt-one-neighbor",false)]
 public void CleanupRemovesOnlyTheVerifiedAttempt(string saved,bool removed)
 {
  var current=new JsonObject{["update_staging"]=saved,["sentinel"]="user settings"};
  var intent=new UpdateCommitIntent("cleanup",new(),["update_staging"]){ExpectedStagingDirectory=@"D:\stage\attempt-one"};
  var next=UpdateIntentApplication.Apply(current,intent);
  Assert.Equal(!removed,next.ContainsKey("update_staging"));Assert.Equal(saved,current["update_staging"]!.GetValue<string>());Assert.Equal("user settings",next["sentinel"]!.GetValue<string>());
 }
 [Fact]
 public void CleanupDoesNotEraseForeignMalformedMetadata()
 {
  var current=new JsonObject{["update_staging"]=42};var intent=new UpdateCommitIntent("cleanup",new(),["update_staging"]){ExpectedStagingDirectory=@"D:\stage\attempt-one"};
  Assert.Equal(42,UpdateIntentApplication.Apply(current,intent)["update_staging"]!.GetValue<int>());
 }
}
