using HaloBattery.Core.Abstractions;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tray.Shell;
using static HaloBattery.Host.Surfaces.NativeSurfaceInterop;

namespace HaloBattery.Tests;

public sealed class WidgetLayoutTests
{
    private static Func<nint, nint, nint> Children(params nint[] order) => (shell, after) =>
    {
        Assert.Equal((nint)99, shell);
        int index = after == 0 ? 0 : Array.IndexOf(order, after) + 1;
        return index < order.Length ? order[index] : 0;
    };

    [Fact]
    public void WidgetKeepsItsPlaceAboveContentWhenAnotherWidgetIsInBetween()
    {
        WidgetTaskbar.EnsureAboveContent(99, 1, 3, Children(1, 2, 3),
            (_, _) => Assert.Fail("Already above Explorer"));
    }

    [Fact]
    public void WidgetUsesSiblingWithoutRaisingToTopWhenPlacementWorks()
    {
        var children = Children(2, 3, 1);
        List<nint> placements = [];
        WidgetTaskbar.EnsureAboveContent(99, 1, 3, (shell, after) => children(shell, after),
            (window, after) => { placements.Add(after); children = Children(2, window, 3); });
        Assert.Equal([(nint)2], placements);
    }

    [Fact]
    public void WidgetRecoversWhenSiblingPlacementLeavesItBehindExplorer()
    {
        List<nint> placements = [];
        WidgetTaskbar.EnsureAboveContent(99, 1, 3, Children(2, 3, 1),
            (_, after) => placements.Add(after));
        Assert.Equal([(nint)2, 0], placements);
    }

    [Fact]
    public void WidgetRaisesOnlyOnceWhenExplorerIsFirst()
    {
        List<nint> placements = [];
        WidgetTaskbar.EnsureAboveContent(99, 1, 3, Children(3, 1), (_, after) => placements.Add(after));
        Assert.Equal([(nint)0], placements);
    }

    [Fact]
    public void QuickSettingsDoesNotPromoteWidgetWhenOtherOverlaysReorderAboveIt()
    {
        // 1 = One Ring, 3 = Explorer, 4/5/6 = independent overlays.
        foreach (var order in new[] { Children(4, 5, 6, 1, 3), Children(6, 4, 5, 1, 3),
            Children(4, 5, 1, 6, 3), Children(4, 5, 6, 1, 3) })
            WidgetTaskbar.EnsureAboveContent(99, 1, 3, order,
                (_, _) => Assert.Fail("Do not raise One Ring above other overlays"));
    }

    [Fact]
    public void IncompleteTaskbarEnumerationCannotRaiseWidget()
    {
        foreach (var order in new[] { Children(), Children(2, 3), Children(2, 4), Children(3, 3) })
            WidgetTaskbar.EnsureAboveContent(99, 1, 3, order,
                (_, _) => Assert.Fail("Sibling order is unknown"));
    }

    [Fact]
    public void LosingContentDuringPlacementDoesNotTriggerTopFallback()
    {
        var children = Children(2, 3, 1);
        List<nint> placements = [];
        WidgetTaskbar.EnsureAboveContent(99, 1, 3, (shell, after) => children(shell, after),
            (_, after) => { placements.Add(after); children = Children(2); });
        Assert.Equal([(nint)2], placements);
    }

    [Fact]
    public void OneRingStartsWithLowestReportedChargeEvenWhileCharging()
    {
        DeviceStatus[] devices = [
            new("b", "B", 50), new("ac", "Charging", 3, Charging: true),
            new("z", "Unreported"), new("a", "A", 50),
            new("sleep", "Offline", 0, Online: false), new("bad", "Bad", 101),
            new("full", "Full", 100, Full: true), new("zero", "Empty", 0)
        ];
        Assert.Equal(["zero", "ac", "a", "b", "full", "z"], WidgetLayout.Order(devices).Select(d => d.Key));
        Assert.Equal(["ac", "a", "b", "full", "z"], WidgetLayout.Order(devices[..^1]).Select(d => d.Key));
        Assert.Empty(WidgetLayout.Order([]));
        Assert.Empty(WidgetLayout.Order(devices[4..6]));
        Assert.Equal("ac", WidgetLayout.Order([devices[6], devices[1]])[0].Key);
        Assert.Equal("ac", WidgetLayout.Order([devices[0] with { Charging = true }, devices[1]])[0].Key);
    }

