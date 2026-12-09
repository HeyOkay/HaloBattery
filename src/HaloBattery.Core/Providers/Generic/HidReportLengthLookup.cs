using System.Diagnostics;
using System.Runtime.CompilerServices;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Generic;

/// <summary>The three report lengths of hidlist._LENGTH_FIELDS.</summary>
public enum HidReportField { Input, Output, Feature }

/// <summary>
/// hidlist.report_length / length_at_least / length_is (#687, review fix 8155812b).
/// hidapi 0.15 on Windows leaves the report lengths out of the enumeration, so a reader
/// that took a missing length as 0 skipped the very collection it was written for (#656).
/// A length hidapi gave wins; otherwise Windows' own HID parser is asked through the
/// read-only caps source (zero-access open and HidP_GetCaps, nothing sent to the device),
/// once per collection path. A real answer is kept for good; a failed lookup is asked again
/// after <see cref="RetrySeconds"/>. Null means the length is still unknown - never zero.
/// </summary>
public sealed class HidReportLengthLookup(IGenericHidReportCaps caps, Func<double>? monotonicSeconds = null)
{
    /// <summary>hidlist._CAPS_RETRY_S.</summary>
    public const double RetrySeconds = 30.0;
    private static readonly ConditionalWeakTable<IGenericHidReportCaps, HidReportLengthLookup> Shared = new();
    private readonly IGenericHidReportCaps caps = caps ?? throw new ArgumentNullException(nameof(caps));
    private readonly Func<double> now = monotonicSeconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    private readonly object gate = new();
    // path -> the lengths once Windows answered, or the time of a failed lookup.
    private readonly Dictionary<string, (HidReportLengths? Lengths, double FailedAt)> cache = new(StringComparer.Ordinal);

    /// <summary>One lookup (and cache) per caps source, like hidlist's module-wide cache.</summary>
    public static HidReportLengthLookup For(IGenericHidReportCaps caps) => Shared.GetValue(caps, source => new HidReportLengthLookup(source));

    /// <summary>A collection's report length: hidapi's value when it gave a non-zero one,
    /// else Windows' (0: Windows says the collection has no such report), else null.</summary>
    public int? ReportLength(byte[]? path, HidReportField field, int? hidapiLength = null)
    {
        if (hidapiLength is { } given && given != 0) return given;
        if (path is not { Length: > 0 }) return null;
        string key = Convert.ToHexString(path);
        HidReportLengths? lengths;
        lock (gate)
        {
            if (!cache.TryGetValue(key, out var entry) || entry.Lengths is null && now() - entry.FailedAt >= RetrySeconds)
            {
                HidReportLengths? answer;
                try { answer = caps.Get(path); }
                catch (Exception error) when (error is not OperationCanceledException) { answer = null; }
                entry = (answer, answer is null ? now() : 0);
                cache[key] = entry;
            }
            lengths = entry.Lengths;
        }
        return lengths is null ? null : field switch
        {
            HidReportField.Input => lengths.Input,
            HidReportField.Output => lengths.Output,
            _ => lengths.Feature
        };
    }

    /// <summary>False only when the length is known and below <paramref name="minimum"/>; unknown is not zero.</summary>
    public bool LengthAtLeast(byte[]? path, HidReportField field, int minimum, int? hidapiLength = null) =>
        ReportLength(path, field, hidapiLength) is not { } length || length >= minimum;

    /// <summary>False only when the length is known and differs from <paramref name="expected"/>.</summary>
    public bool LengthIs(byte[]? path, HidReportField field, int expected, int? hidapiLength = null) =>
        ReportLength(path, field, hidapiLength) is not { } length || length == expected;
}
