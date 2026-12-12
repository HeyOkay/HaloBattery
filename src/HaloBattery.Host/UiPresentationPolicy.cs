namespace HaloBattery.Host;

/// <summary>Latest presentation owns availability. A stale completion cannot change fallback mode.</summary>
internal sealed class UiPresentationPolicy
{
    private long generation;
    private bool stopping;
    internal bool PreferencesOnly { get; private set; }
    internal long Begin() => ++generation;
    internal bool Complete(long request, bool successful)
    {
        if (stopping || request != generation) return false;
        PreferencesOnly = !successful;
        return true;
    }
    internal void Stop() { stopping = true; ++generation; }
    internal void ResumeAfterFailedQuit() { stopping = false; PreferencesOnly = true; }
}