    [Fact]
    public void AllDevicesUseSavedSlotsIndependentOfPollingAndBatteryChanges()
    {
        DeviceStatus[] devices = [
            new("b", "B", 50), new("ac", "Charging", 3, Charging: true), new("z", "Unreported"),
            new("a", "A", 50), new("sleep", "Offline", 0, Online: false)
        ];
        string[] order = ["ac", "absent", "sleep", "a", "ac"];
        string[] expected = ["ac", "sleep", "a", "b", "z"];
        Assert.Equal(expected, WidgetLayout.Order(devices, order).Select(d => d.Key));
        devices[0] = devices[0] with { Level = 0 };
        Assert.Equal(expected, WidgetLayout.Order(devices.Reverse(), order).Select(d => d.Key));
        Assert.Equal(["ac", "absent", "sleep", "a", "b", "z"],
            WidgetLayout.Order([.. devices, new("absent", "Returned", 100)], order).Select(d => d.Key));
        Assert.Equal(["a", "ac", "b", "sleep", "z"],
            WidgetLayout.Order(devices, []).Select(d => d.Key));
    }

    [Fact]
    public void AllDevicesStayOpenWithoutARevealOrAContinuousAnimation()
    {
        foreach (var effect in Enum.GetValues<WidgetAnimation>())
        {
            var motion = new WidgetMotion { Animation = effect };
            motion.Update(0, false, false, false, true, 4, showAll: true);
            Assert.Equal(4, motion.VisibleSlots(4));
            motion.Update(1200, false, false, false, true, 4, showAll: true);
            Assert.False(motion.Moving);
            for (int i = 0; i < 4; i++) Assert.Equal(new WidgetReveal(1), motion.Sample(i));
        }
    }

    [Theory]
    [InlineData(0, 3, "bcda")]
    [InlineData(3, 0, "dabc")]
    [InlineData(2, 1, "acbd")]
    [InlineData(1, 2, "acbd")]
    public void DragMovesOneSlotAndPreservesTheOtherDevices(int source, int target, string expected)
    {
        var devices = "abcde".Select(key => new DeviceStatus(key.ToString(), "Device", 40)).ToArray();
        var drag = new WidgetDrag(source, 40 * source + 20);
        Assert.True(drag.Move(40 * target + 20, target, 5));
        Assert.True(drag.Active);
        Assert.Equal(target, drag.Target);
        Assert.Equal((target - source) * 40, drag.Offset);
        var preview = Enumerable.Range(0, 4).Select(i => devices[drag.SourceAt(i)].Key).ToArray();
        Assert.Equal(expected, string.Concat(preview));
        Assert.Equal(preview, drag.Drop(devices, 4));
        Assert.Equal("abcde", string.Concat(devices.Select(d => d.Key)));
    }

