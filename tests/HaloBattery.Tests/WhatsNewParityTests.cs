using System.Text.Json.Nodes;
using HaloBattery.Core.Metadata;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class WhatsNewParityTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1080, 1)]
    [InlineData(0, 0, 1920, 1080, 1.25)]
    [InlineData(0, 0, 2560, 1440, 1.5)]
    [InlineData(0, 0, 3840, 2160, 2)]
    [InlineData(-2560, 0, 2560, 1440, 1.25)]
    [InlineData(0, -1440, 2560, 1440, 1.5)]
    public void VisibleCardCentersOnScreenRatherThanWorkAreaOrShadowWindow(int x, int y, int width, int height, double dpi)
    {
        var screen = new WhatsNewScreenRect(x, y, width, height);
        var work = screen with { Height = height - 48 };
        var placed = WhatsNewLayout.Place(screen, work, 460, 420, dpi, 80);
        Assert.True(placed.CenteredOnScreen); Assert.False(placed.ClampedToWorkArea);
        Assert.InRange(Math.Abs(2L * placed.Panel.X + placed.Panel.Width - (2L * x + width)), 0, 1);
        Assert.InRange(Math.Abs(2L * placed.Panel.Y + placed.Panel.Height - (2L * y + height)), 0, 1);
        Assert.NotEqual(work.Y + (work.Height - placed.Panel.Height) / 2, placed.Panel.Y);
        int inset = (int)Math.Round(80 * dpi);
        Assert.Equal(placed.Panel.X - inset, placed.Window.X);
        Assert.Equal(placed.Panel.Y - inset, placed.Window.Y);
        Assert.Equal(placed.Panel.Width + 2 * inset, placed.Window.Width);
        Assert.Equal(placed.Panel.Height + 2 * inset, placed.Window.Height);
    }

    [Theory]
    [InlineData(0, 100, 1920, 980)]
    [InlineData(0, 0, 1920, 980)]
    [InlineData(100, 0, 1820, 1080)]
    [InlineData(0, 0, 1820, 1080)]
    public void OversizedCardClampsInsideActualTaskbarWorkArea(int x, int y, int width, int height)
    {
        var screen = new WhatsNewScreenRect(0, 0, 1920, 1080);
        var work = new WhatsNewScreenRect(x, y, width, height);
        var placed = WhatsNewLayout.Place(screen, work, 2400, 1400, 1.25, 80);
        Assert.True(placed.ClampedToWorkArea);
        Assert.Equal(work, placed.Panel);
        Assert.True(placed.Panel.X >= work.X && placed.Panel.Y >= work.Y);
        Assert.True((long)placed.Panel.X + placed.Panel.Width <= (long)work.X + work.Width);
        Assert.True((long)placed.Panel.Y + placed.Panel.Height <= (long)work.Y + work.Height);
    }

    [Fact]
    public void FractionalPhysicalSizeKeepsCenterToHalfPixelAndContainsMeasuredContent()
    {
        var screen = new WhatsNewScreenRect(-1919, -1079, 1919, 1079);
        var placed = WhatsNewLayout.Place(screen, screen, 459.5, 419.25, 1.25, 80);
        Assert.True(placed.CenteredOnScreen);
        Assert.Equal(524, placed.Panel.Height); // Actual arranged physical size, not an extra ceiling pixel.
        Assert.Equal((int)Math.Round(459.5 * 1.25), placed.Panel.Width);
    }

    [Fact]
    public void Live125PercentCardHeightCentersItsActual562PixelPanel()
    {
        var screen = new WhatsNewScreenRect(0, 0, 2560, 1440);
        var work = new WhatsNewScreenRect(0, 0, 2560, 1392);
        // Measured on the native 125% window: DesiredHeight carries float noise,
        // while the completed arranged control is exactly 562 physical pixels.
        var placed = WhatsNewLayout.Place(screen, work, 460, 449.600006, 1.25, 80);
        Assert.Equal(new WhatsNewScreenRect(992, 439, 575, 562), placed.Panel);
        Assert.Equal(new WhatsNewScreenRect(892, 339, 775, 762), placed.Window);
        Assert.Equal(720, placed.Panel.Y + 562 / 2);
        Assert.True(placed.CenteredOnScreen); Assert.False(placed.ClampedToWorkArea);
    }

    [Theory]
    [InlineData(448, 542, 348, 743, 449, 349)]
    [InlineData(438, 562, 338, 763, 439, 339)]
    [InlineData(450, 542, 350, 743, 449, 349)]
    public void ActualArrangedHeightCorrectsLivePixelMismatchWithoutResizingViewport(int panelY, int panelHeight,
        int windowY, int windowHeight, int expectedPanelY, int expectedWindowY)
    {
        var screen = new WhatsNewScreenRect(0, 0, 2560, 1440);
        var work = new WhatsNewScreenRect(0, 0, 2560, 1392);
        var panel = new WhatsNewScreenRect(992, panelY, 575, panelHeight);
        var window = new WhatsNewScreenRect(892, windowY, 775, windowHeight);
        var aligned = WhatsNewLayout.AlignArranged(screen, work, panel, window);
        Assert.Equal(panel with { Y = expectedPanelY }, aligned.Panel);
        Assert.Equal(window with { Y = expectedWindowY }, aligned.Window);
        Assert.Equal(window.Width, aligned.Window.Width); Assert.Equal(window.Height, aligned.Window.Height);
        Assert.Equal(720, aligned.Panel.Y + panelHeight / 2);
        Assert.True(aligned.CenteredOnScreen); Assert.False(aligned.ClampedToWorkArea);
    }

    [Theory]
    [InlineData(-2560, 0)] [InlineData(0, -1440)] [InlineData(3840, 300)]
    public void ArrangedAlignmentPreservesAsymmetricWindowOffsetsOnAnyMonitor(int x, int y)
    {
        var screen = new WhatsNewScreenRect(x, y, 2560, 1440);
        var work = screen with { Height = 1392 };
        var panel = new WhatsNewScreenRect(x + 100, y + 200, 575, 542);
        var window = new WhatsNewScreenRect(panel.X - 71, panel.Y - 83, 720, 715);
        var aligned = WhatsNewLayout.AlignArranged(screen, work, panel, window);
        Assert.True(aligned.CenteredOnScreen); Assert.False(aligned.ClampedToWorkArea);
        Assert.Equal(panel.X - window.X, aligned.Panel.X - aligned.Window.X);
        Assert.Equal(panel.Y - window.Y, aligned.Panel.Y - aligned.Window.Y);
        Assert.Equal(panel.Width, aligned.Panel.Width); Assert.Equal(panel.Height, aligned.Panel.Height);
        Assert.Equal(window.Width, aligned.Window.Width); Assert.Equal(window.Height, aligned.Window.Height);
        Assert.Equal(aligned, WhatsNewLayout.AlignArranged(screen, work, aligned.Panel, aligned.Window));
    }

    [Theory]
    [InlineData(0, 200, 1920, 880)] [InlineData(0, 0, 1920, 880)]
    [InlineData(800, 0, 1120, 1080)] [InlineData(0, 0, 1120, 1080)]
    public void ArrangedAlignmentClampsAtWorkAreaWithoutChangingContentDimensions(int x, int y, int width, int height)
    {
        var screen = new WhatsNewScreenRect(0, 0, 1920, 1080);
        var work = new WhatsNewScreenRect(x, y, width, height);
        var panel = new WhatsNewScreenRect(10, 20, 800, 800);
        var window = new WhatsNewScreenRect(-90, -80, 1000, 1000);
        var aligned = WhatsNewLayout.AlignArranged(screen, work, panel, window);
        Assert.True(aligned.ClampedToWorkArea); Assert.False(aligned.CenteredOnScreen);
        Assert.True(aligned.Panel.X >= work.X && aligned.Panel.Y >= work.Y);
        Assert.True((long)aligned.Panel.X + aligned.Panel.Width <= (long)work.X + work.Width);
        Assert.True((long)aligned.Panel.Y + aligned.Panel.Height <= (long)work.Y + work.Height);
        Assert.Equal(100, aligned.Panel.X - aligned.Window.X); Assert.Equal(100, aligned.Panel.Y - aligned.Window.Y);
        Assert.Equal(window.Width, aligned.Window.Width); Assert.Equal(window.Height, aligned.Window.Height);
    }

    [Fact]
    public void AlignmentNeverShrinksAnOversizedExistingViewportToFakeCentering()
    {
        var screen = new WhatsNewScreenRect(0, 0, 1920, 1080);
        var work = new WhatsNewScreenRect(0, 100, 1920, 900);
        var panel = new WhatsNewScreenRect(100, 0, 1000, 1000);
        var window = new WhatsNewScreenRect(0, -100, 1200, 1200);
        var aligned = WhatsNewLayout.AlignArranged(screen, work, panel, window);
        Assert.Equal(100, aligned.Panel.Y); Assert.True(aligned.ClampedToWorkArea);
        Assert.Equal(panel.Width, aligned.Panel.Width); Assert.Equal(panel.Height, aligned.Panel.Height);
        Assert.Equal(window.Width, aligned.Window.Width); Assert.Equal(window.Height, aligned.Window.Height);
    }

    [Fact]
    public void UnarrangedControlsCannotBePassedToPhysicalAlignment()
    {
        var screen = new WhatsNewScreenRect(0, 0, 1920, 1080);
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.AlignArranged(screen, screen, default, screen));
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.AlignArranged(screen, screen, screen, default));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(9)]
    public void InvalidDpiCannotProduceNativeWindowGeometry(double dpi)
    {
        var screen = new WhatsNewScreenRect(0, 0, 1920, 1080);
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.Place(screen, screen, 460, 420, dpi, 80));
    }

    [Fact]
    public void InvalidMeasuredDimensionsOrMonitorCannotReachNativePlacement()
    {
        var screen = new WhatsNewScreenRect(0, 0, 1920, 1080);
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.Place(default, screen, 460, 420, 1, 80));
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.Place(screen, default, 460, 420, 1, 80));
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.Place(screen, screen, double.NaN, 420, 1, 80));
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.Place(screen, screen, 460, -1, 1, 80));
        Assert.Throws<ArgumentOutOfRangeException>(() => WhatsNewLayout.Place(screen, screen, 460, 420, 1, double.PositiveInfinity));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    public void ChromeAndCurrentNotesAreSeparatedWithoutMutatingStartupAcknowledgement(string language)
    {
        var config = new JsonObject { ["last_version"] = "1.18.0", ["whats_new"] = true, ["future"] = 42 };
        var plan = WhatsNewContent.Plan(true, config, ApplicationVersion.Current, "pre-release");
        string persisted = plan.Settings.ToJsonString();
        var payload = WhatsNewContent.Build(ApplicationVersion.Current, language, plan.FromVersion);
        Assert.DoesNotContain("Halo Battery v", payload.Heading);
        Assert.DoesNotContain(ApplicationVersion.Current, payload.Heading);
        Assert.False(string.IsNullOrWhiteSpace(payload.CloseLabel));
        Assert.Equal(ApplicationVersion.Current, payload.Version);
        Assert.All(payload.Sections.SelectMany(section => section.Items), item =>
        {
            Assert.False(item.StartsWith("- ", StringComparison.Ordinal));
            Assert.False(item.StartsWith("•", StringComparison.Ordinal)); // The UI owns bullet layout, not prose.
        });
        _ = WhatsNewContent.Build(ApplicationVersion.Current, language); // Manual reopen is read-only.
        Assert.Equal(persisted, plan.Settings.ToJsonString());
        Assert.Equal(ApplicationVersion.Current, plan.Settings["last_version"]!.GetValue<string>());
        Assert.Equal("1.18.0", config["last_version"]!.GetValue<string>());
        Assert.DoesNotContain(plan.Settings, item => item.Key.Contains("ack", StringComparison.OrdinalIgnoreCase));
    }
}
