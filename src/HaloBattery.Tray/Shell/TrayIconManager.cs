using System.Security.Cryptography;
using System.Text;

namespace HaloBattery.Tray.Shell;

internal enum TrayOperation { Add, Modify, Image, Delete, SetVersion }
/// <summary>Label: the device's name alone, with no reading. Windows keeps the tooltip of an
/// icon's first ADD as its name in Settings, so a separately registered device adds with this.</summary>
internal sealed record TrayEntry(uint Id, Guid Guid, string Key, string Tooltip, string Label = "");
internal interface ITrayShellApi
{
    bool Notify(TrayOperation operation, TrayEntry entry, nint icon = 0, string title = "", string body = "");
}

/// <summary>UI-thread transactions. Shell copies HICON synchronously; caller releases it after Notify.</summary>
internal sealed class TrayIconManager(ITrayShellApi shell) : IDisposable
{
    private readonly Dictionary<string, TrayEntry> entries = new(StringComparer.Ordinal);
    private readonly HashSet<string> registered = new(StringComparer.Ordinal);
    private uint nextId = 1;
    private bool disposed;
    public long SuccessfulUpdates { get; private set; }
    public int RegisteredCount => registered.Count;
    public IReadOnlyCollection<TrayEntry> Entries => entries.Values;
    public TrayEntry? Find(uint id) => entries.Values.FirstOrDefault(e => e.Id == id);
    public bool Update(string key, string tooltip, nint icon, string label = "")
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (icon == 0) throw new ArgumentException("An owned, live HICON is required.", nameof(icon));
        if (!entries.TryGetValue(key, out var entry))
        {
            // Version 4 callbacks encode uID in 16 bits. Never recycle within a session.
            if (nextId > ushort.MaxValue) throw new InvalidOperationException("Tray ID space exhausted.");
            entry = new(nextId++, StableGuid(key), key, "");
            entries.Add(key, entry);
        }
        // An update without a label (recovery, image fallback) keeps the one already known.
        entry = entry with { Tooltip = TruncateTooltip(tooltip), Label = label.Length == 0 ? entry.Label : TruncateTooltip(label) };
        entries[key] = entry; // Desired state survives failed native operations.
        bool adding = !registered.Contains(key);
        if (!shell.Notify(adding ? TrayOperation.Add : TrayOperation.Modify, entry, icon))
        {
            if (adding)
            {
                // A failed Delete during Shell startup can leave a surviving
                // GUID even after TaskbarCreated reset. Reconcile again at the
                // admitted recovery attempt instead of retrying Add forever.
                shell.Notify(TrayOperation.Delete, entry);
                if (!shell.Notify(TrayOperation.Add, entry, icon)) return false;
            }
            else
            {
            // A failed Modify does not prove that the Shell forgot the existing GUID.
            // Try Add for an Explorer-lost entry, but keep the uncertain registration on
            // two failures so the next retry can still Modify a surviving native icon.
            if (!shell.Notify(TrayOperation.Add, entry, icon)) return false;
            adding = true;
            }
        }
        if (adding && !shell.Notify(TrayOperation.SetVersion, entry))
        {
            shell.Notify(TrayOperation.Delete, entry);
            registered.Remove(key);
            return false;
        }
        registered.Add(key);
        SuccessfulUpdates++;
        return true;
    }
    public void ExplorerRestarted()
    {
        if (disposed) return;
        // An animation Modify can restore its GUID before Explorer broadcasts
        // TaskbarCreated. Forgetting only our set would make every later Add
        // fail against that surviving GUID. Start a clean native registration.
        foreach (var entry in entries.Values) shell.Notify(TrayOperation.Delete, entry);
        registered.Clear();
    }
    public void Remove(string key)
    {
        if (entries.Remove(key, out var entry)) shell.Notify(TrayOperation.Delete, entry);
        registered.Remove(key);
    }
    public bool UpdateImage(string key, nint icon)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (icon == 0) throw new ArgumentException("A live HICON is required.", nameof(icon));
        if (!entries.TryGetValue(key, out var entry)) return false;
        if (registered.Contains(key) && shell.Notify(TrayOperation.Image, entry, icon)) { SuccessfulUpdates++; return true; }
        return Update(key, entry.Tooltip, icon);
    }
    public static Guid StableGuid(string key) => new(SHA256.HashData(Encoding.UTF8.GetBytes("HaloBattery:" + key)).AsSpan(0, 16));
    public static string TruncateTooltip(string text)
    {
        text = text.Replace('\0', ' ');
        if (text.Length <= 127) return text;
        int length = char.IsHighSurrogate(text[126]) ? 126 : 127;
        return text[..length];
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (string key in entries.Keys.ToArray()) Remove(key);
    }
}