    [Fact]
    public void DragIgnoresJitterAndDoesNotSaveWhenMovedBack()
    {
        DeviceStatus[] devices = [new("a", "A", 10), new("b", "B", 90)];
        var drag = new WidgetDrag(0, 20);
        Assert.False(drag.Move(24, 0, 5));
        Assert.False(drag.Active);
        Assert.Null(drag.Drop(devices, 2));
        Assert.True(drag.Move(60, 1, 5));
        Assert.False(drag.Move(60, 1, 5));
        Assert.True(drag.Move(20, 0, 5));
        Assert.True(drag.Active); // A completed drag must not open the day card.
        Assert.Null(drag.Drop(devices, 2));
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    public void PhysicalGridClampsCompactButtonsAndKeepsTheAnchor(uint dpi)
    {
        foreach (int dip in new[] { 16, 20, 24 })
        {
            var grid = WidgetLayout.Measure(dip, dpi, (int)dpi / 2);
            Assert.Equal(dip * dpi / 96d, grid.Glyph);
            int slotDip = dip switch { 16 => 32, 20 => 37, _ => 42 };
            Assert.Equal(Math.Round(slotDip * dpi / 96d, MidpointRounding.AwayFromZero), grid.Pitch);
            Assert.Equal(Math.Min(grid.Pitch, grid.Height - 2 * grid.Inset), grid.PillWidth);
            Assert.Equal(4 * dpi / 96d, grid.Inset);
            Assert.Equal(4 * dpi / 96d, grid.Radius);
            Assert.Equal(0, grid.Hit(0, 0, grid.Pitch));
            Assert.Equal(1, grid.Hit(grid.Pitch, 5, 2 * grid.Pitch));
            Assert.Equal(-1, grid.Hit(grid.Pitch, 5, grid.Pitch));
            Assert.True(grid.Safe(grid.Pitch, -1, grid.Pitch));
            var compact = WidgetLayout.Measure(dip, dpi, (int)dpi / 3);
            Assert.True(compact.Glyph + 2 * compact.Inset < compact.Height);
            Assert.True(compact.Glyph <= grid.Glyph);
            Assert.InRange(grid.Pitch - grid.PillWidth, 0, (int)dpi / 24);
            Assert.InRange(compact.Pitch - compact.PillWidth, 0, (int)dpi / 24);
            Assert.True(compact.Pitch <= grid.Pitch);
            Assert.InRange(compact.PillWidth, compact.Glyph, compact.Height - 2 * compact.Inset);
            Assert.True(compact.Pitch > compact.Glyph);
        }
    }

    [Theory]
    [InlineData(16, 40, 40)]
    [InlineData(20, 46, 46)]
    [InlineData(24, 53, 50)]
    public void HighlightAndGapAt125Percent(int size, int pitch, int width)
    {
        var grid = WidgetLayout.Measure(size, 120, 60);
        Assert.Equal(pitch, grid.Pitch);
        Assert.Equal(width, grid.PillWidth);
        Assert.InRange(grid.Pitch - grid.PillWidth, 0, 5);
    }

    [Fact]
    public void InterruptedHighlightRetainsEachSlotsCurrentBrightness()
    {
        WidgetHighlight first = default, second = default;
        first.Update(0, true, false, false, true);
        Assert.True(first.Moving);
        first.Update(41.5, false, false, false, true);
        second.Update(41.5, true, false, false, true);
        Assert.Equal(7.5f, first.Fill);
        Assert.Equal(0, second.Fill);
        first.Update(83, true, false, false, true);
        second.Update(83, false, false, false, true);
        Assert.Equal(3.75f, first.Fill);
        Assert.Equal(7.5f, second.Fill);
        first.Update(166, true, false, false, true);
        second.Update(166, false, false, false, true);
        Assert.Equal(15, first.Fill);
        Assert.Equal(0, second.Fill);
        Assert.False(first.Moving || second.Moving);
    }

    [Theory]
    [InlineData(false, 15, 10)]
    [InlineData(true, 128, 76)]
    public void PressChangesTheFillAndReducedMotionSettlesImmediately(bool light, int hover, int pressed)
    {
        WidgetHighlight slot = default;
        slot.Update(0, true, false, light, false);
        Assert.Equal(hover, slot.Fill);
        slot.Update(1, true, true, light, true);
        slot.Update(84, true, true, light, true);
        Assert.Equal(pressed, slot.Fill);
        slot.Update(85, false, false, light, false);
        Assert.False(slot.Moving);
        Assert.Equal(0, slot.Fill);
    }

    [Theory]
    [InlineData(false, 26, 15, 10)]
    [InlineData(true, 15, 5, 76)]
    public void HeldButtonKeepsTheHoverRim(bool light, int top, int bottom, int fill)
    {
        using var surface = new WidgetSurface(46, 60);
        var grid = WidgetLayout.Measure(20, 120, 60);
        WidgetHighlight slot = default;
        slot.Update(0, true, false, light, false);
        foreach (bool held in new[] { false, true, false })
        {
            slot.Update(0, true, held, light, false);
            surface.Canvas.Clear(SkiaSharp.SKColors.Transparent);
            surface.Pill(23, grid, light, slot.Fill, true, 1);
            using var image = surface.PeekPixels();
            Assert.Equal(top, image.GetPixelColor(23, 5).Alpha);
            Assert.Equal(bottom, image.GetPixelColor(23, 54).Alpha);
            Assert.Equal(held ? fill : light ? 128 : 15, image.GetPixelColor(23, 6).Alpha);
        }
    }

    [Theory]
    [InlineData(false, 15)]
    [InlineData(false, 10)]
    [InlineData(true, 128)]
    [InlineData(true, 76)]
    public void AllWidgetSizesShareTheSameCorners(bool light, int fill)
    {
        var expected = Corners(16, light, fill);
        Assert.Equal(expected, Corners(20, light, fill));
        Assert.Equal(expected, Corners(24, light, fill));
    }

    private static SkiaSharp.SKColor[] Corners(int size, bool light, int fill)
    {
        var grid = WidgetLayout.Measure(size, 120, 60);
        int width = grid.PillWidth;
        using var surface = new WidgetSurface(width, 60);
        surface.Canvas.Clear(SkiaSharp.SKColors.Transparent);
        surface.Pill(width / 2f, grid, light, fill, true, 1);
        using var image = surface.PeekPixels();
        var corners = new SkiaSharp.SKColor[2 * 8 * 8];
        int i = 0;
        foreach (int edge in new[] { 5, 54 })
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            int row = edge == 5 ? edge + y : edge - y;
            var pixel = image.GetPixelColor(x, row);
            Assert.Equal(pixel, image.GetPixelColor(width - 1 - x, row));
            corners[i++] = pixel;
        }
        return corners;
    }

