using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HaloBattery.Core.Interprocess;

public sealed class SplitPipeMessage
{
    public int Version { get; set; } = 1;
    public long Id { get; set; }
    public long ReplyTo { get; set; }
    public string Operation { get; set; } = "";
    public string Authentication { get; set; } = "";
    public JsonObject? Payload { get; set; }
    public string? Error { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, MaxDepth = 32)]
[JsonSerializable(typeof(SplitPipeMessage))]
internal partial class SplitPipeJson : JsonSerializerContext;

/// <summary>Length-bounded source-generated messages. No polymorphic type names or reflection.</summary>
public static class SplitPipeProtocol
{
    public const int MaximumMessageBytes = 8 * 1024 * 1024;
    public static async ValueTask WriteAsync(Stream stream, SplitPipeMessage message, CancellationToken cancel = default)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message, SplitPipeJson.Default.SplitPipeMessage);
        if (bytes.Length is <= 0 or > MaximumMessageBytes) throw new InvalidDataException("IPC message exceeds its limit.");
        byte[] prefix = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(prefix, bytes.Length);
        await stream.WriteAsync(prefix, cancel).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
    }
    public static async ValueTask<SplitPipeMessage> ReadAsync(Stream stream, CancellationToken cancel = default)
    {
        byte[] prefix = new byte[4]; await stream.ReadExactlyAsync(prefix, cancel).ConfigureAwait(false);
        int size = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (size is <= 0 or > MaximumMessageBytes) throw new InvalidDataException("Invalid IPC message length.");
        byte[] data = new byte[size]; await stream.ReadExactlyAsync(data, cancel).ConfigureAwait(false);
        var message = JsonSerializer.Deserialize(data, SplitPipeJson.Default.SplitPipeMessage)
            ?? throw new InvalidDataException("Empty IPC message.");
        if (message.Version != 1 || message.Id < 0 || message.ReplyTo < 0 || message.Id != 0 && message.ReplyTo != 0
            || message.Authentication is null || message.Operation is null
            || message.ReplyTo == 0 && string.IsNullOrWhiteSpace(message.Operation))
            throw new InvalidDataException("Invalid IPC version or correlation.");
        return message;
    }
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public static bool TokenMatches(string? expected, string? actual)
    {
        if (expected is not { Length: 64 } || actual is not { Length: 64 }) return false;
        if (expected.Any(c => !Uri.IsHexDigit(c)) || actual.Any(c => !Uri.IsHexDigit(c))) return false;
        return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(expected), System.Text.Encoding.ASCII.GetBytes(actual));
    }
}

