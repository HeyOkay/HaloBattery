using HaloBattery.Tray;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
namespace HaloBattery.Settings;
internal static class UnifiedProgram
{
 internal static UiPipeConnection? Connection;
 internal static bool ExitRequested;
 internal static OwnerAffinityDispatcher? UiDispatcher;
 internal static int Run(string[] args)
 {
  HaloBattery.Tray.Diagnostics.TrayTrace.Initialize(args);
  if(args.Contains("--probe") || args.Contains("--help")) return ProbeEntry.RunAsync(args).GetAwaiter().GetResult();
  if(!args.Contains("--fixture-state"))
  {
   // --settings selects the executable entry point; it is not a tray runtime
   // option and must not enter the authenticated public TrayOptions payload.
   try {Connection=UiPipeConnection.ConnectAsync(args.Where(value=>value!="--settings").ToArray()).GetAwaiter().GetResult();}
   catch(Exception error){Console.Error.WriteLine(error.Message);return 2;}
  }
  WinRT.ComWrappersSupport.InitializeComWrappers();
  try { Application.Start(parameters=>
  {
   var queue=DispatcherQueue.GetForCurrentThread();
   var original=new DispatcherQueueSynchronizationContext(queue);
   SynchronizationContext context=original;
   if(!args.Contains("--fixture-state"))
   {
    UiDispatcher=new(action=>queue.TryEnqueue(()=>action()),original);
    // The UI process has its own queue. No cross-process/native-owner dispatch.
    // Keep the accepted dispatcher implementation, binding a local admission.
    UiDispatcher.Bind(enqueue=>enqueue());
    context=UiDispatcher;
   }
   SynchronizationContext.SetSynchronizationContext(context);
   _=new App();
  }); } finally { UiDispatcher?.Stop();Connection?.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
  HaloBattery.Tray.Diagnostics.TrayTrace.Log($"WinUI Application message loop returned exitRequested={ExitRequested} exitCode={Environment.ExitCode}");
  return Environment.ExitCode;
 }
}