    [Fact]
    public void HighlightCornersHaveAContinuousOnePixelRim()
    {
        using var surface = new WidgetSurface(46, 60);
        var grid = WidgetLayout.Measure(20, 120, 60);
        surface.Canvas.Clear(SkiaSharp.SKColors.Transparent);
        surface.Pill(23, grid, false, 15, true, 1);
        using var image = surface.PeekPixels();
        Assert.Equal(0, image.GetPixelColor(0, 5).Alpha);
        Assert.Equal(26, image.GetPixelColor(20, 5).Alpha);
        Assert.Equal(15, image.GetPixelColor(20, 6).Alpha);
        for (int x = 0; x < 8; x++)
        {
            var alpha = image.GetPixelColor(x, 54).Alpha;
            Assert.InRange(alpha, 0, 15);
            Assert.Equal(alpha, image.GetPixelColor(45 - x, 54).Alpha);
            Assert.InRange(image.GetPixelColor(x, 53).Alpha, 0, 15);
        }
        surface.Canvas.Clear(SkiaSharp.SKColors.Transparent);
        surface.Pill(23, grid, false, 7, false, 1);
        Assert.Equal(0, image.GetPixelColor(20, 5).Alpha);
        Assert.Equal(7, image.GetPixelColor(20, 6).Alpha);
    }

    [Fact]
    public void NewWidgetStartsWithRingTraceAndCanSwitchToFocus()
    {
        var motion = new WidgetMotion();
        Assert.Equal(WidgetAnimation.Trace, motion.Animation);
        Assert.Equal(WidgetAnimation.Trace, WidgetMotion.ParseAnimation("unsupported"));
        motion.Update(0, true, true, false, true, 4);
        motion.Update(115, true, true, false, true, 4);
        Assert.Equal(.5f, motion.Sample(1).Sweep);
        Assert.Equal(1, motion.Sample(1).Opacity);
        motion.Animation = WidgetMotion.ParseAnimation("focus");
        Assert.Equal(WidgetAnimation.Focus, motion.Animation);
        Assert.Equal(2f, motion.Sample(1).Blur);
    }

