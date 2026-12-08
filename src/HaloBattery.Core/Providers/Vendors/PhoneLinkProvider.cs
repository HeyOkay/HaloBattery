using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Providers.Vendors;

public sealed record PhoneLinkSnapshot(JsonElement Card, JsonElement Metadata, double CardModifiedSeconds);

/// <summary>
/// Read-only selected companion cache, matching providers/phone_link.py. Format evidence:
/// PaulBayfield/devices.bayfield.dev 4cd6e3c4 agent/src/devices/phonelink/__init__.py:47-111;
/// krisgfx9/Wireless-Device-Battery-Monitor bbc20304 src/drivers/phonelink.cpp:79-109.
/// No phone request, network, activation or private-content database is used.
/// </summary>
public sealed class PhoneLinkProvider(Func<PhoneLinkSnapshot?>? snapshotReader = null, IClock? clock = null) : IDeviceProvider
{
    public const int MaximumBytes = 1_048_576;
    public const double FreshCacheAge = 300, InitialCacheMaximumAge = 10_800, ClockTolerance = 5;
    public const string Package = "Microsoft.YourPhone_8wekyb3d8bbwe";
    public static readonly string CardRelativePath = Path.Combine("LocalState", "StartMenu", "StartMenuCompanion.json");
    public static readonly string IdentityRelativePath = Path.Combine("LocalCache", "DeviceMetadataStorage.json");
    private const string ConnectedSuffix = " - Connected to your PC";
    private readonly Func<PhoneLinkSnapshot?> reader = snapshotReader ?? (() => ReadSnapshot());
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly object gate = new();
    private (string Key, double Modified, int Level, bool? Charging)? accepted;
    public string Name => "phone_link";
    public IReadOnlyList<string> Diagnostics { get; private set; } = [];

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate) return Task.FromResult(Poll(cancellationToken));
    }

    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        Diagnostics = [];
        try
        {
            var snapshot = reader();
            token.ThrowIfCancellationRequested();
            if (snapshot is null)
            {
                accepted = null;
                Diagnostics = ["[Phone Link] companion cache unavailable"];
                return [];
            }
            var identity = SelectedIdentity(snapshot.Card, snapshot.Metadata);
            if (identity is null)
            {
                accepted = null;
                Diagnostics = ["[Phone Link] selected mobile identity unavailable or ambiguous"];
                return [];
            }
            var (key, name) = identity.Value;
            if (accepted?.Key != key) accepted = null;
            double now = clock.UnixSeconds, modified = snapshot.CardModifiedSeconds;
            if (!double.IsFinite(now) || !double.IsFinite(modified))
            {
                accepted = null;
                return [Unavailable(key, name, "unavailable")];
            }
            double age = now - modified;
            if (age < -ClockTolerance)
            {
                accepted = null;
                return [Unavailable(key, name, "stale")];
            }
            var reading = BatteryFromCard(snapshot.Card);
            if (reading is null)
            {
                accepted = null;
                return [Unavailable(key, name, "unavailable")];
            }
            var (level, charging) = reading.Value;
            var signature = (key, modified, level, charging);
            if (age > InitialCacheMaximumAge && accepted != signature)
            {
                accepted = null;
                return [Unavailable(key, name, "stale")];
            }
            accepted = signature;
            if (age > FreshCacheAge)
            {
                Diagnostics = ["[Phone Link] last-reported level retained; connection and charging unconfirmed"];
                return [new(key, name, level, Online: false, Source: Name, Kind: "phone", ChargingKnown: false,
                    UiMessage: "state.phone_link_last_reported", UiParams: new Dictionary<string, object?> { ["level"] = level })];
            }
            Diagnostics = ["[Phone Link] selected companion-cache level accepted; measurement time unverified"];
            return [new(key, name, level, charging is true, Source: Name, Kind: "phone", ChargingKnown: charging is not null)];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            accepted = null;
            Diagnostics = ["[Phone Link] companion cache unreadable or unsupported"];
            return [];
        }
    }

    private DeviceStatus Unavailable(string key, string name, string reason)
    {
        Diagnostics = ["[Phone Link] " + reason + "; percentage withheld"];
        return new(key, name, Online: false, Source: Name, Kind: "phone", ChargingKnown: false,
            Approx: reason == "stale" ? "Phone Link status is out of date; open Phone Link to refresh" : "Phone Link battery status unavailable",
            UiMessage: "state.phone_link_" + reason);
    }

    public static bool ValidText(object? value, int limit = 256)
    {
        if (value is not string text || text.Length == 0) return false;
        int count = 0;
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character < 32 || char.IsLowSurrogate(character)) return false;
            if (char.IsHighSurrogate(character) && (index + 1 >= text.Length || !char.IsLowSurrogate(text[++index]))) return false;
            if (++count > limit) return false;
        }
        return true;
    }

    private static JsonElement Get(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    public static (string Key, string Name)? SelectedIdentity(JsonElement card, JsonElement metadata)
    {
        if (Text(Get(card, "type")) != "AdaptiveCard") return null;
        string? speak = Text(Get(card, "speak"));
        if (!ValidText(speak, 320) || !speak!.EndsWith(ConnectedSuffix, StringComparison.Ordinal)) return null;
        string name = speak[..^ConnectedSuffix.Length];
        if (!ValidText(name)) return null;
        var groups = Get(metadata, "DeviceMetadatas");
        if (groups.ValueKind != JsonValueKind.Object || groups.EnumerateObject().Count() > 64) return null;
        var matches = new HashSet<Guid>();
        int count = 0;
        foreach (var group in groups.EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Array || (count += group.Value.GetArrayLength()) > 256) return null;
            foreach (var entry in group.Value.EnumerateArray())
            {
                if (Get(entry, "IsLinked").ValueKind != JsonValueKind.True) continue;
                var wrapper = Get(entry, "Metadata");
                var inner = Get(wrapper, "Metadata");
                if (Text(Get(inner, "DisplayName")) != name) continue;
                string? platform = Text(Get(inner, "OsName")), id = Text(Get(wrapper, "Id"));
                if (!(string.Equals(platform, "android", StringComparison.OrdinalIgnoreCase) || string.Equals(platform, "ios", StringComparison.OrdinalIgnoreCase)) ||
                    !ValidText(id, 36) || id!.Length != 36 || !Guid.TryParseExact(id, "D", out var uuid) || uuid == Guid.Empty) return null;
                matches.Add(uuid);
            }
        }
        return matches.Count == 1 ? ("phone_link:" + matches.Single().ToString("D"), name) : null;
    }

    public static (int Level, bool? Charging)? BatteryFromCard(JsonElement card)
    {
        var body = Get(card, "body");
        if (body.ValueKind != JsonValueKind.Array || body.GetArrayLength() <= 5) return null;
        var row = body[5];
        if (Text(Get(row, "type")) != "ColumnSet") return null;
        var columns = Get(row, "columns");
        if (columns.ValueKind != JsonValueKind.Array || columns.GetArrayLength() <= 6) return null;
        (int Level, bool? Charging)? first = null;
        foreach (var (index, type) in new[] { (4, "Image"), (6, "Container") })
        {
            var column = columns[index];
            var items = Get(column, "items");
            if (Text(Get(column, "type")) != "Column" || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0) return null;
            var item = items[0];
            string? label = Text(Get(item, "tooltip"));
            if (Text(Get(item, "type")) != type || !ValidText(label, 100)) return null;
            var match = Regex.Match(label!, @"\ABattery ([0-9]{1,3})% remaining(, charging)?\z", RegexOptions.CultureInvariant);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out int level) || level > 100) return null;
            (int Level, bool? Charging) value = (level, match.Groups[2].Success ? true : null);
            if (first is not null && first != value) return null;
            first = value;
        }
        return first;
    }

    // JsonDocument is AOT-safe. Reject duplicate keys before any schema lookup, matching
    // Python's object_pairs_hook, and bound total structure as well as parser nesting.
    public static JsonElement ParseDocument(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaximumBytes) throw new InvalidDataException("Cache size refused.");
        if (bytes.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 26 });
        ValidateShape(document.RootElement);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Cache root refused.");
        return document.RootElement.Clone();
    }

    public static void ValidateShape(JsonElement root)
    {
        int count = 0;
        void Visit(JsonElement value, int depth)
        {
            if (++count > 12_000 || depth > 24) throw new InvalidDataException("Cache structure refused.");
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in UniqueObject(value.EnumerateObject().Select(property => new KeyValuePair<string, JsonElement>(property.Name, property.Value))))
                {
                    Visit(property.Value, depth + 1);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var child in value.EnumerateArray()) Visit(child, depth + 1);
            else if (value.ValueKind == JsonValueKind.String && Text(value)!.Length > MaximumBytes)
                throw new InvalidDataException("Cache string refused.");
        }
        Visit(root, 0);
    }

    public static IReadOnlyDictionary<string, JsonElement> UniqueObject(IEnumerable<KeyValuePair<string, JsonElement>> pairs)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var pair in pairs)
            if (!result.TryAdd(pair.Key, pair.Value)) throw new InvalidDataException("Duplicate cache key.");
        return result;
    }

    public static PhoneLinkSnapshot? ReadSnapshot(string? packageRoot = null)
    {
        if (packageRoot is null)
        {
            string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(local)) return null;
            packageRoot = Path.Combine(local, "Packages", Package);
        }
        string cardPath = Path.Combine(packageRoot, CardRelativePath), metadataPath = Path.Combine(packageRoot, IdentityRelativePath);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var card = PhoneLinkLocalFile.Read(cardPath);
                var metadata = PhoneLinkLocalFile.Read(metadataPath);
                if (card.Stamp != PhoneLinkLocalFile.Stamp(cardPath) || metadata.Stamp != PhoneLinkLocalFile.Stamp(metadataPath))
                    throw new IOException("Cache snapshot changed.");
                return new(card.Document, metadata.Document, DateTimeOffset.FromFileTime(card.Stamp.Modified).ToUnixTimeMilliseconds() / 1000.0);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (IOException) when (attempt == 0) { }
        }
        throw new IOException("Cache snapshot changed.");
    }
}

