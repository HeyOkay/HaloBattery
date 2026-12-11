using System.Diagnostics;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Providers.Vendors.Shared;

/// <summary>The time source for reply deadlines and in-memory hold windows. Wall-clock time
/// (<see cref="IClock.UnixSeconds"/>) can jump when Windows resyncs or the user changes the
/// clock, which would cut a deadline short or stretch it for minutes; these intervals need a
/// monotonic clock, as Python's time.monotonic().</summary>
internal static class ProviderMonotonic
{
    public static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>An injected monotonic source wins. Without one, the system clock means the real
    /// stopwatch; any other (scripted) clock keeps driving the intervals, so tests that advance a
    /// fake clock stay deterministic.</summary>
    public static Func<double> Resolve(Func<double>? monotonicSeconds, IClock? clock) =>
        monotonicSeconds ?? (clock is null or SystemClock ? Now : () => clock.UnixSeconds);
}
