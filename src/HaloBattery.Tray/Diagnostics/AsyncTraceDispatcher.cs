using System.Threading.Channels;

namespace HaloBattery.Tray.Diagnostics;

// Producers never call a sink or wait for capacity. Each enabled sink has its
// own bounded queue and lazy background writer, so a blocked console is isolated.
internal sealed class AsyncTraceDispatcher : IDisposable
{
    internal const int Capacity = 64;
    internal const int MaximumTextLength = 2048;
    private readonly Sink? console, file;
    private int disposed;

    internal AsyncTraceDispatcher(Action<string>? consoleSink, Action<string>? fileSink)
    {
        if (consoleSink is not null) console = new(consoleSink, "HaloBattery console trace");
        if (fileSink is not null) file = new(fileSink, "HaloBattery file trace");
    }

    internal void Publish(string text)
    {
        if (Volatile.Read(ref disposed) != 0 || (console is null && file is null)) return;
        if (text.Length > MaximumTextLength) text = text[..MaximumTextLength];
        string line = $"{DateTimeOffset.Now:O} {text}";
        console?.Publish(line);
        file?.Publish(line);
    }

    internal TraceStatistics GetStatistics() => new(
        console?.Queued ?? 0, console?.Dropped ?? 0, console?.Written ?? 0,
        file?.Queued ?? 0, file?.Dropped ?? 0, file?.Written ?? 0,
        console?.Failures ?? 0, file?.Failures ?? 0,
        console?.Pending ?? 0, file?.Pending ?? 0,
        (console?.WorkerCount ?? 0) + (file?.WorkerCount ?? 0));

    // Test/diagnostic observation only: disposal and production shutdown never
    // await or join this task. A permanently blocked sink cannot delay app exit.
    internal Task Completion => console is null ? file?.Completion ?? Task.CompletedTask
        : file is null ? console.Completion : Task.WhenAll(console.Completion, file.Completion);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        console?.Dispose();
        file?.Dispose();
    }

    private sealed class Sink : IDisposable
    {
        private readonly Channel<string> queue;
        private readonly Action<string> write;
        private readonly string name;
        private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long queued, dropped, written, failures;
        private int started; // 0=lazy, 1=writer started, 2=disposed before first use
        internal Sink(Action<string> write, string name)
        {
            this.write = write;
            this.name = name;
            queue = Channel.CreateBounded<string>(new BoundedChannelOptions(Capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            }, _ => Interlocked.Increment(ref dropped));
        }

        internal long Queued => Interlocked.Read(ref queued);
        internal long Dropped => Interlocked.Read(ref dropped);
        internal long Written => Interlocked.Read(ref written);
        internal long Failures => Interlocked.Read(ref failures);
        internal int Pending => queue.Reader.Count;
        internal int WorkerCount => Volatile.Read(ref started) == 1 && !completion.Task.IsCompleted ? 1 : 0;
        internal Task Completion => completion.Task;

        internal void Publish(string line)
        {
            if (Interlocked.CompareExchange(ref started, 1, 0) == 0)
            {
                try
                {
                    new Thread(Run, 256 * 1024) { IsBackground = true, Name = name }.Start();
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failures);
                    queue.Writer.TryComplete();
                    completion.TrySetResult();
                }
            }
            if (queue.Writer.TryWrite(line)) Interlocked.Increment(ref queued);
        }

        private void Run()
        {
            try
            {
                while (queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                    while (queue.Reader.TryRead(out var line))
                    {
                        try { write(line); Interlocked.Increment(ref written); }
                        catch (Exception) { Interlocked.Increment(ref failures); }
                    }
            }
            catch (Exception) { Interlocked.Increment(ref failures); }
            finally { completion.TrySetResult(); }
        }

        public void Dispose()
        {
            queue.Writer.TryComplete();
            if (Interlocked.CompareExchange(ref started, 2, 0) == 0) completion.TrySetResult();
        }
    }
}
