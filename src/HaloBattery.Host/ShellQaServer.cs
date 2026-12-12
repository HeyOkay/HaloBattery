using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Interprocess;
using HaloBattery.Tray.Diagnostics;

namespace HaloBattery.Host;

/// <summary>Compatibility QA endpoint at the permanent tray PID. No foreground/input actions.</summary>
internal sealed class ShellQaServer : IDisposable
{
    private const int MaximumRequestBytes = 32 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string nonce;
    private readonly Func<JsonObject, CancellationToken, Task<JsonObject?>> handler;
    private readonly CancellationTokenSource stop = new();
    private readonly object gate = new();
    private readonly Task server;
    private NamedPipeServerStream? active;
    private bool disposed;
    internal string PipeName { get; }
    internal event Action? ResponseWritten;
    internal ShellQaServer(string nonce, Func<JsonObject, CancellationToken, Task<JsonObject?>> handler)
    {
        if (nonce.Length is < 1 or > 96 || nonce.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
            throw new ArgumentException("Invalid QA nonce.", nameof(nonce));
        this.nonce = nonce; this.handler = handler;
        PipeName = $"HaloBattery.ShellQa.{Environment.ProcessId}.{nonce}";
        server = Task.Run(RunAsync);
    }
    private async Task RunAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var pipe = UserPipeEndpoint.CreateServer(PipeName);
                lock (gate) { if (disposed) return; active = pipe; }
                try
                {
                    await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                    await ServeAsync(pipe).ConfigureAwait(false);
                }
                catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException)
                { if (!stop.IsCancellationRequested) TrayTrace.Log("QA connection ended: " + error.Message); }
                finally { lock (gate) { if (ReferenceEquals(active, pipe)) active = null; } }
            }
        }
        catch (Exception error) { if (!stop.IsCancellationRequested) TrayTrace.Log("QA server failed: " + error); }
    }
    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        byte[] chunk = new byte[4096], line = new byte[MaximumRequestBytes]; int length = 0;
        while (!stop.IsCancellationRequested)
        {
            int read = await pipe.ReadAsync(chunk, stop.Token).ConfigureAwait(false);
            if (read == 0) return;
            for (int index = 0; index < read; index++)
            {
                if (chunk[index] == (byte)'\n')
                {
                    await ProcessAsync(pipe, line.AsMemory(0, length)).ConfigureAwait(false); length = 0;
                }
                else
                {
                    if (length == MaximumRequestBytes) { await WriteAsync(pipe, Error("Request exceeds 32768 UTF-8 bytes.")); return; }
                    line[length++] = chunk[index];
                }
            }
        }
    }
    private async Task ProcessAsync(NamedPipeServerStream pipe, ReadOnlyMemory<byte> bytes)
    {
        JsonObject response;
        try
        {
            var request = JsonNode.Parse(Utf8.GetString(bytes.Span), documentOptions: new JsonDocumentOptions { MaxDepth = 32 }) as JsonObject
                ?? throw new JsonException("Request must be an object.");
            if (request["nonce"] is not JsonValue value || !value.TryGetValue<string>(out string? supplied) || supplied != nonce)
                response = Error("Diagnostics nonce does not match.");
            else response = new() { ["ok"] = true, ["result"] = (await handler(request, stop.Token).ConfigureAwait(false))?.DeepClone() };
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        // This endpoint exists only for an explicitly authenticated isolated QA
        // session. Retain the actual managed failure here instead of losing the
        // stack before a native candidate can be diagnosed without a debugger.
        catch (Exception error) { TrayTrace.Log("QA request failed: " + error); response = Error(error.ToString()); }
        await WriteAsync(pipe, response).ConfigureAwait(false);
        try { ResponseWritten?.Invoke(); } catch (Exception error) { TrayTrace.Log("QA response observer: " + error.Message); }
    }
    private async Task WriteAsync(Stream pipe, JsonObject response)
    {
        byte[] bytes = Utf8.GetBytes(response.ToJsonString() + "\n");
        await pipe.WriteAsync(bytes, stop.Token).ConfigureAwait(false); await pipe.FlushAsync(stop.Token).ConfigureAwait(false);
    }
    private static JsonObject Error(string error) => new() { ["ok"] = false, ["error"] = error };
    public void Dispose()
    {
        lock (gate) { if (disposed) return; disposed = true; stop.Cancel(); active?.Dispose(); active = null; }
        _ = server.ContinueWith(_ => stop.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
