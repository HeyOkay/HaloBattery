using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HaloBattery.Core.Transport;

// ChargeState: System.Devices.ChargingState where Windows exposes it on the node (#608).
// ContainerId: DEVPKEY_Device_ContainerId, the physical device Windows groups the node under (#774).
public sealed record BluetoothNode(string InstanceId, string? Name, string Status, object? Battery, bool? Connected, object? ChargeState = null,
    Guid? ContainerId = null);
public sealed record BluetoothConnection(string Address, bool? Connected, string? Name = null, uint? Class = null, bool LowEnergy = false, bool Error = false)
{
    public string? NativeError { get; init; }
}
public sealed record BluetoothSnapshot(IReadOnlyList<BluetoothNode> Nodes, IReadOnlyList<BluetoothConnection> Connections)
{
    // A partial/invalid acquisition is a failed poll, never authoritative absence.
    public bool IsValid { get; init; } = true;
}
public interface IBluetoothSnapshotSource
{
    Task<BluetoothSnapshot> ReadAsync(CancellationToken cancellationToken);
}
public interface IBluetoothConnectionSource
{
    Task<BluetoothConnection> ReadAsync(string address, bool lowEnergy, CancellationToken cancellationToken);
}
public interface IBluetoothWatchSource : IBluetoothSnapshotSource, IAsyncDisposable
{
    bool WinRtAvailable { get; }
    Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken cancellationToken);
}

/// <summary>One bounded in-process read; a timed-out native call cannot start parallel successors.</summary>
public sealed class BluetoothNativeSource : IBluetoothWatchSource
{
    private readonly Func<CancellationToken, IReadOnlyList<BluetoothNode>> readNodes;
    private readonly IBluetoothConnectionSource connections;
    private readonly BluetoothWinRtSource? ownedConnections;
    private readonly Action<CancellationToken, CancellationToken>? beforeOwnedConnectionAdmission;
    private readonly TimeSpan timeout;
    private readonly object lifecycle = new();
    private CancellationTokenSource? activeRead;
    private Task? retirement;
    private int reading;

    public BluetoothNativeSource(Func<CancellationToken, IReadOnlyList<BluetoothNode>>? readNodes = null,
        IBluetoothConnectionSource? connections = null, TimeSpan? snapshotTimeout = null)
        : this(readNodes, connections ?? new BluetoothWinRtSource(), snapshotTimeout, connections is null) { }

    internal BluetoothNativeSource(Func<CancellationToken, IReadOnlyList<BluetoothNode>>? readNodes,
        IBluetoothConnectionSource connections, TimeSpan? snapshotTimeout, bool ownsConnections,
        Action<CancellationToken, CancellationToken>? beforeOwnedConnectionAdmission = null)
    {
        this.readNodes = readNodes ?? PnpCfgMgr32.ReadNodes;
        this.connections = connections;
        ownedConnections = ownsConnections ? connections as BluetoothWinRtSource : null;
        this.beforeOwnedConnectionAdmission = beforeOwnedConnectionAdmission;
        timeout = snapshotTimeout ?? TimeSpan.FromSeconds(30);
    }
    public bool WinRtAvailable => true;
    public Task<BluetoothSnapshot> ReadAsync(CancellationToken cancellationToken) => StartRead(async token =>
    {
        IReadOnlyList<BluetoothNode> nodes;
        try { nodes = readNodes(token); }
        catch (Exception error) { BluetoothNativeFailure.At(error, "cfgmgr32 Bluetooth snapshot"); throw; }
        var result = await ReadConnectionsCoreAsync(Roots(nodes), token).ConfigureAwait(false);
        return new BluetoothSnapshot(nodes, result);
    }, cancellationToken);

