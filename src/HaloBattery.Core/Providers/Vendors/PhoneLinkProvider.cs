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
public sealed partial class PhoneLinkProvider(Func<PhoneLinkSnapshot?>? snapshotReader = null, IClock? clock = null) : IDeviceProvider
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
            var reading = BatteryFromCard(snapshot.Card, IsEnglish(snapshot.Card));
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
    /// <summary>providers/phone_link.py _linked_entries: (Metadata wrapper, inner metadata) of every
    /// linked entry whose inner metadata is an object; null when the file's shape is malformed.</summary>
    public static IReadOnlyList<(JsonElement Wrapper, JsonElement Inner)>? LinkedEntries(JsonElement metadata)
    {
        var groups = Get(metadata, "DeviceMetadatas");
        if (groups.ValueKind != JsonValueKind.Object || groups.EnumerateObject().Count() > 64) return null;
        var linked = new List<(JsonElement, JsonElement)>();
        int count = 0;
        foreach (var group in groups.EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Array || (count += group.Value.GetArrayLength()) > 256) return null;
            foreach (var entry in group.Value.EnumerateArray())
            {
                if (Get(entry, "IsLinked").ValueKind != JsonValueKind.True) continue;
                var wrapper = Get(entry, "Metadata");
                var inner = Get(wrapper, "Metadata");
                if (inner.ValueKind == JsonValueKind.Object) linked.Add((wrapper, inner));
            }
        }
        return linked;
    }

    /// <summary>The English card: its spoken text ends with " - Connected to your PC".</summary>
    public static bool IsEnglish(JsonElement card)
    {
        string? speak = Text(Get(card, "speak"));
        return ValidText(speak, 320) && speak!.EndsWith(ConnectedSuffix, StringComparison.Ordinal);
    }

    public static (string Key, string Name)? SelectedIdentity(JsonElement card, JsonElement metadata)
    {
        if (Text(Get(card, "type")) != "AdaptiveCard") return null;
        string? speak = Text(Get(card, "speak"));
        if (!ValidText(speak, 320)) return null;
        var linked = LinkedEntries(metadata);
        if (linked is null) return null;
        string name;
        if (IsEnglish(card)) name = speak![..^ConnectedSuffix.Length];
        else
        {
            // f429396b: the words after " - " are translated; the name before it is the phone's
            // own. Connection is then confirmed by the status icon only.
            var fits = linked.Select(entry => Text(Get(entry.Inner, "DisplayName"))).Distinct(StringComparer.Ordinal)
                .Where(candidate => ValidText(candidate) && speak!.StartsWith(candidate + " - ", StringComparison.Ordinal)
                    && speak[(candidate!.Length + 3)..].Trim().Length > 0).ToArray();
            if (fits.Length != 1 || !ConnectedIcon(card)) return null;
            name = fits[0]!;
        }
        if (!ValidText(name)) return null;
        var matches = new HashSet<Guid>();
        foreach (var (wrapper, inner) in linked)
        {
            if (Text(Get(inner, "DisplayName")) != name) continue;
            // The same metadata file can contain Windows PCs. IsLinked alone is not a phone
            // classification. Unknown platforms fail closed.
            string? platform = Text(Get(inner, "OsName")), id = Text(Get(wrapper, "Id"));
            if (!(string.Equals(platform, "android", StringComparison.OrdinalIgnoreCase) || string.Equals(platform, "ios", StringComparison.OrdinalIgnoreCase)) ||
                !ValidText(id, 36) || id!.Length != 36 || !Guid.TryParseExact(id, "D", out var uuid) || uuid == Guid.Empty) return null;
            matches.Add(uuid);
        }
        return matches.Count == 1 ? ("phone_link:" + matches.Single().ToString("D"), name) : null;
    }

    // Python lookups used by the any-language path: a missing key is KeyError, an index past
    // the end is IndexError and subscripting anything else is TypeError (phone_link.py catches
    // all three in battery_from_card). Mapped to KeyNotFoundException, ArgumentOutOfRangeException
    // and InvalidCastException.
    private static JsonElement Key(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object
        ? value.TryGetProperty(name, out var child) ? child : throw new KeyNotFoundException("Card key missing.")
        : throw new InvalidCastException("Card value is not an object.");
    private static JsonElement Index(JsonElement value, int index) => value.ValueKind switch
    {
        JsonValueKind.Array => index < value.GetArrayLength() ? value[index] : throw new ArgumentOutOfRangeException(nameof(index), "Card list too short."),
        JsonValueKind.Object => throw new KeyNotFoundException("Card key missing."),
        // A string index yields a one-character string; the next lookup is always by key, a TypeError.
        JsonValueKind.String => index < Text(value)!.EnumerateRunes().Count() ? throw new InvalidCastException("Card value is a string.") : throw new ArgumentOutOfRangeException(nameof(index), "Card string too short."),
        _ => throw new InvalidCastException("Card value is not subscriptable.")
    };
    private static bool IsShapeError(Exception error) => error is KeyNotFoundException or ArgumentOutOfRangeException or InvalidCastException;

    public const int IconMaxBytes = 64 * 1024, IconMaxSide = 128;
    private const string IconPrefix = "data:image/png;base64,";

    /// <summary>f429396b: Phone Link's connected status icon is a green disc with a check mark. It is
    /// the same picture in every display language, so it confirms the connection when the words
    /// cannot be read. Anything else (grey, red, another shape, an unreadable or oversized image)
    /// is not a confirmation.</summary>
    public static bool ConnectedIcon(JsonElement card)
    {
        byte[] raw;
        try
        {
            var item = Index(Key(Index(Key(Index(Key(card, "body"), 5), "columns"), 1), "items"), 0);
            if (item.ValueKind != JsonValueKind.Object) return false;
            string? url = Text(Get(item, "url"));
            if (Text(Get(item, "type")) != "Image" || url is null) return false;
            if (!url.StartsWith(IconPrefix, StringComparison.Ordinal) || url.Length > IconMaxBytes * 2) return false;
            raw = DecodeBase64Strict(url.AsSpan(IconPrefix.Length)) ?? [];
        }
        catch (Exception error) when (IsShapeError(error)) { return false; }
        return raw.Length is > 0 and <= IconMaxBytes && IsGreenDisc(raw);
    }

    // base64.b64decode(validate=True): only the base64 alphabet with at most two trailing '='.
    private static byte[]? DecodeBase64Strict(ReadOnlySpan<char> text)
    {
        int end = text.Length, padding = 0;
        while (end > 0 && text[end - 1] == '=' && padding < 2) { end--; padding++; }
        foreach (char c in text[..end])
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '+' or '/')) return null;
        var buffer = new byte[text.Length / 4 * 3 + 3];
        return Convert.TryFromBase64Chars(text, buffer, out int written) ? buffer[..written] : null;
    }

    private static bool IsGreenDisc(byte[] png) => UnconfirmedOnFailure(() => DecodeGreenDisc(png));

    /// <summary>connected_icon: any failure to decode the icon is simply not a confirmation.
    /// SkiaSharp can fail in more ways than argument checks (a native load failure surfaces as
    /// DllNotFoundException or TypeInitializationException, a bad image as other exceptions),
    /// and none of them may fail the whole provider poll. Out-of-memory still propagates.</summary>
    internal static bool UnconfirmedOnFailure(Func<bool> decode)
    {
        try { return decode(); }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
    }

    private static bool DecodeGreenDisc(byte[] png)
    {
        using var data = SkiaSharp.SKData.CreateCopy(png);
        using var codec = SkiaSharp.SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != SkiaSharp.SKEncodedImageFormat.Png) return false;
        int width = codec.Info.Width, height = codec.Info.Height;
        if (width is < 8 or > IconMaxSide || height is < 8 or > IconMaxSide) return false;
        // Straight (unpremultiplied) RGBA with no colour-space conversion, as PIL's convert("RGBA").
        var info = new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        if (codec.GetPixels(info, out byte[] pixels) != SkiaSharp.SKCodecResult.Success) return false;
        int total = width * height, solid = 0, green = 0;
        for (int offset = 0; offset + 3 < pixels.Length && offset < total * 4; offset += 4)
        {
            int r = pixels[offset], g = pixels[offset + 1], b = pixels[offset + 2];
            if (pixels[offset + 3] < 200) continue;
            solid++;
            if (g >= 90 && g - r >= 40 && g - b >= 40) green++;
        }
        return solid >= 0.3 * total && green >= 0.9 * solid;
    }

    private const string Spaces = " \u00a0\u202f", PercentSigns = "%\u066a\uff05";
    // Hyphen-minus, hyphen, non-breaking hyphen, figure dash, en dash, minus sign, small and
    // fullwidth hyphen-minus: any of them right before the number is a sign (bcd34784).
    private const string MinusSigns = "-\u2010\u2011\u2012\u2013\u2212\ufe63\uff0d";
    private static bool InSet(string set, int codePoint) => codePoint <= char.MaxValue && set.Contains((char)codePoint, StringComparison.Ordinal);
    private static bool IsDigit(int codePoint) => Rune.GetUnicodeCategory(new Rune(codePoint)) == System.Globalization.UnicodeCategory.DecimalDigitNumber;
    private static string FromCodePoints(IEnumerable<int> codePoints) => string.Concat(codePoints.Select(codePoint => new Rune(codePoint).ToString()));

    /// <summary>_level_any_language.&lt;locals&gt;.sign: a percent sign next to the number, optionally
    /// after one regional space. <paramref name="side"/> is the text after the number, or the
    /// text before it reversed.</summary>
    public static bool Sign(string side)
    {
        int[] points = side.EnumerateRunes().Select(rune => rune.Value).ToArray();
        int first = points.Length > 0 && InSet(Spaces, points[0]) ? 1 : 0;
        return points.Length > first && InSet(PercentSigns, points[first]);
    }

    /// <summary>f429396b/bcd34784 _level_any_language: the one percentage in a translated label, or
    /// null. Indices are code points, as in Python; <paramref name="trace"/> receives every nested
    /// sign(side) and negative(index) call with its result, in call order.</summary>
    public static int? LevelAnyLanguage(string? text, Action<string, object, bool>? trace = null)
    {
        if (!ValidText(text, 100)) return null;
        int[] points = text!.EnumerateRunes().Select(rune => rune.Value).ToArray();
        int runs = 0, start = -1, end = -1;
        for (int index = 0; index < points.Length; index++)
        {
            if (!IsDigit(points[index])) continue;
            if (index == 0 || !IsDigit(points[index - 1])) { runs++; start = index; }
            if (runs == 1) end = index + 1;
        }
        if (runs != 1) return null;
        int[] digits = points[start..end];
        int[] values = digits.Select(point => (int)Rune.GetNumericValue(new Rune(point))).ToArray();
        // One script only (a Unicode digit block is ten consecutive code points, so its zero is
        // the script), at most three digits, no padding: "52", "\u0665\u0662".
        if (digits.Length > 3 || digits.Select((point, index) => point - values[index]).Distinct().Count() != 1 || (digits.Length > 1 && values[0] == 0)) return null;
        int[] after = points[end..], before = points[..start].Reverse().ToArray();
        bool SignOf(int[] side)
        {
            bool result = Sign(FromCodePoints(side));
            trace?.Invoke("sign", FromCodePoints(side), result);
            return result;
        }
        bool Negative(int index)
        {
            // The character before index, skipping invisible direction marks (LRM, ALM).
            int at = index - 1;
            while (at >= 0 && Rune.GetUnicodeCategory(new Rune(points[at])) == System.Globalization.UnicodeCategory.Format) at--;
            bool result = at >= 0 && InSet(MinusSigns, points[at]);
            trace?.Invoke("negative", index, result);
            return result;
        }
        if (!(SignOf(after) || SignOf(before))) return null;
        int position = start;
        if (Negative(position)) return null;
        if (!SignOf(after))                 // "%52" / "% 52": the sign comes first
        {
            position -= before.Length > 0 && InSet(Spaces, before[0]) ? 2 : 1;
            if (Negative(position)) return null;
        }
        int level = values.Aggregate(0, (sum, digit) => sum * 10 + digit);
        return level <= 100 ? level : null;
    }

    /// <summary>_battery_any_language: the image and container tooltips and the container's text
    /// must hold the same one percentage. Charging stays unknown: the translated words saying
    /// "charging" or "power saving" are not known. Throws the shape errors described above.</summary>
    public static (int Level, bool? Charging)? BatteryAnyLanguage(JsonElement columns)
    {
        JsonElement image = Index(Key(Index(columns, 4), "items"), 0), container = Index(Key(Index(columns, 6), "items"), 0);
        if (Text(Key(image, "type")) != "Image" || Text(Key(container, "type")) != "Container") return null;
        var block = Index(Key(container, "items"), 0);
        if (Text(Key(block, "type")) != "TextBlock") return null;
        int?[] levels = [LevelAnyLanguage(Text(Get(image, "tooltip"))), LevelAnyLanguage(Text(Get(container, "tooltip"))), LevelAnyLanguage(Text(Get(block, "text")))];
        return levels.Distinct().Count() == 1 && levels[0] is int level ? (level, null) : null;
    }

    // Phone Link fills "Battery {0} remaining[, charging | , power saving]" with the percentage
    // formatted by the Windows region: "24%", "24 %" (lt-LT, fr-FR, de-DE), "%24" (tr-TR),
    // "% 24" (eu-ES) or "24\u066a" (ur-IN, ar-SO); the space may be a no-break or narrow
    // no-break one (76812ee7, 5eb85a4f).
    [GeneratedRegex("\\ABattery (?:(?<after>[0-9]{1,3})[ \u00a0\u202f]?[%\u066a]|[%\u066a][ \u00a0\u202f]?(?<before>[0-9]{1,3})) remaining(?:(?<charging>, charging)|, power saving)?\\z", RegexOptions.CultureInvariant)]
    private static partial Regex EnglishBattery();

    public static (int Level, bool? Charging)? BatteryFromCard(JsonElement card, bool english = true)
    {
        var body = Get(card, "body");
        if (body.ValueKind != JsonValueKind.Array || body.GetArrayLength() <= 5) return null;
        var row = body[5];
        if (Text(Get(row, "type")) != "ColumnSet") return null;
        var columns = Get(row, "columns");
        if (!english)
        {
            try { return BatteryAnyLanguage(columns); }
            catch (Exception error) when (IsShapeError(error)) { return null; }
        }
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
            var match = EnglishBattery().Match(label!);
            if (!match.Success) return null;
            string digits = match.Groups["after"].Success ? match.Groups["after"].Value : match.Groups["before"].Value;
            if (!int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int level) || level > 100) return null;
            // Bare "remaining" and "power saving" prove percentage, not charger state. Only
            // explicitly reported charging is known.
            (int Level, bool? Charging) value = (level, match.Groups["charging"].Success ? true : null);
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
