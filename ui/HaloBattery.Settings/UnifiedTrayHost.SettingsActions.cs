using System.Text.Json.Nodes;
using Windows.Storage;
using Windows.System;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    private JsonObject? lastSettingsLaunchIntent;
    private string? lastLowSoundIntent;
    private int lowSoundIntentCount;
    private void RecordLowSoundIntent(string kind) { lastLowSoundIntent=kind;lowSoundIntentCount++; }

    private async Task ObserveSettingsActionAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error)
        {
            Log("Settings action failed " + error);
            if (!disposed && !exiting) settings?.ShowError(error.Message);
        }
    }

    private Task OpenSettingsLinkAsync(string command) => ObserveSettingsActionAsync(async () =>
    {
        await LaunchSettingsUriAsync(command, SettingsLinks.ForCommand(command));
    });

    private async Task LaunchSettingsUriAsync(string command, Uri uri)
    {
        // The isolated nonce/profile QA records the actual production intent.
        // It must never launch a browser or steal foreground from the user.
        if (FeatureVerificationGuard.Allowed)
        {
            lastSettingsLaunchIntent = new() { ["Command"] = command, ["Target"] = uri.AbsoluteUri, ["Launched"] = false };
            return;
        }
        if (!await Launcher.LaunchUriAsync(uri)) throw new IOException("Could not open the link: " + uri.AbsoluteUri);
    }

    private void OnUpdateReleaseRequested(Uri uri) => _ = ObserveSettingsActionAsync(() => LaunchSettingsUriAsync("startUpdate", uri));

    private Task OpenSettingsDataFolderAsync() => ObserveSettingsActionAsync(async () =>
    {
        string path = runtime.Paths.DataDirectory;
        if (FeatureVerificationGuard.Allowed)
        {
            lastSettingsLaunchIntent = new() { ["Command"] = "openData", ["Target"] = path, ["Launched"] = false };
            return;
        }
        var folder = await StorageFolder.GetFolderFromPathAsync(path);
        if (!await Launcher.LaunchFolderAsync(folder)) throw new IOException("Could not open the data folder: " + path);
    });
}
