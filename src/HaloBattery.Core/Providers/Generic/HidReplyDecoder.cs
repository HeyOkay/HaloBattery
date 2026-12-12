namespace HaloBattery.Core.Providers.Generic;

// A bounded interpreter for byte predicates and fields, not per-vendor code.
// Scan offsets are relative to the cursor; every buffer access remains checked.
public static class HidReplyDecoder
{
    public static ParsedHidStatus? Parse(HidReplyParserDefinition parser, ReadOnlySpan<byte> reply,
        bool cable = false, bool allowFull = false, byte? command = null, IReadOnlyList<HidValueCurve>? curves = null)
    {
        ArgumentNullException.ThrowIfNull(parser);
        var bytes = NormalizeSpan(parser, reply);
        foreach (var rule in parser.Cases)
        {
            if (bytes.Length < rule.MinLength || rule.ExactLength is int exact && bytes.Length != exact)
                continue;
            if (rule.ScanFrom is int start)
            {
                for (int cursor = Math.Max(0, start); cursor < bytes.Length - rule.ScanTail; cursor++)
                {
                    if (!ChecksMatch(rule.Checks, bytes, cursor, cable, command)) continue;
                    var result = ParseMatch(rule, bytes, cursor, cable, allowFull, command, curves);
                    if (result is not null || rule.StopOnMatch) return result;
                }
            }
            else
            {
                foreach (int cursor in rule.Offsets)
                {
                    if (!ChecksMatch(rule.Checks, bytes, cursor, cable, command)) continue;
                    var result = ParseMatch(rule, bytes, cursor, cable, allowFull, command, curves);
                    if (result is not null || rule.StopOnMatch) return result;
                }
            }
        }
        return null;
    }

    public static byte[] Normalize(HidReplyParserDefinition parser, ReadOnlySpan<byte> reply)
    {
        ArgumentNullException.ThrowIfNull(parser);
        return NormalizeSpan(parser, reply).ToArray();
    }

    private static ReadOnlySpan<byte> NormalizeSpan(HidReplyParserDefinition parser, ReadOnlySpan<byte> bytes)
    {
        if (parser.StripPrefix is not { } strip || bytes.Length < strip.MinLength ||
            strip.Prefix.Length > bytes.Length || strip.Remove < 0 || strip.Remove > bytes.Length)
            return bytes;
        for (int index = 0; index < strip.Prefix.Length; index++)
            if (bytes[index] != strip.Prefix[index]) return bytes;
        return bytes[strip.Remove..];
    }

    private static ParsedHidStatus? ParseMatch(HidReplyCaseDefinition rule, ReadOnlySpan<byte> bytes,
        int cursor, bool cable, bool allowFull, byte? command, IReadOnlyList<HidValueCurve>? curves)
    {
        if (rule.Outcome == HidReplyOutcome.Asleep)
            return new(null, false, false, rule.ChargingKnown, Outcome: HidReplyOutcome.Asleep);
        if (!TryBoolean(rule.Connected, bytes, cursor, cable, online: true, fallback: true, out bool online))
            return null;
        // Link state is deliberately interpreted before validation in early-offline cases.
        if (!online && rule.EarlyOffline) return new(null, false, false, rule.ChargingKnown);
        if (!ChecksMatch(rule.ValidationChecks, bytes, cursor, cable, command)) return null;
        foreach (var check in rule.NumericChecks)
        {
            if (!TryNumber(check.Field, bytes, cursor, curves, out int checkedValue) ||
                check.Min is int min && checkedValue < min || check.Max is int max && checkedValue > max) return null;
        }
        int? level = null;
        if (rule.Level is { } levelField)
        {
            if (!TryNumber(levelField, bytes, cursor, curves, out int value)) return null;
            level = value;
        }
        if (!TryBoolean(rule.Charging, bytes, cursor, cable, online, fallback: false, out bool charging))
            return null;
        if (rule.Full is not null && (!rule.OnlyIfAllowFull || allowFull))
        {
            if (!TryBoolean(rule.Full, bytes, cursor, cable, online, fallback: false, out bool full))
                return null;
            if (full) { level = 100; charging = false; }
        }
        int? voltage = null;
        if (rule.Voltage is { } voltageField)
        {
            if (!TryNumber(voltageField, bytes, cursor, curves, out int value)) return null;
            voltage = value;
        }
        if (!online && rule.NullLevelOffline) level = null;
        int? model = null, transport = null;
        if (rule.Model is { } modelField)
        {
            if (!TryNumber(modelField, bytes, cursor, curves, out int value)) return null;
            model = value;
        }
        if (rule.Transport is { } transportField)
        {
            if (!TryNumber(transportField, bytes, cursor, curves, out int value)) return null;
            transport = value;
        }
        int? temperature = null;
        if (rule.Temperature is { } temperatureField)
        {
            if (!TryNumber(temperatureField, bytes, cursor, curves, out int value)) return null;
            temperature = value;
        }
        return new(level, charging, online, rule.ChargingKnown, voltage, Model: model, Transport: transport, Temperature: temperature);
    }

    internal static bool ChecksMatch(HidByteCheck[] checks, ReadOnlySpan<byte> bytes,
        int cursor, bool cable, byte? command)
    {
        foreach (var check in checks)
        {
            long index = (long)cursor + check.Offset;
            if (index < 0 || index >= bytes.Length) return false;
            int value = bytes[(int)index] & check.Mask;
            bool matches;
            if (check.EchoCommand)
            {
                if (command is null) return false;
                matches = value == (command.Value & check.Mask);
            }
            else
            {
                int[] allowed = cable && check.CableValues is not null ? check.CableValues : check.AllowedValues;
                matches = allowed.Length == 0 || Array.IndexOf(allowed, value) >= 0;
            }
            if (check.Negate) matches = !matches;
            if (!matches) return false;
        }
        return true;
    }

    private static bool TryNumber(HidNumericField field, ReadOnlySpan<byte> bytes, int cursor, IReadOnlyList<HidValueCurve>? curves, out int value)
    {
        value = 0;
        long index = (long)cursor + field.Offset;
        if (field.Size is not (1 or 2) || index < 0 || index + field.Size > bytes.Length) return false;
        value = bytes[(int)index];
        if (field.Size == 2) value = field.BigEndian ? value << 8 | bytes[(int)index + 1] : value | bytes[(int)index + 1] << 8;
        value &= field.Mask;
        if (field.Signed) value = field.Size == 1 ? unchecked((sbyte)value) : unchecked((short)value);
        if (value < field.Min || value > field.Max) return false;
        if (field.ZeroAs100 && value == 0) value = 100;
        if (field.Curve is string curveId)
        {
            var curve = curves?.FirstOrDefault(item => item.Id == curveId);
            if (curve is null) return false;
            value = HidValueCurves.Evaluate(curve, value);
        }
        else value = checked(value * field.Scale);
        return true;
    }

    private static bool TryBoolean(HidBooleanField? field, ReadOnlySpan<byte> bytes, int cursor,
        bool cable, bool online, bool fallback, out bool value)
    {
        value = fallback;
        if (field is null) return true;
        value = field.Constant ?? false;
        if (field.Offset is int offset)
        {
            long index = (long)cursor + offset;
            if (index < 0 || index >= bytes.Length) return false;
            int masked = bytes[(int)index] & field.Mask;
            value = field.Values is null ? masked != 0 : Array.IndexOf(field.Values, masked) >= 0;
        }
        if (field.Negate) value = !value;
        value |= field.OrCable && cable;
        if (field.WhenOfflineFalse && !online) value = false;
        return true;
    }
}