    [Fact]
    public void FixedSlotsFadeInOneByOneWithoutOvershoot()
    {
        var motion = new WidgetMotion { Animation = WidgetAnimation.Rise };
        var grid = WidgetLayout.Measure(20, 120, 60);
        float[] previous = [1, 0, 0, 0];
        for (int ms = 0; ms <= 340; ms++)
        {
            motion.Update(ms, true, true, false, true, 4);
            Assert.Equal(1, motion.Reveal(0));
            int width = motion.VisibleSlots(4) * grid.Pitch;
            for (int i = 1; i < 4; i++)
            {
                float opacity = motion.Reveal(i);
                Assert.InRange(opacity, previous[i], 1);
                Assert.True(opacity <= motion.Reveal(i - 1));
                if (ms <= (i - 1) * 55) Assert.Equal(0, opacity);
                if (ms == (i - 1) * 55 + 115) Assert.Equal(.5f, opacity, 5);
                int center = i * grid.Pitch + grid.Pitch / 2;
                Assert.Equal(opacity >= 1f / 255 ? i : -1, grid.Hit(center, 20, width));
                previous[i] = opacity;
            }
        }
        Assert.Equal(1, motion.Reveal(3));
        Assert.False(motion.Moving);
    }

    [Fact]
    public void AnimationSamplesMatchThePreviewAtHalfTime()
    {
        var motion = new WidgetMotion();
        motion.Update(0, true, true, false, true, 4);
        motion.Update(115, true, true, false, true, 4);
        motion.Animation = WidgetAnimation.Rise;
        Assert.Equal(new WidgetReveal(.5f, Y: 13f / 8), motion.Sample(1));
        motion.Animation = WidgetAnimation.Slide;
        Assert.Equal(new WidgetReveal(.5f, X: 3), motion.Sample(1));
        motion.Animation = WidgetAnimation.Trace;
        var trace = motion.Sample(1);
        Assert.Equal(1, trace.Opacity);
        Assert.Equal(.5f, trace.Sweep);
        Assert.InRange(trace.Symbol, .33f, .34f);
        motion.Animation = WidgetAnimation.Focus;
        Assert.Equal(new WidgetReveal(MathF.Sqrt(.5f), Blur: 2), motion.Sample(1));
    }

    [Fact]
    public void EveryAnimationKeepsTheAnchorAndReversesInPlace()
    {
        foreach (var effect in Enum.GetValues<WidgetAnimation>())
        {
            var motion = new WidgetMotion { Animation = effect };
            motion.Update(0, true, true, false, true, 4);
            motion.Update(55, true, true, false, true, 4);
            Assert.Equal(new WidgetReveal(1), motion.Sample(0));
            Assert.Equal(0, motion.Sample(2).Opacity);
            Assert.Equal(2, motion.VisibleSlots(4));
            motion.Update(340, false, false, false, true, 4);
            Assert.Equal(new WidgetReveal(1), motion.Sample(3));
            motion.Update(640, false, false, false, true, 4);
            motion.Update(720, false, false, false, true, 4);
            var midway = motion.Sample(3);
            Assert.NotEqual(new WidgetReveal(1), midway);
            motion.Update(720, true, true, false, true, 4);
            Assert.Equal(midway, motion.Sample(3));
            motion.Update(721, true, true, false, false, 4);
            Assert.Equal(new WidgetReveal(1), motion.Sample(3));
            motion.Update(722, false, false, false, false, 4);
            Assert.Equal(1, motion.VisibleSlots(4));
            Assert.Equal(0, motion.Sample(1).Opacity);
        }
    }

    [Fact]
    public void MaskFollowsTheFadeAndNeverDimsTheAnchor()
    {
        var motion = new WidgetMotion { Animation = WidgetAnimation.Rise };
        float Alpha(int x) => WidgetSurface.MaskOpacity(x, 40, 4, 20, 0, motion);
        motion.Update(0, true, true, false, true, 4);
        Assert.Equal(1, Alpha(18));
        Assert.Equal(0, Alpha(60));
        motion.Update(115, true, true, false, true, 4);
        Assert.Equal(1, Alpha(18));
        Assert.InRange(Alpha(60), .48f, .51f);
        Assert.True(Alpha(60) > Alpha(100) && Alpha(100) > Alpha(140));
        motion.Update(340, true, true, false, true, 4);
        Assert.Equal(.5f, Alpha(170));
        Assert.Equal(0, WidgetSurface.MaskOpacity(150, 40, 4, 20, 300, motion));
    }

