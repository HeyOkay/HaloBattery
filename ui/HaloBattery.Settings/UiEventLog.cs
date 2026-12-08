using HaloBattery.Tray.Diagnostics;
namespace HaloBattery.Settings;

/// <summary>Unified diagnostic sink. Exceptions must not disappear into Debug-only output.</summary>
public static class UiEventLog
{
 public static void Write(string stage, Exception? error=null)
 {
  TrayTrace.Log(error is null ? stage : stage + " | " + error);
 }
}
