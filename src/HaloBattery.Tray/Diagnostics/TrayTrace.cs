using System.Runtime.InteropServices;
using System.Text;

namespace HaloBattery.Tray.Diagnostics;

public static partial class TrayTrace
{
    private static readonly object Gate = new();
    private static bool initialized;
    private static AsyncTraceDispatcher? dispatcher;

    public static void Initialize(string[] args)
    {
        lock (Gate)
        {
            if (initialized) return;
            bool verbose = args.Contains("--verbose");
            if (verbose) AttachConsole(uint.MaxValue);
            verbose |= GetConsoleWindow() != 0;
            int at = Array.IndexOf(args, "--report");
            string? file = at >= 0 && at + 1 < args.Length
                ? Path.GetFullPath(args[at + 1]) + ".events.log" : null;
            if (verbose || file is not null)
            {
                bool directoryReady = false;
                Action<string>? fileSink = file is null ? null : line =>
                {
                    // This delegate runs only on the independent file writer.
                    if (!directoryReady)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        directoryReady = true;
                    }
                    File.AppendAllText(file, line + Environment.NewLine, new UTF8Encoding(false));
                };
                Volatile.Write(ref dispatcher, new AsyncTraceDispatcher(
                    verbose ? line => Console.WriteLine(line) : null, fileSink));
            }
            initialized = true;
        }
    }

    public static void Log(string text) => Volatile.Read(ref dispatcher)?.Publish(text);

    public static TraceStatistics GetStatistics()
        => Volatile.Read(ref dispatcher)?.GetStatistics() ?? default;

    [LibraryImport("kernel32.dll")] private static partial int AttachConsole(uint id);
    [LibraryImport("kernel32.dll")] private static partial nint GetConsoleWindow();
}

// Queued is cumulative accepted messages, Dropped counts evicted oldest messages,
// and Pending is the current bounded backlog (excluding an in-flight sink call).
public readonly record struct TraceStatistics(
    long ConsoleQueued, long ConsoleDropped, long ConsoleWritten,
    long FileQueued, long FileDropped, long FileWritten,
    long ConsoleFailures = 0, long FileFailures = 0,
    int ConsolePending = 0, int FilePending = 0, int WorkerCount = 0);
