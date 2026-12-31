using System.Diagnostics;
using System.Text;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tray.Diagnostics;

/// <summary>One background report at a time; no provider poll or device open is performed.</summary>
public sealed class LiveDiagnosticsWriter : IDisposable
{
    private readonly object gate = new();
    private readonly string diagnosticsPath, logPath;
    private readonly IHidTransport hid;
    private readonly Action<string> openFile;
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationToken lifetimeToken;
    private Task? active;
    private bool disposed, openRequested;

    public LiveDiagnosticsWriter(string diagnosticsPath, string logPath, IHidTransport? hid = null,
        Action<string>? openFile = null)
    {
        this.diagnosticsPath = diagnosticsPath; this.logPath = logPath;
        this.hid = hid ?? new HidApiNative();
        this.openFile = openFile ?? (path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
        lifetimeToken = lifetime.Token;
    }

    // Called on the host UI thread. Freeze every UI-owned collection before
    // moving work to the pool. Repeated clicks share the same report/viewer.
    public Task RequestAsync(DiagnosticsContext context, bool open = true, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            openRequested |= open;
            if (active is { IsCompleted: false }) return active;
            openRequested = open;
            var snapshot = Freeze(context);
            active = Task.Run(() => WriteAsync(snapshot, cancellationToken), CancellationToken.None);
            return active;
        }
    }

    private static DiagnosticsContext Freeze(DiagnosticsContext c)
    {
        string[] theme;
        try { theme = c.ThemeReport().ToArray(); }
        catch (Exception error) { theme = [$"(failed: {error.Message})"]; }
        return Copy(c, (System.Text.Json.Nodes.JsonObject)c.Settings.DeepClone(),
            c.Results.Select(status => status with { UiParams = new Dictionary<string, object?>(status.UiParams) }).ToArray(),
            c.HistoryLines.ToArray(), c.Providers.Select(provider => new ProviderDiagnostics(provider.Name,
                Array.AsReadOnly(provider.Lines.ToArray()))).ToArray(), new HashSet<string>(c.DisabledProviders, StringComparer.Ordinal),
            () => theme, c.HidAvailable, c.HidBackendError, c.HidEnumerationError, c.HidInventory.ToArray(), c.RecentLogLines?.ToArray());
    }

    private static DiagnosticsContext Copy(DiagnosticsContext c, System.Text.Json.Nodes.JsonObject settings,
        IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus> results, IReadOnlyList<string> history,
        IReadOnlyList<ProviderDiagnostics> providers, IReadOnlySet<string> disabled, Func<IReadOnlyList<string>> theme,
        bool available, string? backendError, string? enumerationError, IReadOnlyList<HidInventoryEntry> inventory,
        IReadOnlyList<string>? log) => new()
    {
        AppTitle = c.AppTitle, Version = c.Version, Timestamp = c.Timestamp, DotNetVersion = c.DotNetVersion,
        Platform = c.Platform, DataFolder = c.DataFolder, Portable = c.Portable, Results = results,
        Settings = settings, DisabledProviders = disabled, HistoryLines = history, LightTaskbar = c.LightTaskbar, WindowsAccent = c.WindowsAccent,
        FullScreenAppRunning = c.FullScreenAppRunning, HeldNotifications = c.HeldNotifications, StatusPath = c.StatusPath,
        WindowEvents = c.WindowEvents, ThemeReport = theme, Providers = providers, WidgetLines = c.WidgetLines.ToArray(),
        Bluetooth = c.Bluetooth is { } bluetooth ? new(bluetooth.Name, Array.AsReadOnly(bluetooth.Lines.ToArray())) : null,
        HidAvailable = available, HidBackendError = backendError, HidEnumerationError = enumerationError,
        HidInventory = inventory, RecentLogLines = log
    };

    private async Task WriteAsync(DiagnosticsContext snapshot, CancellationToken caller)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, caller);
        var token = cancellation.Token;
        token.ThrowIfCancellationRequested();
        bool available = true; string? backendError = null, enumerationError = null;
        HidInventoryEntry[] inventory = [];
        try
        {
            inventory = hid.Enumerate().Select(item => new HidInventoryEntry(item.VendorId, item.ProductId,
                item.InterfaceNumber, item.UsagePage, item.Usage, item.Manufacturer ?? "", item.Product ?? "")).ToArray();
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { available = false; backendError = error.Message; }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException and not OperationCanceledException)
        { enumerationError = error.Message; }
        token.ThrowIfCancellationRequested();
        var context = Copy(snapshot, snapshot.Settings, snapshot.Results, snapshot.HistoryLines, snapshot.Providers,
            snapshot.DisabledProviders, snapshot.ThemeReport, available, backendError, enumerationError, inventory,
            await ReadRecentLogAsync(token).ConfigureAwait(false));
        string text = DiagnosticsReport.Generate(context);
        token.ThrowIfCancellationRequested();
        string parent = Path.GetDirectoryName(Path.GetFullPath(diagnosticsPath))!;
        Directory.CreateDirectory(parent);
        string temporary = Path.Combine(parent, ".diagnostics-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, text, new UTF8Encoding(false), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, diagnosticsPath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        token.ThrowIfCancellationRequested();
        bool show;
        lock (gate)
        {
            // Report I/O is finished. A request arriving after this point must
            // start a new report instead of losing its request to open a viewer.
            show = openRequested && !disposed;
            active = null;
        }
        token.ThrowIfCancellationRequested();
        if (show) openFile(diagnosticsPath);
    }

    private async Task<IReadOnlyList<string>?> ReadRecentLogAsync(CancellationToken token)
    {
        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, false));
            var tail = new Queue<string>(120);
            while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            { if (tail.Count == 120) tail.Dequeue(); tail.Enqueue(line); }
            return tail.ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true; lifetime.Cancel(); lifetime.Dispose();
        }
    }
}
