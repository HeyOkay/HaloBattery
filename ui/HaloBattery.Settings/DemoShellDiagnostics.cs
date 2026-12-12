using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;

namespace HaloBattery.Settings;

/// <summary>Opt-in demo diagnostics transport. The host must require Demo mode and
/// an explicit environment nonce before constructing this class. Creates no windows,
/// controls, input events, timers, or application state of its own.</summary>
internal sealed partial class DemoShellDiagnostics : IDisposable
{
    private const int MaximumRequestBytes = 32 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string nonce;
    private readonly Func<Action,bool> enqueue;
    private readonly Func<JsonObject, Task<JsonNode?>> handle;
    private readonly Action<string> log;
    private readonly CancellationTokenSource cancellation = new();
    private readonly CancellationToken stopping;
    private readonly object pipeGate = new();
    private readonly Task serverTask;
    private NamedPipeServerStream? activePipe;
    private int disposed;

    internal string PipeName { get; }

    /// <summary>Raised on the transport thread only after a response is flushed.
    /// A host implementing Exit may use this to enqueue its already-pending Exit
    /// on the UI queue, ensuring disposal cannot preempt the command's response.</summary>
    internal event Action? ResponseWritten;

    internal DemoShellDiagnostics(string nonce, DispatcherQueue queue,
        Func<JsonObject, Task<JsonNode?>> handle, Action<string> log, Func<Action,bool>? enqueue = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(nonce);
        if (nonce.Length > 96 || nonce.Any(c => !IsPipeNameCharacter(c)))
            throw new ArgumentException("The diagnostics nonce must contain 1..96 ASCII letters, digits, underscores or hyphens.", nameof(nonce));
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(log);
        this.nonce = nonce;
        this.enqueue = enqueue ?? (action => queue.TryEnqueue(() => action()));
        this.handle = handle;
        this.log = log;
        stopping = cancellation.Token;
        PipeName = $"HaloBattery.ShellQa.{Environment.ProcessId}.{nonce}";
        serverTask = Task.Run(RunAsync);
    }

    private static bool IsPipeNameCharacter(char value) =>
        value is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-';

    private async Task RunAsync()
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    4096, 4096);
                lock (pipeGate)
                {
                    if (Volatile.Read(ref disposed) != 0) return;
                    activePipe = pipe;
                }
                try
                {
                    await pipe.WaitForConnectionAsync(stopping).ConfigureAwait(false);
                    await ServeAsync(pipe).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested) { return; }
                catch (ObjectDisposedException) when (stopping.IsCancellationRequested) { return; }
                catch (IOException error) when (!stopping.IsCancellationRequested)
                {
                    SafeLog("Demo shell diagnostics connection ended: " + error.Message);
                }
                finally
                {
                    lock (pipeGate)
                    {
                        if (ReferenceEquals(activePipe, pipe)) activePipe = null;
                    }
                }
            }
        }
        catch (Exception error) when (stopping.IsCancellationRequested && error is IOException or ObjectDisposedException)
        {
            // Dispose closes the pipe to interrupt reads/writes as well as accept.
        }
        catch (Exception error)
        {
            SafeLog("Demo shell diagnostics server failed: " + error);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        byte[] chunk = new byte[4096];
        byte[] line = new byte[MaximumRequestBytes];
        int length = 0;
        while (!stopping.IsCancellationRequested)
        {
            int read = await pipe.ReadAsync(chunk.AsMemory(), stopping).ConfigureAwait(false);
            if (read == 0) return; // An incomplete final line is never executed.
            for (int i = 0; i < read; i++)
            {
                if (chunk[i] == (byte)'\n')
                {
                    // Await each response before accepting the next command, including
                    // requests coalesced into the same OS pipe read.
                    await ProcessLineAsync(pipe, line.AsMemory(0, length)).ConfigureAwait(false);
                    length = 0;
                }
                else
                {
                    if (length == MaximumRequestBytes)
                    {
                        await WriteResponseAsync(pipe, Error("Request exceeds 32768 UTF-8 bytes.")).ConfigureAwait(false);
                        return; // Do not drain an unbounded line from the client.
                    }
                    line[length++] = chunk[i];
                }
            }
        }
    }

    private async Task ProcessLineAsync(NamedPipeServerStream pipe, ReadOnlyMemory<byte> bytes)
    {
        JsonObject response;
        try
        {
            string text = Utf8.GetString(bytes.Span);
            if (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 32 }) is not JsonObject request)
                throw new JsonException("Request must be a JSON object.");
            if (request["nonce"] is not JsonValue nonceValue ||
                !nonceValue.TryGetValue<string>(out string? suppliedNonce) ||
                !string.Equals(suppliedNonce, nonce, StringComparison.Ordinal))
            {
                response = Error("Diagnostics nonce does not match.");
            }
            else
            {
                // Sampling must not page WinUI back in merely to measure idle RAM.
                JsonNode? result = request["command"]?.GetValue<string>() == "process-memory"
                    ? DemoMemoryDiagnostics.Sample(request["collect"]?.GetValue<bool>() != false)
                    : await InvokeOnUiAsync(request).ConfigureAwait(false);
                response = new JsonObject { ["ok"] = true, ["result"] = result?.DeepClone() };
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            response = Error(error.Message);
        }
        await WriteResponseAsync(pipe, response).ConfigureAwait(false);
    }

    private async Task<JsonNode?> InvokeOnUiAsync(JsonObject request)
    {
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = stopping.Register(() => completion.TrySetCanceled(stopping));
        if (!enqueue(async () =>
        {
            if (stopping.IsCancellationRequested)
            {
                completion.TrySetCanceled(stopping);
                return;
            }
            try
            {
                JsonNode? result = await handle(request);
                completion.TrySetResult(result);
            }
            catch (Exception error) { completion.TrySetException(error); }
        }))
        {
            throw new InvalidOperationException("The application UI dispatcher has closed.");
        }
        return await completion.Task.WaitAsync(stopping).ConfigureAwait(false);
    }

    private static JsonObject Error(string message) => new() { ["ok"] = false, ["error"] = message };

    private async Task WriteResponseAsync(NamedPipeServerStream pipe, JsonObject response)
    {
        byte[] bytes = Utf8.GetBytes(response.ToJsonString() + "\n");
        await pipe.WriteAsync(bytes.AsMemory(), stopping).ConfigureAwait(false);
        await pipe.FlushAsync(stopping).ConfigureAwait(false);
        try { ResponseWritten?.Invoke(); }
        catch (Exception error) { SafeLog("Demo shell diagnostics response observer failed: " + error.Message); }
    }

    private void SafeLog(string message)
    {
        try { log(message); }
        catch { /* Diagnostics must not terminate the application on logging failure. */ }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        cancellation.Cancel();
        lock (pipeGate)
        {
            activePipe?.Dispose();
            activePipe = null;
        }
        // Never synchronously wait for a UI handler from the UI thread. The token
        // source outlives all pending transport operations, then retires off-thread.
        _ = serverTask.ContinueWith(_ => cancellation.Dispose(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