    [Fact]
    public void DelayPinningReversalAndReducedMotionPreserveContinuity()
    {
        var motion = new WidgetMotion { Animation = WidgetAnimation.Rise };
        motion.Update(0, true, true, false, true, 4);
        motion.Update(400, false, true, false, true, 4);
        motion.Update(420, false, false, false, true, 4);
        motion.Update(719, false, false, false, true, 4);
        Assert.True(motion.Expanded);
        motion.Update(720, false, false, true, true, 4);
        motion.Update(990, false, false, true, true, 4);
        Assert.True(motion.Expanded);
        motion.Update(1000, false, false, false, true, 4);
        motion.Update(1300, false, false, false, true, 4);
        Assert.False(motion.Expanded);
        motion.Update(1400, false, false, false, true, 4);
        var before = Enumerable.Range(0, 4).Select(i => motion.Reveal(i)).ToArray();
        Assert.True(before[1] > before[2] && before[2] > before[3]);
        motion.Update(1400, true, true, false, true, 4);
        Assert.Equal(before, Enumerable.Range(0, 4).Select(i => motion.Reveal(i)));
        motion.Update(1410, true, true, false, true, 4);
        Assert.True(motion.Reveal(3) > before[3]);
        motion.Update(1411, true, true, false, false, 4);
        Assert.Equal(1, motion.Progress);
        motion.Update(1412, false, false, false, false, 4);
        Assert.Equal(0, motion.Progress);
        Assert.False(motion.Moving);
    }

    [Fact]
    public void FadeHasSmoothEndpointsAndFullCoverageUnderRings()
    {
        Assert.Equal(0, WidgetSurface.Fade(-1, 20));
        Assert.Equal(.5f, WidgetSurface.Fade(10, 20));
        Assert.Equal(1, WidgetSurface.Fade(21, 20));
        Assert.True(WidgetSurface.Fade(1, 20) < .05f);
    }

    [Fact]
    public void OnlyOverlappingButtonsGetMaskedAndBothEdgesFade()
    {
        for (int x = 0; x < 220; x++)
            Assert.Equal(0, WidgetSurface.Coverage(x, 200, 20, 300));
        Assert.Equal(0, WidgetSurface.Coverage(80, 200, 20, 100));
        Assert.Equal(.5f, WidgetSurface.Coverage(95, 200, 20, 100));
        Assert.Equal(1, WidgetSurface.Coverage(100, 200, 20, 100));
        Assert.Equal(.5f, WidgetSurface.Coverage(210, 200, 20, 100));
        Assert.Equal(0, WidgetSurface.Coverage(220, 200, 20, 100));
        Assert.Equal(1, WidgetSurface.Coverage(0, 40, 0, 0));
    }

    [Fact]
    public void FullscreenRequiresCoverageOfThePrimaryDisplay()
    {
        RECT screen = new(0, 0, 1920, 1080);
        Assert.True(WidgetTaskbar.Covers(screen, screen));
        Assert.False(WidgetTaskbar.Covers(new(0, 0, 1920, 1032), screen));
        Assert.False(WidgetTaskbar.Covers(new(-1920, 0, 0, 1080), screen));
    }

    // Window styles: WS_OVERLAPPEDWINDOW; Explorer, browsers and custom-frame
    // apps keep WS_CAPTION | WS_THICKFRAME while maximized.
    private const long Overlapped = 0x00CF0000;
    // WS_POPUP, a borderless full-screen game or video window.
    private const long Popup = 0x80000000;

    // #826: with taskbar auto-hide on, a maximized window's frame is the whole
    // monitor. It must not count as full screen, or the widget vanishes under
    // every maximized app until the taskbar is clicked.
    [Fact]
    public void AMaximizedWindowOverAnAutoHideTaskbarIsNotFullScreen()
    {
        RECT screen = new(0, 0, 1920, 1080);
        Assert.False(WidgetTaskbar.FullScreen(screen, screen, screen, zoomed: true, Overlapped));
        // WS_CAPTION | WS_THICKFRAME only: a custom-drawn title bar.
        Assert.False(WidgetTaskbar.FullScreen(screen, screen, screen, zoomed: true, 0x00C40000L));
        Assert.True(WidgetTaskbar.FullScreen(screen, screen, screen, zoomed: false, Overlapped));
        Assert.True(WidgetTaskbar.FullScreen(new(-8, -8, 1928, 1088), screen, screen, zoomed: false, Popup));
        Assert.False(WidgetTaskbar.FullScreen(new(0, 0, 1920, 1032), screen, screen, zoomed: false, Popup));
    }

