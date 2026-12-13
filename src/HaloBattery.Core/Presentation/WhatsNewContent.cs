using System.Text.Json.Nodes;
using HaloBattery.Core.Localization;
using HaloBattery.Core.Metadata;

namespace HaloBattery.Core.Updates;

public sealed record WhatsNewSection(string Heading, IReadOnlyList<string> Items);
public sealed record WhatsNewPayload(string Version, string Language, string Title, string Subtitle,
    string GotItLabel, string FullNotesLabel, Uri NotesUri, IReadOnlyList<WhatsNewSection> Sections)
{
    public string Heading { get; init; } = "";
    public string CloseLabel { get; init; } = "";
}
public sealed record WhatsNewStartupPlan(bool ShouldShow, bool ShouldSave, string FromVersion,
    JsonObject Settings, string? FailedUpdateTarget)
{
    public bool OfferWidget { get; init; }
}

/// <summary>Version-bound bundled release notes and the startup-version policy. No external I/O.</summary>
public static class WhatsNewContent
{
    public static string NotesUrl => ApplicationVersion.Channel == "pre-release"
        ? "https://github.com/HeyOkay/HaloBattery/blob/pre-release/CHANGELOG.md#" +
            ApplicationVersion.Current.Replace(".", "") + "---unreleased"
        : "https://github.com/HeyOkay/HaloBattery/releases/tag/v" + ApplicationVersion.Current;

    public static WhatsNewPayload Build(string version, string language, string fromVersion = "")
    {
        if (version != ApplicationVersion.Current) throw new ArgumentException("Notes are bundled only for the running version.", nameof(version));
        var localizer = new Localizer();
        language = language is not null && localizer.Languages.ContainsKey(language) ? language : "en";
        string T(string key) => localizer.Translate(key, language);
        string subtitle = fromVersion != version && TryVersion(fromVersion, out _) ? localizer.Translate("whatsnew.from", language,
            parameters: new Dictionary<string, object?> { ["version"] = fromVersion }) : "";
        var sections = BundledWhatsNewRelease.Current.Sections[language];
        return new(version, language, T("whatsnew.title") + " - Halo Battery v" + version, subtitle,
            T("whatsnew.got_it"), T("whatsnew.full_notes"), new Uri(NotesUrl), sections)
        { Heading = T("whatsnew.title"), CloseLabel = T("settings.close") };
    }

    // The host commits this cloned Settings snapshot BEFORE showing the window.
    public static WhatsNewStartupPlan Plan(bool configExisted, JsonObject config, string currentVersion, string channel = "stable", double? now = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!TryVersion(currentVersion, out var current)) throw new ArgumentException("Invalid current version.", nameof(currentVersion));
        if (channel is not ("stable" or "pre-release")) throw new ArgumentException("Invalid build channel.", nameof(channel));
        var settings = (JsonObject)config.DeepClone();
        string? previous = Text(config["last_version"]);
        string previousChannel = Text(config["last_channel"]) ?? "stable";
        bool attempted = config.ContainsKey("update_from") || config.ContainsKey("update_target");
        string? from = Text(config["update_from"]);
        string? target = Text(config["update_target"]);
        if (target is null && from is not null && config["whats_new_notes"] is JsonObject notes)
            target = Text(notes["version"]);
        bool failed = TryVersion(target, out var wanted) &&
            (wanted > current || wanted == current && channel == "pre-release");
        settings.Remove("update_from"); settings.Remove("update_target");
        if (failed) settings.Remove("whats_new_notes");
        // Python run_after_update (#631): a replacement that left the old version running blocks
        // automatic retries of that target; a completed attempt clears any automatic backoff.
        if (failed) AutoUpdatePolicy.Defer(settings, target, now ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d, permanent: true);
        else if (attempted) settings.Remove(AutoUpdatePolicy.FailureKey);
        bool save = previous != currentVersion || previousChannel != channel || attempted;
        if (save)
        {
            settings["last_version"] = currentVersion;
            settings["last_channel"] = channel;
        }
        bool upgraded = previous is null ? configExisted : TryVersion(previous, out var old) &&
            (current > old || current == old && previousChannel == "pre-release" && channel == "stable");
        bool enabled = config["whats_new"] is not JsonValue preference || !preference.TryGetValue<bool>(out bool show) || show;
        // Two builds may share the same application version. A separate marker
        // lets existing tray users discover the widget once, even in that case.
        string? mode = Text(config["display_mode"]);
        bool firstWidgetBuild = !failed && mode is ("tray" or "widget") &&
            config["widget_offer_seen"]?.GetValueKind() != System.Text.Json.JsonValueKind.True;
        bool offer = firstWidgetBuild && configExisted && mode == "tray" && enabled &&
            (upgraded || previous == currentVersion);
        if (firstWidgetBuild) settings["widget_offer_seen"] = true;
        return new(!failed && upgraded && enabled || offer, save || firstWidgetBuild,
            from ?? previous ?? "", settings, failed ? target : null) { OfferWidget = offer };
    }

    private static string? Text(JsonNode? value) => value is JsonValue text && text.TryGetValue<string>(out string? result)
        && result is { Length: > 0 and <= 64 } ? result : null;

    private static bool TryVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (text is null || text.Length is < 5 or > 64 || text.Count(c => c == '.') != 2 ||
            text.Any(c => c != '.' && c is not (>= '0' and <= '9')) || !Version.TryParse(text, out var parsed)) return false;
        version = parsed; return true;
    }
}