internal static partial class PhoneLinkLocalFile
{
    internal readonly record struct FileStamp(uint Volume, ulong Id, long Length, long Modified);
    [StructLayout(LayoutKind.Sequential)]
    private struct Information
    {
        public uint Attributes;
        public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, ModifiedLow, ModifiedHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
    }
    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    private static partial int GetInformation(nint handle, out Information information);

    private static void NoLinks(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked cache path refused.");
    }
    private static FileStream Open(string path)
    {
        NoLinks(path);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
    private static FileStamp Stamp(FileStream stream)
    {
        if (GetInformation(stream.SafeFileHandle.DangerousGetHandle(), out var info) == 0) throw new IOException("Cache metadata unavailable.");
        if ((info.Attributes & (uint)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) throw new InvalidDataException("Cache file refused.");
        return new(info.Volume, ((ulong)info.IdHigh << 32) | info.IdLow, ((long)info.SizeHigh << 32) | info.SizeLow, ((long)info.ModifiedHigh << 32) | info.ModifiedLow);
    }
    internal static FileStamp Stamp(string path) { using var stream = Open(path); return Stamp(stream); }
    internal static (JsonElement Document, FileStamp Stamp) Read(string path)
    {
        using var stream = Open(path);
        var before = Stamp(stream);
        if (before.Length <= 0 || before.Length > PhoneLinkProvider.MaximumBytes) throw new InvalidDataException("Cache size refused.");
        byte[] bytes = new byte[before.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || before != Stamp(stream)) throw new IOException("Cache changed during read.");
        NoLinks(path);
        return (PhoneLinkProvider.ParseDocument(bytes), before);
    }
}