    // #955 review: IsZoomed alone is no proof that a window is not full screen.
    // A zoomed window that drops its caption (browser full-screen mode, a
    // borderless game) and covers the monitor still hides the widget, also
    // with auto-hide on.
    [Theory]
    [InlineData(0x80000000L)] // WS_POPUP
    [InlineData(0x80040000L)] // WS_POPUP | WS_THICKFRAME
    [InlineData(0x000B0000L)] // overlapped window with WS_CAPTION | WS_THICKFRAME removed
    [InlineData(0x00840000L)] // WS_BORDER | WS_THICKFRAME: half a caption
    [InlineData(0x00440000L)] // WS_DLGFRAME | WS_THICKFRAME: the other half
    public void AZoomedWindowWithoutACaptionCoveringTheMonitorIsFullScreen(long style)
    {
        RECT screen = new(0, 0, 1920, 1080);
        Assert.True(WidgetTaskbar.FullScreen(screen, screen, screen, zoomed: true, style));
        Assert.True(WidgetTaskbar.FullScreen(new(-8, -8, 1928, 1088), screen, screen, zoomed: true, style));
    }

    // #955 review: the maximized exemption is limited to the auto-hide case,
    // where the work area is the whole monitor. With the taskbar's space
    // reserved, an ordinary maximized window stops at the work area; a zoomed
    // window covering the whole monitor anyway is full screen.
    [Fact]
    public void WithTheTaskbarReservedAZoomedWindowCoveringTheMonitorIsFullScreen()
    {
        RECT screen = new(0, 0, 1920, 1080);
        RECT bottomBar = new(0, 0, 1920, 1032), topBar = new(0, 48, 1920, 1080);
        Assert.True(WidgetTaskbar.FullScreen(screen, screen, bottomBar, zoomed: true, Overlapped));
        Assert.True(WidgetTaskbar.FullScreen(screen, screen, topBar, zoomed: true, Overlapped));
        Assert.False(WidgetTaskbar.FullScreen(bottomBar, screen, bottomBar, zoomed: true, Overlapped));
    }

    // #826: a retracted or sliding auto-hide bar stands partly past the screen
    // edge. It is still the taskbar, placed where it stands when revealed.
    [Theory]
    [InlineData(1032, 0)]   // revealed bottom bar
    [InlineData(1060, 28)]  // sliding in
    [InlineData(1078, 46)]  // retracted, 2 px activation strip
    [InlineData(1080, 48)]  // just past the edge
    [InlineData(0, 0)]      // revealed top bar
    [InlineData(-46, -46)]  // retracted top bar
    public void AnAutoHideBarIsLocatedWhereItStandsWhenRevealed(int top, int shift)
    {
        RECT screen = new(0, 0, 1920, 1080);
        RECT bar = new(0, top, 1920, top + 48), notify = new(1700, top, 1920, top + 48);
        Assert.Equal(shift, WidgetTaskbar.Shift(bar, notify, screen));
    }

    [Fact]
    public void ABarFartherThanItsHeightFromTheScreenOrOffItIsNoTaskbar()
    {
        RECT screen = new(0, 0, 1920, 1080);
        Assert.Null(WidgetTaskbar.Shift(new(0, 1081, 1920, 1129), new(1700, 1081, 1920, 1129), screen));
        Assert.Null(WidgetTaskbar.Shift(new(0, -49, 1920, -1), new(1700, -49, 1920, -1), screen));
        // Notification area outside the bar, or the screen.
        Assert.Null(WidgetTaskbar.Shift(new(0, 1032, 1920, 1080), new(1700, 980, 1920, 1020), screen));
        Assert.Null(WidgetTaskbar.Shift(new(0, 1032, 1920, 1080), new(1920, 1032, 2100, 1080), screen));
        // Vertical, tiny and screen-tall bars.
        Assert.Null(WidgetTaskbar.Shift(new(0, 0, 48, 1080), new(0, 900, 48, 1080), screen));
        Assert.Null(WidgetTaskbar.Shift(new(0, 1070, 1920, 1080), new(1700, 1070, 1920, 1080), screen));
    }

