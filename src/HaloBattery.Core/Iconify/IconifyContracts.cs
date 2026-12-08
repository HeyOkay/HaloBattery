using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HaloBattery.Core.Iconify;

public sealed record CatalogRequest(long Id, string Action, string? DeviceKey = null,
    string Query = "", int Start = 0, int Size = 40, string? IconId = null);

internal sealed class CatalogFailure(string code, string message) : Exception(message)
{
    internal string Code { get; } = code;
}

// Python json.dumps(sort_keys=True, ensure_ascii=False, separators=(',', ':')).
// Metadata and source identities never depend on framework reflection/serializer contracts.
internal static class IconifyJson
{
    internal static string Hash(JsonNode node) => Convert.ToHexStringLower(SHA256.HashData(Bytes(node)));
    internal static byte[] Bytes(JsonNode node) { var s = new StringBuilder(); Write(s, node); return Encoding.UTF8.GetBytes(s.ToString()); }
    private static void Write(StringBuilder b, JsonNode? n)
    {
        if (n is JsonObject o)
        {
            b.Append('{'); bool first = true;
            foreach (var p in o.OrderBy(p => p.Key, ScalarOrder.Instance))
            { if (!first) b.Append(','); first = false; String(b, p.Key); b.Append(':'); Write(b, p.Value); }
            b.Append('}');
        }
        else if (n is JsonArray a)
        { b.Append('['); for (int i = 0; i < a.Count; i++) { if (i != 0) b.Append(','); Write(b, a[i]); } b.Append(']'); }
        else if (n is null) b.Append("null");
        else
        {
            using var d = JsonDocument.Parse(n.ToJsonString()); var e = d.RootElement;
            if (e.ValueKind == JsonValueKind.String) String(b, e.GetString()!); else b.Append(e.GetRawText());
        }
    }
    private static void String(StringBuilder b, string s)
    {
        b.Append('"');
        foreach (var r in s.EnumerateRunes())
        {
            switch (r.Value)
            { case 34: b.Append("\\\""); break; case 92: b.Append("\\\\"); break; case 8: b.Append("\\b"); break;
              case 12: b.Append("\\f"); break; case 10: b.Append("\\n"); break; case 13: b.Append("\\r"); break; case 9: b.Append("\\t"); break;
              default: if (r.Value < 32) b.Append("\\u").Append(r.Value.ToString("x4", CultureInfo.InvariantCulture)); else b.Append(r.ToString()); break; }
        }
        b.Append('"');
    }
    private sealed class ScalarOrder : IComparer<string>
    {
        internal static readonly ScalarOrder Instance = new();
        public int Compare(string? x, string? y)
        {
            var a = (x ?? "").EnumerateRunes().GetEnumerator(); var b = (y ?? "").EnumerateRunes().GetEnumerator();
            while (true) { bool aa = a.MoveNext(), bb = b.MoveNext(); if (!aa || !bb) return aa.CompareTo(bb); int c = a.Current.Value.CompareTo(b.Current.Value); if (c != 0) return c; }
        }
    }
    internal static string Text(JsonNode? n, string key, string fallback = "") => n?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : fallback;
    internal static bool Digest(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static (string Prefix, string Name) Parts(string id)
    {
        var p = id.Split(':');
        if (p.Length != 2 || !Regex.IsMatch(p[0], "^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant) ||
            !Regex.IsMatch(p[1], "^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant) || id.Length > 258)
            throw new CatalogFailure("invalid_request", "Invalid icon ID.");
        return (p[0], p[1]);
    }
    internal static JsonObject Parse(byte[] bytes, int depth = 64)
    {
        using var d = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = depth });
        Check(d.RootElement);
        return JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { MaxDepth = depth }) as JsonObject
            ?? throw new CatalogFailure("api_error", "Expected a JSON object.");
    }
    private static void Check(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        { var names = new HashSet<string>(StringComparer.Ordinal); foreach (var p in e.EnumerateObject()) { if (!names.Add(p.Name)) throw new CatalogFailure("api_error", "Duplicate JSON property."); Check(p.Value); } }
        else if (e.ValueKind == JsonValueKind.Array) foreach (var v in e.EnumerateArray()) Check(v);
    }
    internal static double Number(JsonNode? n, double fallback)
    { if (n is null) return fallback; using var document = JsonDocument.Parse(n.ToJsonString()); if (!document.RootElement.TryGetDouble(out double d) || !double.IsFinite(d)) throw new CatalogFailure("api_error", "Invalid numeric source field."); return d; }
    internal static JsonNode Numeric(double d)
    {
        if (d == Math.Truncate(d)) return JsonValue.Create((long)d)!;
        string number = d.ToString("R", CultureInfo.InvariantCulture).ToLowerInvariant();
        int e = number.IndexOf('e');
        if (e >= 0) { int exponent = int.Parse(number[(e + 1)..], CultureInfo.InvariantCulture); number = number[..e] + "e" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture); }
        return JsonNode.Parse(number)!;
    }
}

