using System.Collections;
using System.Globalization;
using System.Numerics;

namespace HaloBattery.Core.Abstractions;

/// <summary>Diagnostic formatting from providers/base.py; never a protocol encoder.</summary>
public static class ProviderFormatting
{
    public static string Hexdump(IEnumerable? data, int limit = 32)
    {
        if (data is null) return "None";
        // Python list(data)[:limit] retains its negative-slice semantics.
        object?[] items = data.Cast<object?>().ToArray();
        int count = limit < 0 ? Math.Max(0, items.Length + limit) : Math.Min(items.Length, limit);
        return string.Join(' ', items.Take(count).Select(FormatHex));
    }

    private static string FormatHex(object? value)
    {
        BigInteger number = value switch
        {
            bool b => b ? BigInteger.One : BigInteger.Zero,
            byte n => n, sbyte n => n, short n => n, ushort n => n,
            int n => n, uint n => n, long n => n, ulong n => n,
            BigInteger n => n,
            _ => throw new FormatException("Hexdump items must be integers.")
        };
        string digits = BigInteger.Abs(number).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        if (digits.Length == 0) digits = "0";
        return number.Sign < 0 ? "-" + digits : digits.PadLeft(2, '0');
    }
}
