using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace HaloBattery.Core.Config;

/// <summary>Shared legacy input boundary; output is always strict JSON.</summary>
public static class TolerantJson
{
    private static readonly string[] NonfiniteLiterals = ["-Infinity", "Infinity", "NaN"];
    public static JsonSerializerOptions ReadOptions => new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static JsonNode? Parse(string text) => ParseCore(text, preserveNonfiniteNumbers: false);

    /// <summary>
    /// Temporary numeric view for history's field-specific coercion. Bare nonfinite
    /// literals and overflowing fractional numbers become numeric strings, retaining
    /// their distinction from explicit null. Never use this as a persisted document.
    /// </summary>
    internal static JsonNode? ParseNumericDocument(string text) => ParseCore(text, preserveNonfiniteNumbers: true);

    private static JsonNode? ParseCore(string text, bool preserveNonfiniteNumbers)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.StartsWith('\uFEFF'))
        {
            text = text[1..];
        }

        using var document = JsonDocument.Parse(ReplaceBareNonfinite(text, preserveNonfiniteNumbers), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
            MaxDepth = 128
        });
        try
        {
            return Copy(document.RootElement, preserveNonfiniteNumbers);
        }
        catch (InvalidOperationException error)
        {
            throw new JsonException("Invalid JSON string encoding.", error);
        }
    }

    public static string Serialize(JsonNode? value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            MaxDepth = 128
        }))
        {
            Write(writer, value);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static JsonNode? Copy(JsonElement element, bool preserveNonfiniteNumbers)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var result = new JsonObject();
            // Python's dictionary decoder keeps the last duplicate property.
            foreach (var item in element.EnumerateObject())
            {
                result[item.Name] = Copy(item.Value, preserveNonfiniteNumbers);
            }

            return result;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            var result = new JsonArray();
            foreach (var item in element.EnumerateArray())
            {
                result.Add(Copy(item, preserveNonfiniteNumbers));
            }

            return result;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            _ = element.GetString(); // Validate escaped Unicode before publishing a lazy node.
        }

        if (element.ValueKind == JsonValueKind.Number && !FiniteNumber(element))
        {
            return preserveNonfiniteNumbers ? JsonValue.Create(element.GetRawText()) : null;
        }

        // Keep numeric lexemes: huge integers must not round through double.
        return JsonValue.Create(element.Clone());
    }

    private static bool FiniteNumber(JsonElement value)
    {
        var raw = value.GetRawText();
        return raw.IndexOfAny(['.', 'e', 'E']) < 0 || (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number));
    }

    private static void Write(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                return;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var pair in obj)
                {
                    writer.WritePropertyName(pair.Key);
                    Write(writer, pair.Value);
                }

                writer.WriteEndObject();
                return;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                return;
            case JsonValue value:
                if (value.TryGetValue<JsonElement>(out var element))
                {
                    if (element.ValueKind == JsonValueKind.Number && !FiniteNumber(element))
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        element.WriteTo(writer);
                    }

                    return;
                }

                if ((value.TryGetValue<double>(out var d) && !double.IsFinite(d)) || (value.TryGetValue<float>(out var f) && !float.IsFinite(f)))
                {
                    writer.WriteNullValue();
                    return;
                }

                value.WriteTo(writer);
                return;
            default:
                throw new JsonException("Unsupported JSON node.");
        }
    }

    private static string ReplaceBareNonfinite(string text, bool preserveNonfiniteNumbers)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var start = i;
            if (text[i] == '"')
            {
                i++;
                while (i < text.Length)
                {
                    if (text[i++] == '\\')
                    {
                        if (i < text.Length)
                        {
                            i++;
                        }
                    }
                    else if (text[i - 1] == '"')
                    {
                        break;
                    }
                }
            }
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                i += 2;
                while (i < text.Length && text[i] is not ('\r' or '\n'))
                    i++;
            }
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/'))
                    i++;
                i = Math.Min(text.Length, i + 2);
            }
            else
            {
                var replaced = false;
                foreach (var literal in NonfiniteLiterals)
                {
                    var end = i + literal.Length;
                    if (text.AsSpan(i).StartsWith(literal, StringComparison.Ordinal) && (i == 0 || IsBoundary(text[i - 1])) && (end == text.Length || IsBoundary(text[end])))
                    {
                        if (preserveNonfiniteNumbers)
                        {
                            // Bare object names are still invalid JSON. Quoting must only
                            // adapt numeric values, never repair an unquoted property name.
                            if (FollowedByColon(text, end))
                            {
                                result.Append(literal);
                            }
                            else
                            {
                                result.Append('"').Append(literal).Append('"');
                            }
                        }
                        else
                        {
                            result.Append("null");
                        }
                        i = end;
                        replaced = true;
                        break;
                    }
                }

                if (replaced)
                {
                    continue;
                }

                i++;
            }

            result.Append(text.AsSpan(start, i - start));
        }

        return result.ToString();
    }

    private static bool FollowedByColon(string text, int position)
    {
        while (position < text.Length)
        {
            if (char.IsWhiteSpace(text[position]))
            {
                position++;
                continue;
            }
            if (text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                position += 2;
                while (position < text.Length && text[position] is not ('\r' or '\n'))
                {
                    position++;
                }
                continue;
            }
            if (text[position] == '/' && position + 1 < text.Length && text[position + 1] == '*')
            {
                position += 2;
                while (position + 1 < text.Length && !(text[position] == '*' && text[position + 1] == '/'))
                {
                    position++;
                }
                position = Math.Min(text.Length, position + 2);
                continue;
            }
            return text[position] == ':';
        }
        return false;
    }

    private static bool IsBoundary(char value) => char.IsWhiteSpace(value) || value is '[' or ']' or '{' or '}' or ':' or ',' or '/';
}