public readonly record struct WhatsNewScreenRect(int X, int Y, int Width, int Height);
public sealed record WhatsNewPlacement(WhatsNewScreenRect Panel, WhatsNewScreenRect Window,
    bool ClampedToWorkArea, bool CenteredOnScreen);

/// <summary>Physical placement of the visible card, independently of its transparent shadow margins.</summary>
public static class WhatsNewLayout
{
    public const double Width = 460, Padding = 28, BodyMaximumHeight = 330;

    // The requested screen center deliberately differs from Python's slightly raised 2/5 placement.
    public static WhatsNewPlacement Place(WhatsNewScreenRect screen, WhatsNewScreenRect workArea,
        double widthDip, double heightDip, double scale, double shadowPaddingDip)
    {
        if (screen.Width <= 0 || screen.Height <= 0 || workArea.Width <= 0 || workArea.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(screen));
        if (!double.IsFinite(scale) || scale is < .5 or > 8 ||
            !double.IsFinite(widthDip) || widthDip <= 0 || !double.IsFinite(heightDip) || heightDip <= 0 ||
            !double.IsFinite(shadowPaddingDip) || shadowPaddingDip is < 0 or > 1024)
            throw new ArgumentOutOfRangeException(nameof(scale));
        int width = (int)Math.Clamp(Math.Round(widthDip * scale), 1, workArea.Width);
        // This is the initial viewport estimate. AlignArranged uses the actual
        // panel after WinUI layout, which can differ from Measure by a pixel.
        int height = (int)Math.Clamp(Math.Round(heightDip * scale), 1, workArea.Height);
        int centeredX = checked(screen.X + (screen.Width - width) / 2);
        int centeredY = checked(screen.Y + (screen.Height - height) / 2);
        int x = Math.Clamp(centeredX, workArea.X, checked(workArea.X + workArea.Width - width));
        int y = Math.Clamp(centeredY, workArea.Y, checked(workArea.Y + workArea.Height - height));
        int padding = checked((int)Math.Round(shadowPaddingDip * scale));
        return new(new(x, y, width, height),
            new(checked(x - padding), checked(y - padding), checked(width + 2 * padding), checked(height + 2 * padding)),
            x != centeredX || y != centeredY || widthDip * scale > workArea.Width || heightDip * scale > workArea.Height,
            Math.Abs(2L * x + width - (2L * screen.X + screen.Width)) <= 1 &&
            Math.Abs(2L * y + height - (2L * screen.Y + screen.Height)) <= 1);
    }

    /// <summary>Move the HWND from actual arranged geometry without changing its size or content viewport.</summary>
    public static WhatsNewPlacement AlignArranged(WhatsNewScreenRect screen, WhatsNewScreenRect workArea,
        WhatsNewScreenRect actualPanel, WhatsNewScreenRect actualWindow)
    {
        if (screen.Width <= 0 || screen.Height <= 0 || workArea.Width <= 0 || workArea.Height <= 0 ||
            actualPanel.Width <= 0 || actualPanel.Height <= 0 || actualWindow.Width <= 0 || actualWindow.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(actualPanel));
        int centeredX = checked(screen.X + (screen.Width - actualPanel.Width) / 2);
        int centeredY = checked(screen.Y + (screen.Height - actualPanel.Height) / 2);
        int x = Math.Clamp(centeredX, workArea.X, checked(workArea.X + Math.Max(0, workArea.Width - actualPanel.Width)));
        int y = Math.Clamp(centeredY, workArea.Y, checked(workArea.Y + Math.Max(0, workArea.Height - actualPanel.Height)));
        var panel = actualPanel with { X = x, Y = y };
        var window = actualWindow with
        {
            X = checked(actualWindow.X + x - actualPanel.X),
            Y = checked(actualWindow.Y + y - actualPanel.Y)
        };
        return new(panel, window,
            x != centeredX || y != centeredY || actualPanel.Width > workArea.Width || actualPanel.Height > workArea.Height,
            Math.Abs(2L * x + actualPanel.Width - (2L * screen.X + screen.Width)) <= 1 &&
            Math.Abs(2L * y + actualPanel.Height - (2L * screen.Y + screen.Height)) <= 1);
    }
}
