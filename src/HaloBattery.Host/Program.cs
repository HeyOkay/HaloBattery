using System.Text.Json.Nodes;
using HaloBattery.Core.Interprocess;
using HaloBattery.Tray;
using HaloBattery.Tray.Diagnostics;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Host;

public static class NativeEntry
{
    public static int Run(string[] args)
    {
        TrayTrace.Initialize(args);
        if (args.Contains("--probe") || args.Contains("--help")) return ProbeEntry.RunAsync(args).GetAwaiter().GetResult();
        try
        {
            if (args is ["--toast-overlay"] or ["--toast-verify"]) return ToastOverlay.Run(args[0]=="--toast-verify");
            var options = TrayOptions.Parse(args);
            using var admission = TrayApplication.AcquireInstance(options);
            using var dispatcher = new NativeDispatcher();
            SynchronizationContext.SetSynchronizationContext(dispatcher);
            using var host = new NativeApplication(dispatcher, options);
            ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; dispatcher.TryPost(host.Exit); };
            Console.CancelKeyPress += cancel;
            try { dispatcher.Run(); }
            finally { Console.CancelKeyPress -= cancel; }
            return Environment.ExitCode;
        }
        catch (Exception error)
        {
            TrayTrace.Log("Native host failed: " + error);
            Console.Error.WriteLine(error.Message); return 1;
        }
    }
}
