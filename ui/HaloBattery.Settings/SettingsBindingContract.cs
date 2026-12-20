using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;

namespace HaloBattery.Settings;

// Pure binding rules shared by production Settings and offline contract tests.
// Config ownership and native/provider work remain in TrayApplication.
internal sealed record SettingsDevicePreferences(string Name, string Pictogram, bool Controller,
    string Brand, bool BrandColor, int? LowOverride, bool Hidden, bool LowOnly)
{
    internal static SettingsDevicePreferences Read(JsonObject config, DeviceStatus device)
    {
        JsonNode? Map(string name) => (config[name] as JsonObject)?[device.Key];
        string Text(string name, string fallback) => Map(name) is JsonValue value && value.TryGetValue<string>(out string? text) && text is not null ? text : fallback;
        string choice = Text("icons", "");
        // Python snapshot accepts canonical saved kinds, including the two legacy
        // PlayStation choices, while the dropdown offers its fifteen source IDs.
        if (choice is not ("" or "mouse" or "keyboard" or "microphone" or "speaker" or "webcam" or "health" or
            "smart_home" or "watch" or "display" or "tracker" or "phone" or "headset" or "gamepad" or "bluetooth" or "dualshock" or "dualsense")) choice = "";
        string effective = choice.Length > 0 ? choice : DevicePresentationKind.Automatic(device);
        bool controller = effective is "gamepad" or "dualshock" or "dualsense";
        string brand = controller ? Text("controller_brands", "default") : "default";
        if (brand is not ("default" or "xbox" or "playstation" or "nintendo")) brand = "default";
        bool color = Map("controller_colors") is JsonValue flag && flag.TryGetValue<bool>(out bool enabled) && enabled;
        int? low = Map("lows") is JsonValue number && number.TryGetValue<int>(out int threshold) && threshold is >= 0 and <= 100 ? threshold : null;
        string name = Text("names", device.Name);
        if (string.IsNullOrWhiteSpace(name)) name = device.Name;
        return new(name, choice, controller, brand, controller && brand != "default" && color, low,
            (config["hidden"] as JsonObject)?.ContainsKey(device.Key) == true,
            LowBatteryVisibility.Enabled(config, device.Key));
    }
}

// UI-thread-owned revision fence. A builtin choice supersedes an already accepted
// asynchronous catalog Apply/Restore, just like another catalog selection does.
internal sealed class SettingsSelectionRevisions
{
    private long next;
    private readonly Dictionary<string, long> values = new(StringComparer.Ordinal);
    internal long Advance(string key) => values[key] = checked(++next);
    internal bool IsCurrent(string key, long revision) => revision > 0 && values.GetValueOrDefault(key) == revision;
}

internal static class SettingsLinks
{
    internal const string Website = "https://halobattery.app";
    internal const string Discord = "https://discord.gg/K796KR9xtk";
    internal const string Kofi = "https://ko-fi.com/halobattery";
    internal const string Project = "https://github.com/HeyOkay/HaloBattery";
    internal const string Issue = Project + "/issues/new/choose";
    internal static Uri ForCommand(string command) => new(command switch
    {
        "openWebsite" => Website,
        "openDiscord" => Discord,
        "openProject" => Project,
        "openIssue" => Issue,
        "openKofi" => Kofi,
        _ => throw new ArgumentException("Unknown application link.", nameof(command))
    });
}

internal sealed record SettingsBundledNotice(string Title, string License, string Source, string Text, bool Available);
internal static class SettingsLicenseNotices
{
    private const string ProjectLicenseResource = "HaloBattery.ProjectLicense";
    private const string ProjectExceptionResource = "HaloBattery.ProjectLicenseException";
    private const string LegacyLicenseResource = "HaloBattery.LegacyMitLicense";
    private const string ProjectLicenseNote = "HaloBattery v2.0.0 and later: GNU General Public License version 3 only (GPL-3.0-only).\n" +
        "Additional permission under GPLv3 section 7: see LICENSE-EXCEPTION.txt for combining with Svg.Custom, Windows App SDK and WebView2 under their applicable terms.\n" +
        "Third-party components retain their own licenses. HaloBattery v1.18.0 and earlier remain under their original MIT license; " +
        "see docs/licenses/HaloBattery-legacy-MIT.txt in the source distribution.";

