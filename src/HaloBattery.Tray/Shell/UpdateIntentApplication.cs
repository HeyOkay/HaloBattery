using System.Text.Json.Nodes;
using HaloBattery.Core.Updates;
namespace HaloBattery.Tray.Shell;
public static class UpdateIntentApplication
{
 public static JsonObject Apply(JsonObject current,UpdateCommitIntent intent)
 {
  var next=(JsonObject)current.DeepClone();
  foreach(string key in intent.RemoveKeys)
  {
   if(key=="update_staging" && intent.ExpectedStagingDirectory is { } expected && next[key] is not null)
   {
    if(next[key] is not JsonValue value || !value.TryGetValue<string>(out string? saved) || saved is null || !SamePath(saved,expected))continue;
   }
   next.Remove(key);
  }
  foreach(var pair in intent.Changes)next[pair.Key]=pair.Value?.DeepClone();
  return next;
 }
 private static bool SamePath(string first,string second)
 {
  try {return Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),StringComparison.OrdinalIgnoreCase);}
  catch(Exception error)when(error is ArgumentException or NotSupportedException or PathTooLongException){return false;}
 }
}
