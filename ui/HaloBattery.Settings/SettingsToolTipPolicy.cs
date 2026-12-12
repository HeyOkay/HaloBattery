namespace HaloBattery.Settings;

// DIP-only tooltip policy, shared with the non-XAML tests.
internal static class SettingsToolTipPolicy
{
    internal const double RailGap = 4;
    internal const double ControlGap = 8;
    internal const int HoverDelayMilliseconds = 150;
    internal const double GlyphSize = 20;
    internal readonly record struct Anchor(double X, double Y, double Width, double Height);

    internal static string Content(string? label, string? hint = null)
    {
        label = label?.Trim() ?? "";
        hint = hint?.Trim() ?? "";
        return hint.Length == 0 || hint == label ? label : label.Length == 0 ? hint : label + "\n" + hint;
    }

    internal static string LocalizedLabel(IReadOnlyDictionary<string, string> labels, string key, string fallback)
        => labels.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) && value != key ? value : fallback;

    internal static bool ShouldShow(bool collapsedOnly, bool expanded, string content)
        => content.Length > 0 && (!collapsedOnly || !expanded);

    internal static bool ContainsPointer(double width, double height, double x, double y)
        => double.IsFinite(width) && double.IsFinite(height) && double.IsFinite(x) && double.IsFinite(y) &&
           width > 0 && height > 0 && x >= 0 && y >= 0 && x < width && y < height;

    internal static Anchor GlyphAnchor(double ownerWidth, double ownerHeight, Anchor? actual)
    {
        if (actual is { } a && double.IsFinite(a.X) && double.IsFinite(a.Y) &&
            double.IsFinite(a.Width) && double.IsFinite(a.Height) && a.Width > 0 && a.Height > 0)
            return a;
        // The rail has no text while its tooltip is enabled. A not-yet-arranged
        // glyph therefore falls back to the same centred 20-DIP icon slot.
        return new((ownerWidth - GlyphSize) / 2, (ownerHeight - GlyphSize) / 2, GlyphSize, GlyphSize);
    }

    internal static Anchor RailAnchor(double ownerWidth, double ownerHeight, Anchor? actual)
    {
        var glyph = GlyphAnchor(ownerWidth, ownerHeight, actual);
        // The highlight spans the entire button, including its side padding.
        // Clear that edge while retaining the actual glyph's vertical centre.
        double centre = glyph.Y + glyph.Height / 2;
        double halfHeight = Math.Max(centre, ownerHeight - centre);
        return new(0, centre - halfHeight, ownerWidth, halfHeight * 2);
    }

    internal static Anchor SnapRailAnchor(Anchor anchor, double ownerRootY)
    {
        // Native ToolTip positioning casts root-relative rect edges to integer
        // DIPs before centring. Snap its centre first, rather than losing two
        // different fractions at the top/bottom edges (notably at125% DPI).
        double centre = Math.Round(ownerRootY + anchor.Y + anchor.Height / 2);
        double half = Math.Ceiling(anchor.Height / 2 + .5);
        // WinRT transforms use float precision. Keep an integer edge from landing
        // infinitesimally below that integer before the native truncation.
        const double transformEpsilon = .001;
        return new(anchor.X, centre - ownerRootY - half + transformEpsilon, anchor.Width, half * 2);
    }
}

// UI-thread session. One cancellable delay per entry, never per pointer move.
internal sealed class SettingsToolTipHoverSession(
    Func<bool> canShow, Action show, Action hide,
    Func<CancellationToken, Task>? wait = null)
{
    private readonly Func<CancellationToken, Task> delay = wait ??
        (token => Task.Delay(SettingsToolTipPolicy.HoverDelayMilliseconds, token));
    private CancellationTokenSource? pending;
    private Task current = Task.CompletedTask;
    private bool entered;

    internal Task EnterAsync()
    {
        if (entered) return current;
        entered = true;
        var ticket = new CancellationTokenSource();
        pending = ticket;
        current = ShowAfterDelayAsync(ticket);
        return current;
    }

    internal void Leave()
    {
        entered = false;
        var ticket = pending;
        pending = null;
        ticket?.Cancel();
        current = Task.CompletedTask;
        hide();
    }

    private async Task ShowAfterDelayAsync(CancellationTokenSource ticket)
    {
        try
        {
            await delay(ticket.Token);
            if (ReferenceEquals(pending, ticket) && entered && canShow()) show();
        }
        catch (OperationCanceledException) when (ticket.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(pending, ticket)) pending = null;
            ticket.Dispose();
        }
    }
}