    internal static IReadOnlyList<SettingsBundledNotice> Read(string baseDirectory)
    {
        // Fixed app-local files copied by the existing project. Never consult the
        // user's profile, a remote URL, or Python source to populate this dialog.
        var definitions = new (string Title, string License, string Source, string[] Files)[]
        {
            ("Outfit", "SIL Open Font License 1.1", "https://github.com/Outfitio/Outfit-Fonts", ["Assets/Fonts/OFL-Outfit.txt"]),
            ("Onest", "SIL Open Font License 1.1", "https://github.com/simpals/Onest", ["Assets/Fonts/OFL-Onest.txt"]),
            ("Google Sans", "SIL Open Font License 1.1 / trademark notice", "https://github.com/google/fonts/tree/main/ofl/googlesans", ["Assets/DayFonts/OFL.txt", "Assets/DayFonts/TRADEMARKS.md"]),
            ("Lucide", "ISC / MIT", "https://lucide.dev", ["Assets/Licenses/Lucide-LICENSE.txt"]),
            ("Qlementine Icons (Discord and Ko-fi)", "MIT", "https://github.com/oclero/qlementine-icons", ["Assets/Licenses/QlementineIcons-LICENSE.txt"]),
            ("Microsoft Windows App SDK", "Microsoft Software License Terms / third-party notices", "https://learn.microsoft.com/windows/apps/windows-app-sdk/", ["Assets/Licenses/WindowsAppSDK-LICENSE.txt", "Assets/Licenses/WindowsAppSDK-NOTICE.txt", "Assets/Licenses/WindowsAppSDK-WinUI-NOTICE.txt"]),
            ("Microsoft WebView2", "BSD-3-Clause / third-party notices", "https://learn.microsoft.com/microsoft-edge/webview2/", ["Assets/Licenses/WebView2-LICENSE.txt", "Assets/Licenses/WebView2-NOTICE.txt"]),
            ("Microsoft .NET runtime", "MIT / third-party notices", "https://dotnet.microsoft.com/", ["Assets/Licenses/DotNet-LICENSE.txt", "Assets/Licenses/DotNet-THIRD-PARTY-NOTICES.txt"])
        };
        // Embed the project's canonical license without adding or replacing a
        // runtime dependency/third-party notice in the published payload.
        string projectLicenseText = ReadEmbeddedLicense(ProjectLicenseResource);
        string projectExceptionText = ReadEmbeddedLicense(ProjectExceptionResource);
        string legacyLicenseText = ReadEmbeddedLicense(LegacyLicenseResource);
        var result = new List<SettingsBundledNotice>
        {
            new("HaloBattery", "GPL-3.0-only", SettingsLinks.Project,
                ProjectLicenseNote + "\n\n" + projectLicenseText + "\n\n" + projectExceptionText + "\n\nHaloBattery v1.18.0 and earlier\n\n" + legacyLicenseText,
                projectLicenseText.Length > 0 && projectExceptionText.Length > 0 && legacyLicenseText.Length > 0)
        };
        foreach (var item in definitions)
        {
            var texts = new List<string>();
            bool available = true;
            foreach (string relative in item.Files)
            {
                try
                {
                    string text = File.ReadAllText(Path.Combine(baseDirectory, relative.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8).Trim();
                    if (text.Length == 0) available = false; else texts.Add(text);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { available = false; }
            }
            result.Add(new(item.Title, item.License, item.Source, string.Join("\n\n", texts), available));
        }
        // Segoe is supplied by Windows; no separately redistributable font file.
        result.Add(new("Segoe UI Variable", "Windows system font", "https://learn.microsoft.com/typography/font-list/segoe-ui-variable", "", true));
        return result;
    }

    // Each block starts on a new line. StackLayout supplies the one line
    // boundary between adjacent controls, including consecutive blank lines.
    internal static string[] DisplayBlocks(string text)
    {
        const int target = 2048;
        var blocks = new List<string>();
        int start = 0;
        while (text.Length - start > target)
        {
            int end = text.IndexOf('\n', start + target);
            if (end < 0 || end == text.Length - 1) break;
            blocks.Add(text[start..(text[end - 1] == '\r' ? end - 1 : end)]);
            start = end + 1;
        }
        blocks.Add(text[start..]);
        return blocks.ToArray();
    }

    private static string ReadEmbeddedLicense(string name)
    {
        using var resource = typeof(SettingsLicenseNotices).Assembly.GetManifestResourceStream(name);
        using var reader = resource is null ? null : new StreamReader(resource, Encoding.UTF8);
        return reader?.ReadToEnd().Trim() ?? "";
    }
}

internal static class SettingsUpdatePresentation
{
    internal static string Message(HaloBattery.Core.Localization.Localizer localizer, string language,
        string status, string currentVersion, string offeredVersion, string error)
    {
        string Translate(string key, string parameter, string value) => localizer.Translate(key, language,
            parameters: new Dictionary<string, object?> { [parameter] = value });
        return status switch
        {
            "blocked-elevated" => localizer.Translate("notification.update_blocked_elevated", language),
            "available-unsigned" => localizer.Translate("notification.update_auto_unsigned", language),
            "checking" => language == "ru" ? "Проверяем наличие обновлений..." : "Checking for updates...",
            "current" => Translate("notification.update_current", "version", currentVersion),
            "downloading" => Translate("notification.update_downloading", "version", offeredVersion),
            // Python App.update_message_text (#631).
            "waiting" => localizer.Translate("settings.update_waiting_hint", language),
            "installing" => localizer.Translate("settings.update_installing", language),
            "failed" or "unavailable" => Translate("notification.update_failed", "error", error),
            "error" => Translate(offeredVersion.Length > 0 ? "notification.update_failed" : "notification.update_check_failed", "error", error),
            _ => error
        };
    }
}