    // #955 review: a bar parked past the screen edge (only its activation strip
    // showing) is told apart from one sliding in or out.
    [Theory]
    [InlineData(0, 48, "Revealed")]
    [InlineData(1, 48, "Sliding")]     // first step of a slide
    [InlineData(28, 48, "Sliding")]
    [InlineData(-28, 48, "Sliding")]   // top bar
    [InlineData(41, 48, "Sliding")]    // 7 px still in view
    [InlineData(42, 48, "Retracted")]  // 6 px
    [InlineData(46, 48, "Retracted")]  // 2 px activation strip
    [InlineData(48, 48, "Retracted")]  // just past the edge
    [InlineData(-46, 48, "Retracted")] // top bar
    [InlineData(94, 96, "Retracted")]  // 200 %
    [InlineData(83, 96, "Sliding")]    // 13 px of a 200 % bar
    [InlineData(10, 12, "Retracted")]  // a tiny bar keeps a 2 px strip
    [InlineData(9, 12, "Sliding")]
    public void AParkedAutoHideBarIsToldApartFromASlidingOne(int shift, int height, string state) =>
        Assert.Equal(state, WidgetTaskbar.Position(shift, height).ToString());

    // #826: an already shown child widget rides along with a retracting and
    // sliding bar; a first appearance and the top-level fallback wait for it.
    [Fact]
    public void OnlyAShownChildWidgetOnTheSameBarStaysWhileTheBarIsHidden()
    {
        foreach (var hidden in new[] { WidgetBarState.Sliding, WidgetBarState.Retracted })
        {
            Assert.NotEqual(WidgetPlan.Hide, WidgetTaskbar.Plan(hidden, child: true, shown: true, sameBar: true));
            Assert.Equal(WidgetPlan.Hide, WidgetTaskbar.Plan(hidden, child: false, shown: true, sameBar: true));
            Assert.Equal(WidgetPlan.Hide, WidgetTaskbar.Plan(hidden, child: true, shown: false, sameBar: true));
            Assert.Equal(WidgetPlan.Hide, WidgetTaskbar.Plan(hidden, child: true, shown: true, sameBar: false));
        }
        Assert.Equal(WidgetPlan.Draw, WidgetTaskbar.Plan(WidgetBarState.Revealed, child: false, shown: false, sameBar: false));
    }

    // #955 review: while the bar is parked off screen the attached child rests
    // (no frames, charging pulse, hover or animation timers); a revealed or
    // sliding bar draws, so the first tick of a reveal resumes on the same child.
    [Fact]
    public void AShownChildRestsOnlyWhileTheBarIsParkedOffScreen()
    {
        Assert.Equal(WidgetPlan.Rest, WidgetTaskbar.Plan(WidgetBarState.Retracted, child: true, shown: true, sameBar: true));
        Assert.Equal(WidgetPlan.Draw, WidgetTaskbar.Plan(WidgetBarState.Sliding, child: true, shown: true, sameBar: true));
        Assert.Equal(WidgetPlan.Draw, WidgetTaskbar.Plan(WidgetBarState.Revealed, child: true, shown: true, sameBar: true));
    }

    [Fact]
    public void WidgetAssembliesStayIndependentOfTheSettingsRuntime()
    {
        foreach (var assembly in new[] { typeof(TaskbarWidget).Assembly, typeof(TrayOptions).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference =>
                reference.Name!.StartsWith("Microsoft.UI", StringComparison.OrdinalIgnoreCase) ||
                reference.Name.Contains("WebView2", StringComparison.OrdinalIgnoreCase) ||
                reference.Name is "WinRT.Runtime" or "Microsoft.WindowsAppRuntime");
    }
}
