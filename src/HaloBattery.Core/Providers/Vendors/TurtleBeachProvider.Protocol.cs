using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed record TurtleBeachJsonDocument(JsonElement Value, IReadOnlyDictionary<string, string> NonFiniteNumbers);

public sealed partial class TurtleBeachProvider
{
    public static byte[] RaceFrame(int commandId, byte[]? payload = null)
    {
        payload ??= []; int length = payload.Length + 2;
        return [5, 0x5a, (byte)(length & 255), (byte)((length >> 8) & 255), (byte)(commandId & 255), (byte)((commandId >> 8) & 255), .. payload];
    }
    public static byte[] CoapGet(string path)
    {
        // Python len(str) counts Unicode scalars, then ASCII encode rejects them;
        // no Uri escaping, character replacement or guessed path fallback.
        if (path.Any(c => c > 127)) throw new ArgumentException("CoAP source paths must be ASCII.", nameof(path));
        int option = 0xb0 | path.Length;
        if (option > 255) throw new ArgumentOutOfRangeException(nameof(path));
        return [0x40, 1, 0, 1, (byte)option, .. Encoding.ASCII.GetBytes(path)];
    }
    public static byte[] StripFrames(IEnumerable<byte[]> frames)
    {
        using var output = new MemoryStream();
        foreach (var frame in frames)
        {
            if (frame.Length < 3 || frame[0] != ReportIdIn) continue;
            int count = Math.Min(frame[1], frame.Length - 3); output.Write(frame, 3, count);
        }
        return output.ToArray();
    }
    public static IReadOnlyList<TurtleBeachJsonDocument> JsonDocuments(ReadOnlySpan<byte> blob)
    {
        var documents = new List<TurtleBeachJsonDocument>(); int i = 0;
        while (i < blob.Length)
        {
            int found = blob[i..].IndexOf("{\""u8); if (found < 0) break;
            int start = i + found, depth = 0, end = -1; bool inString = false, escaped = false;
            for (int j = start; j < blob.Length; j++)
            {
                byte c = blob[j];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == 0x5c) escaped = true;
                    else if (c == 0x22) inString = false;
                }
                else if (c == 0x22) inString = true;
                else if (c == 0x7b) depth++;
                else if (c == 0x7d) { if (--depth == 0) { end = j + 1; break; } }
                else if (c < 0x20) break;
            }
            if (end < 0) { i = start + 1; continue; }
            var candidate = blob[start..end]; bool ascii = true;
            foreach (byte value in candidate) if (value > 127) { ascii = false; break; }
            if (ascii)
            {
                try
                {
                    var (json, nonFinite) = RewriteNonFinite(candidate);
                    using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 1024 });
                    using var buffer = new MemoryStream();
                    using (var writer = new Utf8JsonWriter(buffer)) WriteDocument(writer, document.RootElement, "", nonFinite);
                    using var normalized = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 1024 });
                    documents.Add(new(normalized.RootElement.Clone(), nonFinite));
                }
                catch (JsonException) { }
            }
            i = end;
        }
        return documents;
    }
    private sealed class JsonContainer(string path, bool isObject)
    { public string Path = path; public bool IsObject = isObject; public string? Property; public int Index; }
    private static string Pointer(string key) => key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    private static (byte[] Json, IReadOnlyDictionary<string, string> NonFinite) RewriteNonFinite(ReadOnlySpan<byte> candidate)
    {
        using var buffer = new MemoryStream(); var offsets = new Dictionary<long, string>(); bool inString = false, escaped = false;
        for (int i = 0; i < candidate.Length; i++)
        {
            byte value = candidate[i];
            if (!inString)
            {
                int count = 0; string? kind = null;
                if (candidate[i..].StartsWith("-Infinity"u8)) { count = 9; kind = "-inf"; }
                else if (candidate[i..].StartsWith("Infinity"u8)) { count = 8; kind = "inf"; }
                else if (candidate[i..].StartsWith("NaN"u8)) { count = 3; kind = "nan"; }
                if (kind is not null)
                { offsets[buffer.Position] = kind; buffer.Write("null"u8); i += count - 1; continue; }
            }
            buffer.WriteByte(value);
            if (inString)
            { if (escaped) escaped = false; else if (value == 0x5c) escaped = true; else if (value == 0x22) inString = false; }
            else if (value == 0x22) inString = true;
        }
        var json = buffer.ToArray(); var numbers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (offsets.Count == 0) return (json, numbers);
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = 1024 }); var stack = new List<JsonContainer>();
        string ValuePath()
        {
            if (stack.Count == 0) return "";
            var parent = stack[^1]; string path = parent.Path + "/" + (parent.IsObject ? Pointer(parent.Property!) : (parent.Index++).ToString(CultureInfo.InvariantCulture));
            // Duplicate object properties replace their entire old subtree,
            // including any non-finite fields it used to contain.
            foreach (string old in numbers.Keys.Where(k => k == path || k.StartsWith(path + "/", StringComparison.Ordinal)).ToArray()) numbers.Remove(old);
            return path;
        }
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName) { stack[^1].Property = reader.GetString()!; continue; }
            if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray) { stack.RemoveAt(stack.Count - 1); continue; }
            string path = ValuePath();
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) stack.Add(new(path, reader.TokenType == JsonTokenType.StartObject));
            else if (offsets.TryGetValue(reader.TokenStartIndex, out string? kind)) numbers[path] = kind;
        }
        return (json, numbers);
    }
    private static void WriteDocument(Utf8JsonWriter writer, JsonElement value, string path, IReadOnlyDictionary<string, string> nonFinite)
    {
        // JsonElement cannot represent Python json.loads' NaN/Infinity numbers.
        // The separate typed path metadata preserves their meaning; Value uses
        // the golden exporter's explicit {"float":"..."} representation. A real
        // object with that shape is never inferred to be a non-finite number.
        if (nonFinite.TryGetValue(path, out string? kind))
        { writer.WriteStartObject(); writer.WriteString("float", kind); writer.WriteEndObject(); return; }
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject(); var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var item in value.EnumerateObject()) properties[item.Name] = item.Value;
            foreach (var item in properties) { writer.WritePropertyName(item.Key); WriteDocument(writer, item.Value, path + "/" + Pointer(item.Key), nonFinite); }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        { writer.WriteStartArray(); int index = 0; foreach (var item in value.EnumerateArray()) WriteDocument(writer, item, path + "/" + (index++).ToString(CultureInfo.InvariantCulture), nonFinite); writer.WriteEndArray(); }
        else value.WriteTo(writer);
    }
    private static bool Truth(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.False => false,
        JsonValueKind.String => value.GetString()!.Length != 0, JsonValueKind.Array => value.GetArrayLength() != 0,
        JsonValueKind.Object => value.EnumerateObject().Any(), JsonValueKind.Number => value.GetDouble() != 0, _ => true
    };
    private static bool IsGsi(JsonElement document)
    {
        if (document.ValueKind != JsonValueKind.Object) throw new ArgumentException("A Turtle Beach document must be an object.");
        document.TryGetProperty("UP", out var tag);
        if (!Truth(tag)) document.TryGetProperty("OR", out tag);
        return tag.ValueKind == JsonValueKind.String && tag.GetString() == "GSI";
    }
    private static int? PythonLevel(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean() ? 1 : 0;
        if (value.ValueKind == JsonValueKind.Number)
        {
            string raw = value.GetRawText();
            if (raw.IndexOfAny(['.', 'e', 'E']) < 0)
                return BigInteger.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer) && integer >= 0 && integer <= 100 ? (int)integer : null;
            double number = value.GetDouble();
            if (double.IsInfinity(number)) throw new OverflowException("Python int cannot convert infinity.");
            if (double.IsNaN(number)) return null;
            number = Math.Truncate(number); return number >= 0 && number <= 100 ? (int)number : null;
        }
        if (value.ValueKind != JsonValueKind.String) return null;
        string text = value.GetString()!; var runes = text.EnumerateRunes().ToArray(); int start = 0, end = runes.Length;
        // Python's numeric string conversion accepts Unicode whitespace, decimal
        // digits and internal underscores, but never decimal points or exponents.
        while (start < end && Rune.IsWhiteSpace(runes[start])) start++;
        while (end > start && Rune.IsWhiteSpace(runes[end - 1])) end--;
        var digits = new StringBuilder();
        if (start < end && runes[start].Value is '+' or '-') digits.Append((char)runes[start++].Value);
        bool digitBefore = false;
        for (int i = start; i < end; i++)
        {
            Rune rune = runes[i];
            if (rune.Value == '_') { if (!digitBefore || i + 1 == end) return null; digitBefore = false; continue; }
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.DecimalDigitNumber) return null;
            digits.Append((char)('0' + (int)Rune.GetNumericValue(rune))); digitBefore = true;
        }
        return digitBefore && BigInteger.TryParse(digits.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0 && parsed <= 100 ? (int)parsed : null;
    }
    public static (int? Level, string? Name) StatusFromDocuments(IEnumerable<JsonElement> documents)
    {
        int? level = null; string? name = null;
        foreach (var document in documents)
        {
            if (!IsGsi(document) || !document.TryGetProperty("KVP", out var kvp) || kvp.ValueKind != JsonValueKind.Object) continue;
            if (kvp.TryGetProperty("220", out var title) && title.ValueKind == JsonValueKind.String && title.GetString() is { Length: > 0 } text) name = text;
            if (kvp.TryGetProperty("240", out var value) && PythonLevel(value) is int fresh) level = fresh;
        }
        return (level, name);
    }
    public static (int? Level, string? Name) StatusFromDocuments(IEnumerable<TurtleBeachJsonDocument> documents)
    {
        int? level = null; string? name = null;
        foreach (var record in documents)
        {
            var document = record.Value;
            if (!IsGsi(document) || !document.TryGetProperty("KVP", out var kvp) || kvp.ValueKind != JsonValueKind.Object) continue;
            if (kvp.TryGetProperty("220", out var title) && title.ValueKind == JsonValueKind.String && title.GetString() is { Length: > 0 } text) name = text;
            if (!kvp.TryGetProperty("240", out var value)) continue;
            if (record.NonFiniteNumbers.TryGetValue("/KVP/240", out string? kind))
            { if (kind != "nan") throw new OverflowException("Python int cannot convert infinity."); continue; }
            if (PythonLevel(value) is int fresh) level = fresh;
        }
        return (level, name);
    }
    public static bool? ChargingFromDocuments(IEnumerable<TurtleBeachJsonDocument> documents) => ChargingFromDocuments(documents.Select(d => d.Value));
    public static bool? ChargingFromDocuments(IEnumerable<JsonElement> documents)
    {
        foreach (var document in documents.Reverse())
        {
            if (!IsGsi(document) || !document.TryGetProperty("KVP", out var kvp) || kvp.ValueKind != JsonValueKind.Object || !kvp.TryGetProperty("250", out var value) || value.ValueKind == JsonValueKind.Null) continue;
            return value.ValueKind == JsonValueKind.String ? value.GetString() == "1" : value.ValueKind == JsonValueKind.Number && value.GetRawText() == "1";
        }
        return null;
    }
    public static TurtleBeachJsonDocument? StatusRecord(IEnumerable<byte[]> frames)
    {
        var documents = JsonDocuments(StripFrames(frames));
        foreach (var doc in documents.Reverse())
            if (doc.Value.TryGetProperty("KVP", out var kvp) && kvp.ValueKind == JsonValueKind.Object && (kvp.TryGetProperty("240", out _) || kvp.TryGetProperty("220", out _))) return doc;
        return documents.Count != 0 ? documents[^1] : null;
    }
    public static bool IsVendorInterface(HidDeviceInfo info) => info.UsagePage == VendorUsagePage && info.Usage == VendorUsage;
}
