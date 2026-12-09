using System.Globalization;
using System.Numerics;
using System.Text.Json;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Tests.Golden;

public sealed record GoldenBytes(byte[] Bytes, string PythonType);
public sealed record GoldenTuple(IReadOnlyList<object?> Items);
public sealed record GoldenSet(IReadOnlyList<object?> Items);
public sealed record GoldenMap(IReadOnlyList<KeyValuePair<object?, object?>> Items);
public sealed record GoldenDataclass(string Name, IReadOnlyDictionary<string, object?> Fields);
public sealed record GoldenInvalidUnicode(string EscapedJson);
/// <summary>Lossless fixture types; byte lists, tuples and invalid scalar inputs stay distinct.</summary>
public static class GoldenValues
{
    public static object? Decode(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.String:
                try
                {
                    return value.GetString();
                }
                catch (InvalidOperationException)
                {
                    return new GoldenInvalidUnicode(value.GetRawText());
                }

            case JsonValueKind.Number:
                var raw = value.GetRawText();
                if (raw.IndexOfAny(['.', 'e', 'E']) >= 0)
                {
                    return value.GetDouble();
                }

                if (value.TryGetInt32(out var integer))
                {
                    return integer;
                }

                return BigInteger.Parse(raw, CultureInfo.InvariantCulture);
            case JsonValueKind.Array:
                return value.EnumerateArray().Select(Decode).ToArray();
            case JsonValueKind.Object:
                if (value.TryGetProperty("hex", out _))
                {
                    return DecodeBytes(value);
                }

                if (value.TryGetProperty("tuple", out var tuple))
                {
                    return new GoldenTuple(DecodeArray(tuple));
                }

                if (value.TryGetProperty("set", out var set))
                {
                    return new GoldenSet(DecodeArray(set));
                }

                if (value.TryGetProperty("map", out var map))
                {
                    return new GoldenMap(map.EnumerateArray().Select(pair => new KeyValuePair<object?, object?>(Decode(pair[0]), Decode(pair[1]))).ToArray());
                }

                if (value.TryGetProperty("float", out var number))
                {
                    return number.GetString() switch
                    {
                        "nan" => double.NaN,
                        "inf" => double.PositiveInfinity,
                        "-inf" => double.NegativeInfinity,
                        _ => throw new InvalidDataException("Unknown Python float marker.")};
                }

                if (value.TryGetProperty("dataclass", out var name))
                {
                    return new GoldenDataclass(name.GetString()!, DecodeObject(value.GetProperty("fields")));
                }

                return DecodeObject(value);
            default:
                throw new InvalidDataException("Unsupported JSON kind in golden data.");
        }
    }

    public static GoldenBytes DecodeBytes(JsonElement value)
    {
        RequireKeys(value, "hex", "length", "python_type");
        var type = value.GetProperty("python_type").GetString();
        if (type is not ("bytes" or "bytearray" or "list"))
        {
            throw new InvalidDataException("Unknown byte-container type.");
        }

        var hex = value.GetProperty("hex").GetString()!;
        string[] tokens = hex.Length == 0 ? [] : hex.Split(' ');
        var bytes = new byte[tokens.Length];
        for (var index = 0; index < tokens.Length; index++)
        {
            if (tokens[index].Length != 2 || !byte.TryParse(tokens[index], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[index]))
            {
                throw new InvalidDataException("Invalid golden hex token.");
            }
        }

        if (value.GetProperty("length").GetInt32() != bytes.Length)
        {
            throw new InvalidDataException("Golden byte length mismatch.");
        }

        return new(bytes, type!);
    }

    public static void Validate(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                Validate(item);
            }
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("hex", out _) && value.TryGetProperty("python_type", out _))
            {
                DecodeBytes(value);
                return;
            }

            if (value.TryGetProperty("dataclass", out var name))
            {
                RequireKeys(value, "dataclass", "fields");
                if (name.ValueKind != JsonValueKind.String || value.GetProperty("fields").ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException("Invalid dataclass marker.");
                }
            }
            else if (value.TryGetProperty("float", out var number) && value.EnumerateObject().Count() == 1)
            {
                if (number.GetString() is not ("nan" or "inf" or "-inf"))
                {
                    throw new InvalidDataException("Invalid float marker.");
                }
            }
            else if (value.TryGetProperty("tuple", out var tuple) || value.TryGetProperty("set", out tuple))
            {
                if (value.EnumerateObject().Count() != 1 || tuple.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("Invalid sequence marker.");
                }
            }
            else if (value.TryGetProperty("map", out var map) && value.EnumerateObject().Count() == 1)
            {
                if (map.ValueKind != JsonValueKind.Array || map.EnumerateArray().Any(pair => pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2))
                {
                    throw new InvalidDataException("Invalid nonstring-keyed map marker.");
                }
            }

            foreach (var property in value.EnumerateObject())
            {
                Validate(property.Value);
            }
        }
    }

    public static DeviceStatus DeviceStatus(JsonElement encoded)
    {
        var decoded = Decode(encoded) as GoldenDataclass ?? throw new InvalidDataException("Expected DeviceStatus dataclass.");
        if (decoded.Name != "DeviceStatus")
        {
            throw new InvalidDataException("Expected DeviceStatus type.");
        }

        var fields = decoded.Fields;
        string Text(string key) => (string)fields[key]!;
        bool Flag(string key) => (bool)fields[key]!;
        bool Optional(string key) => fields.ContainsKey(key) && Flag(key);
        return new(Text("key"), Text("name"), (int? )fields["level"], Flag("charging"), Flag("online"), Text("source"), Text("approx"), Text("kind"), Text("via"), Flag("wake_on_input"), Flag("charging_known"), Flag("polling_paused"), Flag("polling_stale"), Optional("full"), Optional("asleep"), Text("ui_message"), (IReadOnlyDictionary<string, object?>)fields["ui_params"]!);
    }

    public static void RequireKeys(JsonElement value, params string[] keys)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Expected a golden JSON object.");
        }

        var actual = value.EnumerateObject().Select(property => property.Name).ToArray();
        if (actual.Length != keys.Length || !actual.ToHashSet(StringComparer.Ordinal).SetEquals(keys))
        {
            throw new InvalidDataException("Golden object keys differ: " + string.Join(", ", actual));
        }
    }

    private static IReadOnlyList<object?> DecodeArray(JsonElement value) => value.EnumerateArray().Select(Decode).ToArray();
    private static IReadOnlyDictionary<string, object?> DecodeObject(JsonElement value) => value.EnumerateObject().ToDictionary(property => property.Name, property => Decode(property.Value), StringComparer.Ordinal);
}
