using System.Text;

namespace HaloBattery.Core.Providers.Generic;

internal static class HidProductIdentity
{
    // Python str.split() also recognizes the four ASCII information separators.
    internal static string CollapseWhitespace(string text)
    {
        var result = new StringBuilder(text.Length); bool gap = false;
        foreach (char ch in text)
        {
            if (char.IsWhiteSpace(ch) || ch is >= '\u001c' and <= '\u001f') { gap = result.Length != 0; continue; }
            if (gap) result.Append(' ');
            gap = false; result.Append(ch);
        }
        return result.ToString();
    }

    // Exact full case-fold equality against a reviewed ASCII identity. These are
    // all Unicode full-fold expansions whose entire result is ASCII. Other
    // non-ASCII runes cannot equal an ASCII target (notably dotted/dotless I).
    internal static bool CaseFoldEqualsAscii(string text, string expected)
    {
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            int value = rune.Value;
            if (value <= 127) { result.Append(value is >= 'A' and <= 'Z' ? (char)(value + 32) : (char)value); continue; }
            string? folded = value switch
            {
                0x00df or 0x1e9e => "ss", 0x017f => "s", 0x212a => "k",
                0xfb00 => "ff", 0xfb01 => "fi", 0xfb02 => "fl", 0xfb03 => "ffi",
                0xfb04 => "ffl", 0xfb05 or 0xfb06 => "st", _ => null
            };
            if (folded is null) return false;
            result.Append(folded);
        }
        return string.Equals(result.ToString(), expected.ToLowerInvariant(), StringComparison.Ordinal);
    }
}
