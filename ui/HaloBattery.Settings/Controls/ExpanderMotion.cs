namespace HaloBattery.Settings.Controls;

// Pure viewport policy shared by CardView and its regression tests. The full
// layout extent is restored after reveal; only offscreen travel is omitted.
internal static class ExpanderMotion
{
    internal const double DurationMilliseconds = 300;
    internal static double VisibleHeight(double fullHeight, double viewportHeight, double bodyTop)
    {
        if (!double.IsFinite(fullHeight) || fullHeight <= 0) return 0;
        if (!double.IsFinite(viewportHeight) || viewportHeight <= 0) return fullHeight;
        // Preserve the prefix above the viewport. Removing it would clamp the
        // scroll offset before the first closing frame when scrolled into a list.
        var available = viewportHeight - Math.Min(double.IsFinite(bodyTop) ? bodyTop : 0, viewportHeight);
        return Math.Min(fullHeight, Math.Max(1, available));
    }
    internal static double Ease(double progress)
    {
        var t = Math.Clamp(progress, 0, 1);
        // Symmetric motion gives opening and closing comparable visible timing.
        return t * t * (3 - 2 * t);
    }
    // A mirror for interruption/diagnostics only. Composition drives the pixels;
    // delayed UI callbacks never extend its 300 ms wall-clock duration.
    internal static double Interpolate(double from, double to, double elapsedMilliseconds)
        => from + (to - from) * Ease(elapsedMilliseconds / DurationMilliseconds);
}
