using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace HaloBattery.Core.Rendering;

/// <summary>Verified, offline selected master. The caller owns its bounded byte array.</summary>
public sealed record VerifiedPreviewGlyphData(byte[] MasterPng, string Mode,
    string? BuiltinKind = null, string? RendererRevision = null);

/// <summary>Reads existing Python selected assets; never downloads, migrates or writes a profile.</summary>
public static class VerifiedPreviewGlyph
{
    public static VerifiedPreviewGlyphData? Load(string dataDir, string assetId, string? verifiedCatalogRoot = null)
    {
        if (string.IsNullOrWhiteSpace(dataDir) || assetId is null || assetId.Length != 64 || assetId.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))) return null;
        try
        {
            string root = Path.GetFullPath(Path.Combine(dataDir, "iconify", "assets"));
            string directory = Path.GetFullPath(Path.Combine(root, assetId));
            if (!directory.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
            string metadataPath = Path.Combine(directory, "metadata.json"), pngPath = Path.Combine(directory, "glyph.png");
            if (!SafeFile(metadataPath, 2 * 1024 * 1024) || !SafeFile(pngPath, 2 * 1024 * 1024)) return null;
            using var document = JsonDocument.Parse(File.ReadAllBytes(metadataPath), new JsonDocumentOptions { MaxDepth = 64 });
            var metadata = document.RootElement;
            if (metadata.ValueKind != JsonValueKind.Object || !UniqueKeys(metadata)) return null;
            string? Get(string name) => metadata.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            string? revision = Get("renderer_revision"), format = Get("asset_revision"), icon = Get("icon_id");
            if (Get("asset_id") != assetId || revision is not ("direct2d-static-centre-v1" or "direct2d-static-centre-v2" or "direct2d-static-centre-v3") || !ValidIconId(icon)) return null;
            string expected;
            using (var buffer = new MemoryStream())
            {
                using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                {
                    writer.WriteStartArray();
                    if (format == "iconify-selection-v2")
                    {
                        writer.WriteStringValue("iconify-selection-v2");
                        WriteCanonical(writer, metadata, skipSelectionFields: true);
                    }
                    else if (format is null or "iconify-source-v1")
                    {
                        // Old IDs also require the original reviewed catalog evidence.
                        if (!VerifyHistorical(verifiedCatalogRoot, metadata, icon!)) return null;
                        string? sourceHash = Get("source_hash");
                        if (sourceHash is null || sourceHash.Length != 64 || sourceHash.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))) return null;
                        writer.WriteStringValue("iconify-source-v1"); writer.WriteStringValue(icon);
                        writer.WriteStringValue(sourceHash); writer.WriteStringValue(revision);
                    }
                    else return null;
                    writer.WriteEndArray();
                }
                expected = Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
            }
            if (expected != assetId) return null;
            byte[] png = File.ReadAllBytes(pngPath);
            if (png.Length > 2 * 1024 * 1024 || Convert.ToHexStringLower(SHA256.HashData(png)) != Get("png_sha256")) return null;
            string mode = Get("color_mode") ?? (revision == "direct2d-static-centre-v3" && png.Length > 25 && png[25] == 6 ?
                png.Length > 23 && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)) == 2048 ? "mixed" : "color" : "monochrome");
            SettingsPreviewRenderer.ValidateCustomMaster(png, mode, revision);
            string? builtin = mode == "monochrome" ? Builtin(icon!) : null;
            return new(png, mode, builtin, revision);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException or KeyNotFoundException or OverflowException or System.Runtime.InteropServices.ExternalException)
        {
            return null;
        }
    }

    private static bool VerifyHistorical(string? catalogRoot, JsonElement metadata, string icon)
    {
        if (catalogRoot is null) return false;
        string[] names = icon.Split(':');
        JsonElement? found = ReadCatalogValue(Path.Combine(catalogRoot, "registry.json.gz"),
            "dc336b03f48bdc02287dbf62eb9fd06e5d007d2dc672f9e08a673cbd74594695", ["collections", names[0]]);
        if (found is not { } entry || !UniqueKeys(entry)) return false;
        string expectedName = names[0] + ".json.gz";
        if (entry.GetProperty("icons_manifest").GetString() != expectedName) return false;
        int count = entry.GetProperty("icons_count").GetInt32();
        if (count is <= 0 or > 60000) return false;
        var hash = ReadCatalogValue(Path.Combine(catalogRoot, "manifests", expectedName),
            entry.GetProperty("icons_sha256").GetString()!, [names[1]], count);
        if (hash is not { } sourceHash || !metadata.TryGetProperty("source_hash", out var savedHash) || sourceHash.GetString() != savedHash.GetString()) return false;
        foreach (string key in new[] { "author", "license", "license_text", "notices", "provenance" })
        {
            if (!metadata.TryGetProperty(key, out var saved)) return false;
            if (entry.TryGetProperty(key, out var proof)) { if (!CanonicalEqual(saved, proof)) return false; }
            else if (key == "notices") { if (saved.ValueKind != JsonValueKind.Array || saved.GetArrayLength() != 0) return false; }
            else if (key == "provenance") { if (saved.ValueKind != JsonValueKind.Object || saved.EnumerateObject().Any()) return false; }
            else return false;
        }
        return metadata.GetProperty("collection").GetString() == entry.GetProperty("name").GetString();
    }

    // Stream the verified metadata/index. Only a selected collection record and a
    // single fingerprint survive; never retain the global 400,056-icon registry.
    private static JsonElement? ReadCatalogValue(string path, string expectedHash, string[] keys, int? expectedCount = null)
    {
        if (!SafeFile(path, 8 * 1024 * 1024)) return null;
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexStringLower(SHA256.HashData(input)) != expectedHash) return null;
        input.Position = 0;
        using var zip = new GZipStream(input, CompressionMode.Decompress);
        byte[] buffer = new byte[16384]; int filled = 0, total = 0, count = 0;
        bool final = false;
        var state = new JsonReaderState(new JsonReaderOptions { MaxDepth = 64 });
        var names = new string?[65];
        JsonElement? result = null;
        while (true)
        {
            if (!final)
            {
                if (filled == buffer.Length)
                {
                    if (buffer.Length >= 4 * 1024 * 1024) throw new InvalidDataException("Catalog token exceeds its bounded selection budget.");
                    Array.Resize(ref buffer, buffer.Length * 2);
                }
                int read = zip.Read(buffer.AsSpan(filled));
                filled += read; total += read; final = read == 0;
                if (total > 24 * 1024 * 1024) throw new InvalidDataException("Catalog exceeds its source budget.");
            }
            var reader = new Utf8JsonReader(buffer.AsSpan(0, filled), final, state);
            int consumed; JsonReaderState next;
            while (true)
            {
                var before = reader.CurrentState; int beforeBytes = (int)reader.BytesConsumed;
                if (!reader.Read()) { consumed = (int)reader.BytesConsumed; next = reader.CurrentState; break; }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    string name = reader.GetString()!; names[reader.CurrentDepth] = name;
                    if (expectedCount.HasValue && reader.CurrentDepth == 1)
                    {
                        if (!ValidName(name)) throw new InvalidDataException("Invalid verified icon name.");
                        count++;
                    }
                    continue;
                }
                if (expectedCount.HasValue && reader.CurrentDepth == 1 && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.String || !Digest(reader.GetString())) throw new InvalidDataException("Invalid verified icon fingerprint.");
                }
                bool match = reader.CurrentDepth == keys.Length && reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray) &&
                    keys.Select((name, i) => names[i + 1] == name).All(equal => equal);
                if (!match) continue;
                if (!JsonDocument.TryParseValue(ref reader, out var document))
                {
                    consumed = beforeBytes; next = before; break;
                }
                using (document) result = document.RootElement.Clone();
                if (!expectedCount.HasValue) return result;
            }
            if (final)
            {
                if (consumed != filled) throw new InvalidDataException("Incomplete verified catalog.");
                return !expectedCount.HasValue || count == expectedCount.Value ? result : null;
            }
            buffer.AsSpan(consumed, filled - consumed).CopyTo(buffer); filled -= consumed; state = next;
        }
    }
    private static bool Digest(string? value) => value is { Length: 64 } && value.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9');
    private static bool ValidName(string value) => value.Length is > 0 and <= 128 && value[0] is (>= 'a' and <= 'z' or >= '0' and <= '9') && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static bool CanonicalEqual(JsonElement first, JsonElement second)
    {
        static byte[] Bytes(JsonElement value)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) WriteCanonical(writer, value);
            return buffer.ToArray();
        }
        return Bytes(first).AsSpan().SequenceEqual(Bytes(second));
    }

    private static bool SafeFile(string path, long maximum)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length <= 0 || file.Length > maximum || (file.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        // Selected masters are local profile files, never a redirected path outside it.
        for (var directory = file.Directory; directory is not null; directory = directory.Parent)
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }
    private static bool ValidIconId(string? value)
    {
        if (value is null || value.Length > 258) return false;
        string[] parts = value.Split(':');
        return parts.Length == 2 && parts.All(ValidName);
    }
    private static bool UniqueKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject()) if (!names.Add(property.Name) || !UniqueKeys(property.Value)) return false;
        }
        if (element.ValueKind == JsonValueKind.Array) foreach (var item in element.EnumerateArray()) if (!UniqueKeys(item)) return false;
        return true;
    }
    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value, bool skipSelectionFields = false)
    {
        // ensure_ascii=False in the source does not use a browser-oriented Unicode
        // block list. Preserve its exact UTF-8 bytes for the configured trust anchor.
        var output = new System.Text.StringBuilder();
        AppendValue(output, value, skipSelectionFields);
        writer.WriteRawValue(output.ToString(), skipInputValidation: false);
    }
    private static void AppendValue(System.Text.StringBuilder output, JsonElement value, bool skipSelectionFields = false)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                output.Append('{'); bool first = true;
                foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, PythonKeyOrder.Instance))
                {
                    if (skipSelectionFields && property.Name is "asset_id" or "acquired_utc") continue;
                    if (!first) output.Append(','); first = false;
                    AppendString(output, property.Name); output.Append(':'); AppendValue(output, property.Value);
                }
                output.Append('}'); break;
            case JsonValueKind.Array:
                output.Append('['); bool initial = true;
                foreach (var item in value.EnumerateArray()) { if (!initial) output.Append(','); initial = false; AppendValue(output, item); }
                output.Append(']'); break;
            case JsonValueKind.String: AppendString(output, value.GetString()!); break;
            case JsonValueKind.Number: output.Append(value.GetRawText()); break;
            case JsonValueKind.True: output.Append("true"); break;
            case JsonValueKind.False: output.Append("false"); break;
            case JsonValueKind.Null: output.Append("null"); break;
            default: throw new InvalidDataException("Invalid selected icon metadata.");
        }
    }
    private static void AppendString(System.Text.StringBuilder output, string text)
    {
        output.Append('"');
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '"': output.Append("\\\""); break;
                case '\\': output.Append("\\\\"); break;
                case '\b': output.Append("\\b"); break;
                case '\f': output.Append("\\f"); break;
                case '\n': output.Append("\\n"); break;
                case '\r': output.Append("\\r"); break;
                case '\t': output.Append("\\t"); break;
                default:
                    if (c < 32) output.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else if (char.IsSurrogate(c))
                    {
                        if (!char.IsHighSurrogate(c) || i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1])) throw new InvalidDataException("Invalid Unicode in selected metadata.");
                        output.Append(c).Append(text[++i]);
                    }
                    else output.Append(c);
                    break;
            }
        }
        output.Append('"');
    }
    private sealed class PythonKeyOrder : IComparer<string>
    {
        internal static readonly PythonKeyOrder Instance = new();
        public int Compare(string? first, string? second)
        {
            if (ReferenceEquals(first, second)) return 0;
            if (first is null) return -1; if (second is null) return 1;
            int a = 0, b = 0;
            while (a < first.Length && b < second.Length)
            {
                int left = char.ConvertToUtf32(first, a), right = char.ConvertToUtf32(second, b);
                if (left != right) return left.CompareTo(right);
                a += left > 65535 ? 2 : 1; b += right > 65535 ? 2 : 1;
            }
            return (first.Length - a).CompareTo(second.Length - b);
        }
    }
    private static string? Builtin(string icon) => icon switch
    {
        "lucide:headphones" => "headset", "lucide:mouse" => "mouse", "lucide:keyboard" => "keyboard", "lucide:gamepad-2" => "gamepad",
        "lucide:bluetooth" => "bluetooth", "lucide:mic" => "microphone", "lucide:speaker" => "speaker", "lucide:webcam" => "webcam",
        "lucide:heart-pulse" => "health", "lucide:house" => "smart_home", "lucide:watch" => "watch", "lucide:radar" => "tracker",
        "lucide:tv-minimal" => "display", "lucide:smartphone" => "phone", _ => null,
    };
}
