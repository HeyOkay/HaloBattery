namespace HaloBattery.Core.Providers.Vendors.Razer;

// BlackShark V2 Pro (2023), 1532:0555, interface 3 FF00:0001. Local cable
// captures 2026-12-21 (docs/protocols.md). A notification is only a hint.
// The normal PA parser must still reject type 02 as an answer to a query.
internal sealed class BlacksharkChargeReader(string key, byte[] path, RazerProvider owner)
{
    internal string Key => key;
    internal byte[] Path => path;
    internal RazerProvider Owner => owner;
    private readonly CancellationTokenSource stop = new();
    private Task? loop;
    internal bool Running => loop is { IsCompleted: false } && !stop.IsCancellationRequested;

    internal static bool? Decode(ReadOnlySpan<byte> report)
    {
        if (report.Length != BlacksharkProtocol.ReportLength ||
            report[0] != 2 || report[1] != 0x0e || report[2] != 0x50 || report[10] != 4 ||
            report[12] != BlacksharkProtocol.ChargingCommand || report[13] != 2 || report[14] != 1)
            return null;
        return report[15] switch { 0 => false, 1 => true, _ => null };
    }

    internal void Start(Func<bool, CancellationToken, Task> confirm)
    {
        // Do not carry the normal poll's HID interest or execution context into the listener.
        using var scope = ExecutionContext.SuppressFlow();
        loop = Task.Run(async () =>
        {
            var token = stop.Token;
            try
            {
                token.ThrowIfCancellationRequested();
                using var input = owner.OpenChargeStream(path);
                if (input is null) return;
                var buffer = new byte[BlacksharkProtocol.ReportLength];
                while (!token.IsCancellationRequested)
                {
                    int count = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                    if (count == 0) return;
                    if (Decode(buffer.AsSpan(0, count)) is bool charging)
                        await confirm(charging, token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException or ObjectDisposedException)
            {
                // Optional input queue. A later successful regular poll can open a fresh one.
            }
        });
    }

    internal async Task StopAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        try { if (loop is not null) await loop.ConfigureAwait(false); }
        finally { stop.Dispose(); }
    }
}
