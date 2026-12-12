using HaloBattery.Core.Localization;
using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class SettingsToolTipPolicyTests
{
    [Theory]
    [InlineData("en", "Discord community", "Support on Ko-fi")]
    [InlineData("ru", "Сообщество в Discord", "Поддержать на Ko-fi")]
    public void FooterUsesExistingLanguageCatalogAndSafeStartupFallback(string language, string discord, string kofi)
    {
        var labels = new Localizer().LabelTemplates(language);
        Assert.Equal(discord, SettingsToolTipPolicy.LocalizedLabel(labels, "settings.discord", "Join our Discord"));
        Assert.Equal(kofi, SettingsToolTipPolicy.LocalizedLabel(labels, "settings.support_kofi", "Support on Ko-fi"));
        Assert.Equal("Join our Discord", SettingsToolTipPolicy.LocalizedLabel(new Dictionary<string, string>(), "settings.discord", "Join our Discord"));
        Assert.Equal("Join our Discord", SettingsToolTipPolicy.LocalizedLabel(new Dictionary<string, string> { ["settings.discord"] = "settings.discord" }, "settings.discord", "Join our Discord"));
    }

    [Fact]
    public void CollapsedNavigationCanShowButExpandedNavigationClosesWithoutDisablingFooter()
    {
        Assert.True(SettingsToolTipPolicy.ShouldShow(true, false, "Devices"));
        Assert.False(SettingsToolTipPolicy.ShouldShow(true, true, "Devices"));
        Assert.True(SettingsToolTipPolicy.ShouldShow(false, true, "Discord community"));
        Assert.False(SettingsToolTipPolicy.ShouldShow(false, false, ""));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(204)]
    public void RightAnchorFollowsActualGlyphRatherThanOwnerWidthOrPointer(double ownerWidth)
    {
        var glyph = new SettingsToolTipPolicy.Anchor(10, 10, 20, 20);
        var actual = SettingsToolTipPolicy.GlyphAnchor(ownerWidth, 40, glyph);
        Assert.Equal(glyph, actual);
        Assert.Equal(20, actual.Y + actual.Height / 2);
        Assert.Equal(34, actual.X + actual.Width + SettingsToolTipPolicy.RailGap);
    }

    [Fact]
    public void NotYetArrangedGlyphUsesCentredDipSlot()
    {
        var expected = new SettingsToolTipPolicy.Anchor(10, 10, 20, 20);
        Assert.Equal(expected, SettingsToolTipPolicy.GlyphAnchor(40, 40, null));
        Assert.Equal(expected, SettingsToolTipPolicy.GlyphAnchor(40, 40, new(double.NaN, 0, 0, 0)));
    }

    [Fact]
    public void RailTipClearsFullButtonHighlightWhileKeepingActualGlyphCentre()
    {
        var glyph = new SettingsToolTipPolicy.Anchor(10.4, 10.4, 20, 20);
        var anchor = SettingsToolTipPolicy.RailAnchor(40, 40, glyph);
        Assert.Equal(20.4, anchor.Y + anchor.Height / 2, 6);
        Assert.Equal(44, anchor.X + anchor.Width + SettingsToolTipPolicy.RailGap);
        Assert.True(anchor.X + anchor.Width > glyph.X + glyph.Width);
        Assert.Equal(8, SettingsToolTipPolicy.ControlGap);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(38)]
    public void RailExclusionAlsoContainsPointerInPaddingAboveOrBelowGlyph(double pointerY)
    {
        var anchor = SettingsToolTipPolicy.RailAnchor(40, 40, new(10.4, 10.4, 20, 20));
        Assert.InRange(pointerY, anchor.Y, anchor.Y + anchor.Height);
        Assert.True(anchor.Y <= 0 && anchor.Y + anchor.Height >= 40);
    }

    [Fact]
    public void ExistingContextAndHintRemainUnicodeAndDoNotDuplicateSameText()
    {
        Assert.Equal("Интервал обновления\nОбычный интервал", SettingsToolTipPolicy.Content(" Интервал обновления ", "Обычный интервал"));
        Assert.Equal("Open", SettingsToolTipPolicy.Content("Open", "Open"));
        Assert.Equal("Hint", SettingsToolTipPolicy.Content(null, "Hint"));
    }

    [Fact]
    public void NavigationHoverUsesShort150MsDelay()
        => Assert.Equal(150, SettingsToolTipPolicy.HoverDelayMilliseconds);

    [Theory]
    [InlineData(62.4)]
    [InlineData(800.8)]
    [InlineData(844.8)]
    public void NativeIntegerDipEdgesKeepNearestGlyphCentreAndFullButton(double ownerY)
    {
        var raw = SettingsToolTipPolicy.RailAnchor(40, 40, new(10.4, 10.4, 20, 20));
        var snapped = SettingsToolTipPolicy.SnapRailAnchor(raw, ownerY);
        int top = (int)(ownerY + snapped.Y);
        int bottom = (int)(ownerY + snapped.Y + snapped.Height);
        Assert.Equal(Math.Round(ownerY + 20.4), (top + bottom) / 2d);
        Assert.True(snapped.Y <= 0 && snapped.Y + snapped.Height >= 40);
        Assert.InRange(Math.Abs((top + bottom) / 2d - ownerY - 20.4) * 1.25, 0, .62501);
    }

    [Fact]
    public async Task RepeatedEntriesDoNotRestartDelayOrShowTwice()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int waits = 0, shown = 0;
        var session = new SettingsToolTipHoverSession(() => true, () => shown++, () => { }, token => { waits++; return ready.Task.WaitAsync(token); });
        var first = session.EnterAsync();
        Assert.Same(first, session.EnterAsync());
        ready.SetResult();
        await first;
        await session.EnterAsync();
        Assert.Equal(1, waits);
        Assert.Equal(1, shown);
    }

    [Fact]
    public async Task LeavingBeforeDelayCannotOpenTooltipLater()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int shown = 0;
        var session = new SettingsToolTipHoverSession(() => true, () => shown++, () => { }, token => ready.Task.WaitAsync(token));
        var pending = session.EnterAsync();
        session.Leave();
        ready.SetResult();
        await pending;
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task NewEntryDoesNotLetCancelledEntryShowOrCancelIt()
    {
        var waits = new Queue<TaskCompletionSource>();
        int shown = 0;
        var session = new SettingsToolTipHoverSession(() => true, () => shown++, () => { }, token =>
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waits.Enqueue(ready);
            return ready.Task.WaitAsync(token);
        });
        var old = session.EnterAsync();
        session.Leave();
        var current = session.EnterAsync();
        waits.Dequeue().SetResult();
        await old;
        Assert.Equal(0, shown);
        waits.Dequeue().SetResult();
        await current;
        Assert.Equal(1, shown);
    }

    [Fact]
    public async Task DisabledOrUnloadedOwnerIsCheckedAfterDelay()
    {
        bool enabled = true;
        int shown = 0;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new SettingsToolTipHoverSession(() => enabled, () => shown++, () => { }, token => ready.Task.WaitAsync(token));
        var pending = session.EnterAsync();
        enabled = false;
        ready.SetResult();
        await pending;
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task LeavingAfterShowHidesUntilAnotherEntry()
    {
        int shown = 0, hidden = 0;
        var session = new SettingsToolTipHoverSession(() => true, () => shown++, () => hidden++, _ => Task.CompletedTask);
        await session.EnterAsync();
        session.Leave();
        Assert.Equal(1, shown);
        Assert.Equal(1, hidden);
        await session.EnterAsync();
        Assert.Equal(2, shown);
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(20, 20, true)]
    [InlineData(39.9, 39.9, true)]
    [InlineData(-.1, 20, false)]
    [InlineData(40, 20, false)]
    [InlineData(20, -.1, false)]
    [InlineData(20, 40, false)]
    [InlineData(double.NaN, 20, false)]
    [InlineData(20, double.PositiveInfinity, false)]
    public void RootMotionKeepsOnlyPointersInsideTheFullOwner(double x, double y, bool inside)
        => Assert.Equal(inside, SettingsToolTipPolicy.ContainsPointer(40, 40, x, y));

    [Theory]
    [InlineData(0, 40)]
    [InlineData(40, 0)]
    [InlineData(double.NaN, 40)]
    public void UnarrangedOwnerCannotKeepAHoverAlive(double width, double height)
        => Assert.False(SettingsToolTipPolicy.ContainsPointer(width, height, 0, 0));

    [Fact]
    public async Task RepeatedDismissalAfterNativeCloseDoesNotBlockNextEntry()
    {
        int shown = 0;
        var session = new SettingsToolTipHoverSession(() => true, () => shown++, () => { }, _ => Task.CompletedTask);
        await session.EnterAsync();
        session.Leave();
        session.Leave();
        await session.EnterAsync();
        Assert.Equal(2, shown);
    }
}
