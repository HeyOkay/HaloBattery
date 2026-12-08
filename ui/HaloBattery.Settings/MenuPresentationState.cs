namespace HaloBattery.Settings;

/// <summary>UI-thread ownership of one ephemeral menu presentation, independent of HWND retirement.</summary>
internal sealed class MenuPresentationState
{
    private long revision;
    private bool retired;
    internal bool IsVisible { get; private set; }

    internal long Begin()
    {
        if (retired) throw new InvalidOperationException("A retired menu cannot be shown again.");
        IsVisible = true;
        return ++revision;
    }

    internal bool IsCurrent(long token) => !retired && IsVisible && token == revision;
    internal void Hide() { ++revision; IsVisible = false; }
    internal void Retire() { Hide(); retired = true; }
}
