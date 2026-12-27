using System.Text.Json.Nodes;

namespace HaloBattery.Core.Updates;

public sealed record UpdateRuntimeContext(string CurrentVersion, string Channel, string ApplicationDirectory,
    string ExecutablePath, string DataDirectory, string StagingDirectory, bool AllowInstall = true);
// AutoInstallEnabled is Python's "update_auto"; HasAutoFailure/AutoFailure mirror the presence and
// raw value of "update_auto_failure" so AutoUpdatePolicy can fail closed on malformed records (#631).
public sealed record UpdatePreferences(bool CheckEnabled = true, bool AutoInstallEnabled = false,
    double LastCheckUnixSeconds = 0, string CachedVersion = "", string CachedUrl = "",
    string CachedRepo = "", string NotifiedVersion = "", bool HasAutoFailure = false, JsonNode? AutoFailure = null);
public sealed record UpdateReleaseInfo(string Version, Uri ReleaseUri, string Notes, string Published,
    Uri? ArchiveUri, long ArchiveBytes, string ArchiveName, string Sha256, Uri? ChecksumsUri);
public sealed record ApplicationUpdateSnapshot(string Version, int? Progress, bool InstallOk,
    string Status, string Message, UpdateReleaseInfo? Release, string InstallReason);
public sealed record UpdateCommitIntent(string Kind, JsonObject Changes, IReadOnlyList<string> RemoveKeys)
{
    // The owner actor compares this path to its CURRENT update_staging before removing that key.
    public string? ExpectedStagingDirectory { get; init; }
}
public sealed record UpdateCleanupResult(string State, string StagingDirectory);
public sealed record UpdateNotice(string Kind, string Version, string Error = "");
public sealed class UpdateServiceCallbacks
{
    public required Func<UpdateCommitIntent, CancellationToken, Task<bool>> CommitAsync { get; init; }
    public required Action<Uri> OpenRelease { get; init; }
    public required Action RequestExit { get; init; }
    public Action<UpdateNotice>? Notify { get; init; }
    /// <summary>
    /// Python App._automatic_update_ready (#631): not stopping, no full-screen app and Settings not busy.
    /// Automatic installation waits while this is false; null means no presentation gate (tests/headless).
    /// The implementation must evaluate readiness and, only when ready, invoke the supplied admission
    /// delegate in the SAME step on the thread that opens Settings, returning its result. The final
    /// admission sets the update handoff, so Settings cannot open between the readiness observation and
    /// the handoff (Python held one lock for both; here the presentation dispatcher serializes them).
    /// </summary>
    public Func<Func<bool>, CancellationToken, Task<bool>>? AutomaticInstallReadyAsync { get; init; }
}

/// <summary>Python update_item_text (#631): waiting/installing labels win over download progress.</summary>
public static class UpdateItemText
{
    public static string Key(ApplicationUpdateSnapshot update) => update.Status switch
    {
        "waiting" => "settings.update_waiting",
        "installing" => "settings.update_installing",
        _ => update.Progress is not null ? "menu.downloading" : update.InstallOk ? "menu.install_update" : "menu.download"
    };
}
/// <summary>
/// InstalledBuild=false means this run is not an installed application build at all (QA/demo launch, source
/// checkout, foreign executable, non-Windows). Automatic updates skip such runs silently; only a refusal of an
/// installed build (pending recovery, leftover backup, unwritable folder, ...) is a local installation failure.
/// Recheck=true marks a refusal caused by a path layout that can change without Halo: a junction or other reparse
/// point on the application or staging path (#925, e.g. Scoop's apps\&lt;name&gt;\current). An automatic attempt then
/// saves no "update_auto_failure" record; the next update check (daily, manual or at the next start) asks again.
/// </summary>
public sealed record UpdateInstallEligibility(bool Allowed, string Reason, bool InstalledBuild = true, bool Recheck = false);
public sealed record UpdateInstallRequest(UpdateRuntimeContext Context, UpdateReleaseInfo Release, string PayloadDirectory);
public interface IUpdateInstaller
{
    UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context);
    Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request, CancellationToken cancellationToken);
    Task CleanupCompletedAsync(UpdateRuntimeContext context, CancellationToken cancellationToken);
}

/// <summary>Source: halo/updates.py:112-181. Stable API never offers prerelease tags or downgrades.</summary>
public static class UpdateVersionPolicy
{
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0);
        if (text is null || text.Length is < 1 or > 64) return false;
        text = text.Trim();
        if (text.StartsWith('v')) text = text[1..];
        if (text.Length == 0 || text.Any(c => c != '.' && c is not (>= '0' and <= '9'))) return false;
        var pieces = text.Split('.');
        if (pieces.Length > 4 || pieces.Any(p => !int.TryParse(p, out _))) return false;
        if (pieces.Length == 1) text += ".0";
        return Version.TryParse(text, out version!);
    }
    public static bool IsAvailable(string? latest, string current, string channel)
    {
        if (!TryParse(latest, out var a) || !TryParse(current, out var b)) return false;
        var left = new Version(a.Major, a.Minor, Math.Max(a.Build, 0), Math.Max(a.Revision, 0));
        var right = new Version(b.Major, b.Minor, Math.Max(b.Build, 0), Math.Max(b.Revision, 0));
        return left > right || channel == "pre-release" && left == right;
    }
}
