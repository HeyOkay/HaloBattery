namespace HaloBattery.Settings;

internal static class LicenseDialogMotionPolicy
{
    // Reflect the native closing values, preserving its key times and easing.
    internal static double ReverseValue(double value, double first, double last)
    {
        if (!double.IsFinite(value) || !double.IsFinite(first) || !double.IsFinite(last))
            throw new ArgumentOutOfRangeException(nameof(value));
        if (value == first) return last;
        if (value == last) return first;
        return first + last - value;
    }
}