/// <summary>Duplex request multiplexing. Reading replies never waits for a UI handler.</summary>
public sealed class SplitPipePeer : IAsyncDisposable
{
    private readonly Stream stream;
    private readonly string token;
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject?>> requests = new();
    private readonly ConcurrentDictionary<long, Task> handlers = new();
    private readonly object closureGate = new();
    private readonly AsyncLocal<bool> handling = new();
    private long nextRequest, nextHandler;
    private Task? reader;
    private int disposed, started, closed;
    private Exception? disconnectFailure;
    public Func<string, JsonObject?, CancellationToken, Task<JsonObject?>>? Request { get; set; }
    public event Action<Exception?>? Disconnected;
    /// <summary>A request reply has been completely written and flushed; notifications do not raise this event.</summary>
    public event Action<string>? ResponseWritten;
    public Task Completion => reader ?? Task.CompletedTask;
    public int PendingRequests => requests.Count;
    public SplitPipePeer(Stream stream, string token)
    {
        this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
        if (token is not { Length: 64 } || token.Any(c => !Uri.IsHexDigit(c))) throw new ArgumentException("A random 256-bit token is required.", nameof(token));
        this.token = token;
    }
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (Interlocked.Exchange(ref started, 1) != 0) throw new InvalidOperationException("IPC reader already started.");
        reader = ReadLoopAsync();
    }
    public async Task<JsonObject?> CallAsync(string operation, JsonObject? payload = null, CancellationToken cancel = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        if (Volatile.Read(ref closed) != 0) throw new IOException("IPC peer closed.");
        long id = Interlocked.Increment(ref nextRequest);
        var completion = new TaskCompletionSource<JsonObject?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!requests.TryAdd(id, completion)) throw new InvalidOperationException("IPC correlation collision.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel, stop.Token);
        using var registration = lifetime.Token.Register(() => completion.TrySetCanceled(lifetime.Token));
        try
        {
            if (Volatile.Read(ref closed) != 0) throw new IOException("IPC peer closed.");
            await SendAsync(new() { Id = id, Operation = operation, Payload = payload }, lifetime.Token).ConfigureAwait(false);
            return await completion.Task.ConfigureAwait(false);
        }
        catch
        {
            // If sending failed, no caller will await this private completion.
            // Terminalize it and observe any disconnect failure already recorded.
            completion.TrySetCanceled();
            _ = completion.Task.Exception;
            throw;
        }
        finally { requests.TryRemove(id, out _); }
    }
    public Task NotifyAsync(string operation, JsonObject? payload = null, CancellationToken cancel = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        return SendAsync(new() { Operation = operation, Payload = payload }, cancel);
    }
    private async Task SendAsync(SplitPipeMessage message, CancellationToken cancel)
    {
        message.Authentication = token;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel, stop.Token);
        await writer.WaitAsync(lifetime.Token).ConfigureAwait(false);
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            if (Volatile.Read(ref closed) != 0) throw new IOException("IPC peer closed.");
            try { await SplitPipeProtocol.WriteAsync(stream, message, lifetime.Token).ConfigureAwait(false); }
            catch (Exception failure)
            {
                // A failed/cancelled write may have sent only a prefix or part of
                // a frame. Never reuse that byte stream for the next request.
                Disconnect(failure);
                throw;
            }
        }
        finally { writer.Release(); }
    }
    private async Task ReadLoopAsync()
    {
        Exception? failure = null;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var message = await SplitPipeProtocol.ReadAsync(stream, stop.Token).ConfigureAwait(false);
                if (!SplitPipeProtocol.TokenMatches(token, message.Authentication)) throw new UnauthorizedAccessException("IPC authentication failed.");
                if (message.ReplyTo != 0)
                {
                    if (requests.TryRemove(message.ReplyTo, out var completion))
                    {
                        if (message.Error is { Length: > 0 } error) completion.TrySetException(new IOException(error));
                        else completion.TrySetResult(message.Payload);
                    }
                    continue;
                }
                if (handlers.Count >= 64) throw new InvalidDataException("Too many concurrent IPC handlers.");
                long handlerId = Interlocked.Increment(ref nextHandler);
                Task task = HandleAsync(message);
                handlers[handlerId] = task;
                _ = RemoveHandlerAsync(handlerId, task);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error) { failure = error; }
        finally
        {
            Disconnect(failure);
            try { Disconnected?.Invoke(disconnectFailure); } catch (Exception) { }
        }
    }
    private void Disconnect(Exception? failure)
    {
        lock (closureGate)
        {
            if (closed != 0) return;
            disconnectFailure = failure;
            Volatile.Write(ref closed, 1);
        }
        foreach (var pending in requests)
            if (requests.TryRemove(pending.Key, out var completion))
                completion.TrySetException(failure ?? new EndOfStreamException("IPC peer closed."));
        // A consumer cancellation callback must not prevent pipe-handle cleanup.
        try { stop.Cancel(); } catch (Exception) { }
        try { stream.Dispose(); } catch (Exception) { }
    }
    private async Task HandleAsync(SplitPipeMessage message)
    {
        JsonObject? result = null; string? error = null;
        bool previous = handling.Value; handling.Value = true;
        try
        {
            try
            {
                var handler = Request ?? throw new InvalidOperationException("IPC handler is not installed.");
                result = await handler(message.Operation, message.Payload, stop.Token).ConfigureAwait(false);
            }
            catch (Exception failure) { error = failure.GetType().Name + ": " + failure.Message; }
            if (message.Id == 0 || stop.IsCancellationRequested) return;
            try
            {
                await SendAsync(new() { ReplyTo = message.Id, Payload = result, Error = error }, stop.Token).ConfigureAwait(false);
                try { ResponseWritten?.Invoke(message.Operation); } catch (Exception) { }
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
        }
        finally { handling.Value = previous; }
    }
    private async Task RemoveHandlerAsync(long id, Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception failure) { Disconnect(failure); }
        finally { handlers.TryRemove(id, out _); }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Disconnect(null);
        if (reader is not null) await reader.ConfigureAwait(false);
        // Handler cancellation is signalled; no synchronous wait on a dispatcher.
        try { if (!handling.Value) await Task.WhenAll(handlers.Values).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
        catch (Exception) { }
        foreach (var pending in requests.Values) pending.TrySetException(new ObjectDisposedException(nameof(SplitPipePeer)));
    }
}