    public Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken cancellationToken) =>
        StartRead(token => ReadConnectionsCoreAsync(roots, token), cancellationToken);

    private Task<T> StartRead<T>(Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        CancellationTokenSource round;
        lock (lifecycle)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (retirement is { IsCompleted: false })
                throw new IOException("An earlier Bluetooth native worker is still retiring.");
            if (Interlocked.CompareExchange(ref reading, 1, 0) != 0)
                throw new IOException("An earlier Bluetooth native read is still running.");
            activeRead = round = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        }
        // Blocking cfgmgr32 calls must not block XAML. The guard remains held until the
        // actual worker exits, even when WaitAsync has already timed out or cancelled.
        var worker = Task.Run(async () =>
        {
            try
            {
                return await read(round.Token).ConfigureAwait(false);
            }
            finally
            {
                lock (lifecycle)
                {
                    activeRead = null;
                    round.Dispose();
                    Volatile.Write(ref reading, 0);
                }
            }
        }, CancellationToken.None);
        _ = ObserveFailureAsync(worker);
        return WaitForReadAsync(worker, round, cancellationToken);
    }

    private async Task<T> WaitForReadAsync<T>(Task<T> worker, CancellationTokenSource round, CancellationToken cancellationToken)
    {
        try { return await worker.WaitAsync(timeout, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException error)
        {
            BluetoothNativeFailure.At(error, "Bluetooth snapshot deadline");
            lock (lifecycle)
            {
                // Stop the owned round at its deadline, not only after the watcher has
                // failed/restarted. Actual completion still owns the global read guard.
                if (ReferenceEquals(activeRead, round)) _ = ObserveFailureAsync(round.CancelAsync());
            }
            throw;
        }
    }

    private static async Task ObserveFailureAsync(Task worker)
    {
        // A caller can stop waiting before native completion. Observe any later failure.
        try { await worker.ConfigureAwait(false); } catch (Exception) { }
    }

    private async Task<IReadOnlyList<BluetoothConnection>> ReadConnectionsCoreAsync(IReadOnlyList<(string Address, bool LowEnergy)> roots, CancellationToken cancellationToken)
    {
        var result = new List<BluetoothConnection>();
        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // This requests cancellation; it does not prove that native work has ended.
            // The owned worker and shared guard remain alive until the source actually returns.
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                Task<BluetoothConnection> request;
                if (ownedConnections is null)
                    request = connections.ReadAsync(root.Address, root.LowEnergy, deadline.Token);
                else
                {
                    beforeOwnedConnectionAdmission?.Invoke(cancellationToken, deadline.Token);
                    lock (lifecycle)
                    {
                        // Linked deadline cancellation may still be queued by CancelAsync.
                        // Check the direct round token and admit only the known nonblocking
                        // owned source atomically with DisposeAsync's cancellation/retirement.
                        cancellationToken.ThrowIfCancellationRequested();
                        request = ownedConnections.ReadAsync(root.Address, root.LowEnergy, deadline.Token);
                    }
                }
                result.Add(await request.ConfigureAwait(false));
            }
            catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
            {
                result.Add(new(root.Address, null, LowEnergy: root.LowEnergy, Error: true)
                { NativeError = error.InnerException is null ? null : BluetoothNativeFailure.Describe(error.InnerException) });
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                BluetoothNativeFailure.At(error, "Bluetooth connection " + root.Address);
                result.Add(new(root.Address, null, LowEnergy: root.LowEnergy, Error: true) { NativeError = BluetoothNativeFailure.Describe(error) });
            }
        }
        return result;
    }
    public ValueTask DisposeAsync()
    {
        if (ownedConnections is null) return ValueTask.CompletedTask;
        lock (lifecycle)
        {
            // Stop the whole round so a later root cannot recreate the retired worker.
            // The global read guard still belongs to the actual StartRead task.
            if (activeRead is not null) _ = ObserveFailureAsync(activeRead.CancelAsync());
            retirement = ownedConnections.DisposeAsync().AsTask();
            return new ValueTask(retirement);
        }
    }

    public static IReadOnlyList<(string Address, bool LowEnergy)> Roots(IEnumerable<BluetoothNode> nodes) => nodes
        .Select(node => Regex.Match(node.InstanceId, @"^(BTHENUM|BTHLE)\\DEV_([0-9A-F]{12})", RegexOptions.IgnoreCase))
        .Where(match => match.Success)
        .Select(match => (match.Groups[2].Value.ToUpperInvariant(), match.Groups[1].Value.Equals("BTHLE", StringComparison.OrdinalIgnoreCase)))
        .Distinct().ToArray();

    public static string ConnectionKey(IEnumerable<BluetoothConnection> connections) => string.Join(",", connections.Select(connection =>
        connection.Address + "=" + (connection.Connected is null ? "None" : connection.Connected.Value ? "True" : "False")));
}
