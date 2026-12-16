namespace HaloBattery.Tray.Shell;
public enum TrayClickAction { None, Flyout, Settings, ContextMenu }
/// <summary>Python connect_settings_click double-release semantics plus v4 NIN_SELECT deduplication.</summary>
public sealed class TrayClickPolicy
{
 private string? lastKey, pendingPhysicalSelectKey;
 private long lastUp=long.MinValue;
 private string? suppressUpKey;
 public void Reset()
 {
  lastKey=pendingPhysicalSelectKey=suppressUpKey=null;
  lastUp=long.MinValue;
 }
 public TrayClickAction Handle(string key,uint message,long now,uint doubleClickMs)
 {
  // A new physical press cannot be the trailing UP of a previous double-click.
  if(message==0x0201)
  {
   pendingPhysicalSelectKey=null;
   if(suppressUpKey==key)suppressUpKey=null;
  }
  // Right/context/keyboard input starts a different gesture. A later left
  // release must not complete an abandoned single as a double-click.
  // Left DOWN deliberately retains release history for the second click.
  if(message is 0x0204 or 0x0205 or 0x0206 or 0x007b or 0x0401)
   Reset();
  if(message==0x0203)
  {
   // A stale or unrelated first release cannot form a pair. Let the
   // following UP start a fresh click instead of opening settings.
   bool stale=lastKey is not null&&!IsPair(key,now,doubleClickMs);
   Reset();
   if(stale)return TrayClickAction.None;
   suppressUpKey=key;
   return TrayClickAction.Settings;
  }
  if(message==0x0202) {
   pendingPhysicalSelectKey=key;
   if(suppressUpKey==key){suppressUpKey=null;lastKey=null;return TrayClickAction.None;}
   return Release(key,now,doubleClickMs);
  }
  if(message==0x0400) {
   // Version4 sends NIN_SELECT after WM_LBUTTONUP for the SAME activation.
   // This is a paired event, not another click. UI construction may delay
   // delivery arbitrarily, so consume it once without a wall-clock deadline.
   if(key==pendingPhysicalSelectKey){pendingPhysicalSelectKey=null;return TrayClickAction.None;}
   if(suppressUpKey==key)return TrayClickAction.None;
   return Release(key,now,doubleClickMs);
  }
  if(message==0x0401)return TrayClickAction.Flyout;
  return TrayClickAction.None;
 }
 // GetMessageTime is signed 32-bit uptime. Map its low bits to the nearest
 // TickCount64 epoch so queue delays do not become double-click intervals.
 public static long UnwrapMessageTime(int messageTime, long tickCount64)
 {
  int age=unchecked((int)((uint)tickCount64-unchecked((uint)messageTime)));
  return tickCount64-age;
 }
 private bool IsPair(string key,long now,uint interval) =>
  lastKey==key&&now>=lastUp&&now-lastUp<=interval;
 private TrayClickAction Release(string key,long now,uint interval)
 {
  if(IsPair(key,now,interval)){lastKey=null;return TrayClickAction.Settings;}
  lastKey=key;lastUp=now;return TrayClickAction.Flyout;
 }
}
