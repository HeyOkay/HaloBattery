using System.ComponentModel;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/jbl.py _Reader, plugato/JBL_Baterry_Monitor: passive Quantum910
// report08 battery,09 power,2F mute. NO output/feature/metadata/mode commands.
public sealed record JblReaderTake(int? Level, bool? Power, IReadOnlyList<string> Lines);
public interface IJblReader : IDisposable
{
    bool Alive { get; }
    Task Completion { get; }
    JblReaderTake Take();
    // Put an uncommitted take back; a newer concurrently heard field wins.
    void Restore(JblReaderTake snapshot);
    Task WaitHeardAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
    void Stop();
}
public sealed class JblReader : IJblReader
{
    private readonly IHidTransport transport;
    private readonly byte[] path;
    private readonly Action? changed;
    private readonly object gate = new();
    private readonly Task worker;
    private int stop, reports, ownerThread;
    private int? level;
    private bool? power;
    private readonly List<string> lines = [];
    private TaskCompletionSource heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public JblReader(IHidTransport transport, byte[] path, Action? changed = null)
    {
        this.transport = transport; this.path = path.ToArray(); this.changed = changed;
        worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }
    public bool Alive => !worker.IsCompleted;
    public Task Completion => worker;
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private void Note(string line) { lock (gate) lines.Add(line); }
    private void Signal() { try { changed?.Invoke(); } catch { } }
    private void Run()
    {
        Volatile.Write(ref ownerThread, Environment.CurrentManagedThreadId);
        IHidDevice? dev = null;
        try
        {
            try
            {
                if (Volatile.Read(ref stop) != 0) return;
                dev = transport.OpenPath(path);
            }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { Note("  open: " + e.Message); return; }
            while (Volatile.Read(ref stop) == 0)
            {
                var r = dev.Read(64, 250);
                if (Volatile.Read(ref stop) != 0) break;
                if (r.Length != 0) Handle(r);
            }
        }
        catch (Exception e) when (IsIo(e)) { Note("  read error: " + e.Message); }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } Signal(); }
    }
    public void Handle(ReadOnlySpan<byte> r)
    {
        if (r.Length == 0 || Volatile.Read(ref stop) != 0) return;
        TaskCompletionSource? signal = null;
        lock (gate)
        {
            if (Volatile.Read(ref stop) != 0) return;
            reports++; lines.Add($"  report {reports}: {string.Join(" ", r[..Math.Min(r.Length, 32)].ToArray().Select(b => b.ToString("x2")))}");
            int? value = JblProvider.ParseLevel(r); bool? on = null;
            if (value is null)
            {
                if (r[0] == 0x2f) lines.Add("  (mute report, not a level)");
                else if (r[0] == 9)
                {
                    on = r.Length > 1 ? r[1] != 0 : null;
                    lines.Add("  (power report: headset " + (on is true ? "ON" : on is false ? "OFF" : "state unknown") + ", not a level)");
                }
            }
            if (on is not null) power = on;
            if (value is not null) { level = value; signal = heard; }
        }
        signal?.TrySetResult(); Signal();
    }
    public JblReaderTake Take()
    {
        lock (gate)
        {
            var result = new JblReaderTake(level, power, lines.ToArray()); level = null; power = null; lines.Clear(); heard = new(TaskCreationOptions.RunContinuationsAsynchronously); return result;
        }
    }
    public void Restore(JblReaderTake snapshot)
    {
        TaskCompletionSource? signal;
        lock (gate)
        {
            level ??= snapshot.Level; power ??= snapshot.Power; lines.InsertRange(0, snapshot.Lines); signal = level is not null ? heard : null;
        }
        signal?.TrySetResult();
    }
    public async Task WaitHeardAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Task wait; lock (gate) wait = level is null ? heard.Task : Task.CompletedTask;
        try { await wait.WaitAsync(timeout, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { }
        cancellationToken.ThrowIfCancellationRequested();
    }
    public void Stop() => Interlocked.Exchange(ref stop, 1);
    public void Dispose() { Stop(); if (Environment.CurrentManagedThreadId != Volatile.Read(ref ownerThread)) worker.GetAwaiter().GetResult(); }
}
