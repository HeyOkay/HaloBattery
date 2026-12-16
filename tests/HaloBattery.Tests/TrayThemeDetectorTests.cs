using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class TrayThemeDetectorTests
{
    [Theory]
    [InlineData("white", false)] [InlineData("black", true)]
    public void ManualInkNeverQueriesProcessesWindowsOrPixels(string mode, bool expected)
    {
        var source = new FakeSource { Fail = true };
        var detector = new TrayThemeDetector(source);
        Assert.Equal(expected, detector.Detect(mode, !expected));
        Assert.False(detector.NeedsMonitoring(mode)); Assert.Equal(0, source.Reads);
    }
    [Theory]
    [InlineData("windows", true)] [InlineData("windows", false)]
    [InlineData("unknown", true)] [InlineData("", false)] [InlineData(null, true)]
    public void WindowsAndUnknownModesUseProvidedWindowsThemeWithoutSampling(string? mode, bool light)
    {
        var source = new FakeSource { Fail = true }; var detector = new TrayThemeDetector(source);
        Assert.Equal(light, detector.Detect(mode, light)); Assert.Equal(0, source.Reads);
    }
    [Fact]
    public void AutoWithoutMyDockFinderUsesWindowsAndNeverSamplesTheDesktop()
    {
        var source = new FakeSource { Names = ["explorer.exe", "dock.exe", "finder.exe"] };
        var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", true)); Assert.False(detector.NeedsMonitoring("auto"));
        Assert.False(detector.Detect("auto", false));
        Assert.Equal(1, source.ProcessReads); Assert.Equal(0, source.WindowReads);
    }
    [Theory]
    [InlineData("dock_64.exe")] [InlineData("dock_32.exe")] [InlineData("mydockfinder.exe")]
    [InlineData("MYDOCKFINDER.EXE")] [InlineData("custom-mydock-nightly.exe")]
    public void SourceExecutableAliasesActivateAutoSampling(string executable)
    {
        Assert.True(TrayThemeDetector.IsMyDockFinder(executable));
        var source = new FakeSource { Names = [executable], Covered = true, Bar = 150 };
        var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", false)); Assert.True(detector.NeedsMonitoring("auto"));
        Assert.Equal(1, source.BarReads); Assert.Equal(0, source.WallReads);
    }
    [Theory]
    [InlineData("dock.exe")] [InlineData("finder.exe")] [InlineData("explorer.exe")] [InlineData("")]
    public void UnrelatedNamesDoNotActivateTheCustomShell(string executable) => Assert.False(TrayThemeDetector.IsMyDockFinder(executable));

    [Fact]
    public void AutoDiscoveryCacheExpiresAtTenSecondsAndObservesShellExit()
    {
        var source = new FakeSource(); var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", false)); Assert.Equal(1, source.ProcessReads);
        source.Names = ["dock_64.exe"]; source.Now += 9.5;
        Assert.False(detector.Detect("auto", false)); Assert.Equal(1, source.ProcessReads);
        source.Now += .5;
        Assert.True(detector.Detect("auto", false)); Assert.Equal(2, source.ProcessReads);
        source.Names = []; source.Now += 9.5;
        Assert.True(detector.Detect("auto", false)); Assert.Equal(2, source.ProcessReads);
        source.Now += .5;
        Assert.False(detector.Detect("auto", false)); Assert.Equal(3, source.ProcessReads);
    }
    [Fact]
    public void ProcessListFailureMeansAbsentShellAndWindowsFallback()
    {
        var source = new FakeSource { FailProcesses = true }; var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", true)); Assert.False(detector.NeedsMonitoring("auto"));
        Assert.Equal(0, source.WindowReads);
    }
    [Fact]
    public void ExplicitTopbarSamplesWithoutNeedingInstalledMyDockFinder()
    {
        var source = new FakeSource { Wall = 130 }; var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("topbar", false)); Assert.True(detector.NeedsMonitoring("topbar"));
        Assert.Equal(0, source.ProcessReads); Assert.Equal(1, source.WindowReads); Assert.Equal(1, source.WallReads);
    }
    [Fact]
    public void WindowsCoveringAllFivePointsUseStripAndAnyDesktopGapUsesWholeWallpaper()
    {
        var source = new FakeSource { Covered = true, Bar = 105, Wall = 255 };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("topbar", true));
        Assert.Equal(1, source.BarReads); Assert.Equal(0, source.WallReads);
        source.Covered = false;
        Assert.True(detector.Detect("topbar", false));
        Assert.Equal(1, source.BarReads); Assert.Equal(1, source.WallReads);
    }
    [Fact]
    public void MissingOrFailedTopbarSampleKeepsPreviousRatherThanWindowsFallback()
    {
        var source = new FakeSource { Covered = true, Bar = null }; var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("topbar", true)); // Python startup previous=False.
        Assert.True(detector.Detect("black", false));
        Assert.True(detector.Detect("topbar", false));
        source.Fail = true;
        Assert.True(detector.Detect("topbar", false));
    }
    [Fact]
    public void HysteresisKeepsLastModeResultAcrossManualWindowsAndSamplingTransitions()
    {
        var source = new FakeSource { Covered = true, Bar = 149 }; var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("windows", true)); Assert.True(detector.Detect("topbar", false));
        source.Bar = 105; Assert.False(detector.Detect("topbar", true));
        source.Bar = 106; Assert.False(detector.Detect("topbar", true));
        source.Bar = 150; Assert.True(detector.Detect("topbar", false));
        source.Covered = false; source.Wall = 129; Assert.True(detector.Detect("topbar", false));
        source.Wall = 115; Assert.False(detector.Detect("topbar", true));
        source.Wall = 116; Assert.False(detector.Detect("topbar", true));
        source.Wall = 130; Assert.True(detector.Detect("topbar", false));
    }
    [Theory]
    [InlineData(105, false)] [InlineData(150, true)] [InlineData(0, false)] [InlineData(255, true)]
    public void ExactBarThresholdsAreInclusive(int luminance, bool expected) => Assert.Equal(expected, TrayThemeDetector.ClassifyBar(luminance, null));
    [Theory]
    [InlineData(115, false)] [InlineData(130, true)]
    public void ExactWallpaperThresholdsAreInclusive(int luminance, bool expected) => Assert.Equal(expected, TrayThemeDetector.ClassifyWallpaper(luminance, null));
    [Fact]
    public void IndeterminateClassifiersKeepNullablePrevious()
    {
        Assert.Null(TrayThemeDetector.ClassifyBar(120, null)); Assert.Null(TrayThemeDetector.ClassifyWallpaper(120, null));
        Assert.True(TrayThemeDetector.ClassifyBar(null, true)); Assert.False(TrayThemeDetector.ClassifyWallpaper(null, false));
    }

    [Theory]
    [InlineData("Progman")] [InlineData("WorkerW")] [InlineData("Shell_TrayWnd")] [InlineData("Shell_SecondaryTrayWnd")]
    [InlineData("XamlExplorerHostIslandWindow")] [InlineData("MultitaskingViewFrame")] [InlineData("TaskSwitcherWnd")]
    [InlineData("ForegroundStaging")] [InlineData("Windows.UI.Core.CoreWindow")]
    [InlineData("ApplicationFrameInputSinkWindow")] [InlineData("TaskListThumbnailWnd")]
    [InlineData("NotifyIconOverflowWindow")] [InlineData("TopLevelWindowForOverflowXamlIsland")]
    [InlineData("Xaml_WindowedPopupClass")] [InlineData("#32768")] [InlineData("tooltips_class32")]
    [InlineData("syshadow")]
    public void SourceShellClassesAreIgnoredWithoutGuessingOtherWindowNames(string name) =>
        Assert.False(TrayThemeDetector.CountsAsWindow(name, "application.exe", 0));
    [Theory]
    [InlineData("ShellExperienceHost.exe")] [InlineData("StartMenuExperienceHost.exe")] [InlineData("SearchHost.exe")]
    [InlineData("SearchApp.exe")] [InlineData("SearchUI.exe")] [InlineData("TextInputHost.exe")]
    [InlineData("LockApp.exe")] [InlineData("ShellHost.exe")] [InlineData("Dock_64.exe")] [InlineData("custom-mydock.exe")]
    public void SourceShellProcessesAndDockWindowsAreIgnored(string name) => Assert.False(TrayThemeDetector.CountsAsWindow("ApplicationFrameWindow", name, 0));
    [Theory]
    [InlineData(0x20)] [InlineData(0x80)] [InlineData(0xA0)]
    public void TransparentOrToolWindowsCannotCoverTheTopBar(long style) => Assert.False(TrayThemeDetector.CountsAsWindow("Application", "app.exe", style));
    [Theory]
    [InlineData("ApplicationFrameWindow", "UWP.exe")] [InlineData("Chrome_WidgetWin_1", "chrome.exe")]
    [InlineData("", "")] [InlineData("DesktopWindowXamlSource", "explorer.exe")]
    public void RealOrUnrecognizedRootWindowIsNotRejectedByInventedMaximizeCloakOrSizeChecks(string name, string process) => Assert.True(TrayThemeDetector.CountsAsWindow(name, process, 0));

    [Fact]
    public void PillowMedianUsesLowerMiddleAndIgnoresSmallContrastingIconRegions()
    {
        Assert.Equal(0, TrayThemeDetector.MedianLuminance([0, 0, 0, 255, 255, 255, 255, 255]));
        var sample = Enumerable.Repeat(new byte[] { 200, 200, 200, 255 }, 9).SelectMany(pixel => pixel).ToList();
        sample.AddRange([0, 0, 0, 255]); Assert.Equal(200, TrayThemeDetector.MedianLuminance(sample.ToArray()));
        Assert.Equal(76, TrayThemeDetector.Luminance(255, 0, 0)); Assert.Equal(150, TrayThemeDetector.Luminance(0, 255, 0));
        Assert.Equal(29, TrayThemeDetector.Luminance(0, 0, 255));
        Assert.Equal(255, TrayThemeDetector.MedianLuminance([255, 255, 255, 0])); // Source drops alpha, not black-composites.
    }
    [Theory]
    [InlineData(1, 1, 255)] [InlineData(3, 5, 44)] [InlineData(128, 72, 128)]
    [InlineData(192, 108, 128)] [InlineData(321, 91, 127)]
    public void WallpaperGrayResizeMatchesActualPillowSourceOracles(int width, int height, int expected)
    {
        // Independent Pillow L.resize((64,36)) / ImageStat mean / Python round
        // references generated before executing this C# implementation; see D: audit/theme-source-oracles.json.
        var pixels = new byte[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++) pixels[y * width + x] = (byte)((x * 13 + y * 7 + ((x + y) % 7 == 0 ? 255 : 0)) % 256);
        Assert.Equal(expected, TrayThemeDetector.WallpaperLuminance(pixels, width, height));
    }
    [Fact]
    public void InvalidPixelDataCannotReachNativeCaptureOrUnboundedAllocation()
    {
        Assert.Throws<ArgumentException>(() => TrayThemeDetector.MedianLuminance([]));
        Assert.Throws<ArgumentException>(() => TrayThemeDetector.MedianLuminance([1, 2, 3]));
        Assert.Throws<ArgumentException>(() => TrayThemeDetector.WallpaperLuminance([0], 0, 1));
        Assert.Throws<ArgumentException>(() => TrayThemeDetector.WallpaperLuminance([0], 1, 2));
    }
    // #650: a strip of bar background with some clock-glyph pixels on it.
    internal static byte[] Strip(byte background, byte glyph, int pixels = 400, int glyphs = 40)
    {
        var bytes = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++)
        {
            byte value = i % (pixels / glyphs) == 0 ? glyph : background;
            bytes[i * 4] = bytes[i * 4 + 1] = bytes[i * 4 + 2] = value; bytes[i * 4 + 3] = 255;
        }
        return bytes;
    }
    [Fact]
    public void WhiteClockTextOverTheReportersMidToneWallpaperMeansWhiteIcons()
    {
        // #650: wallpaper mean 138 counts as light (black icons) by the wallpaper rule,
        // while MyDockFinder drew its text white over it.
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 138, Ink = Strip(165, 255) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        Assert.Equal(0, source.WallReads); Assert.Equal(1, source.InkReads);
        Assert.Contains("top bar colour from: the bar's clock (light text)", detector.Report());
    }
    [Fact]
    public void DarkClockTextMeansBlackIconsEvenOverADarkWallpaper()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 40, Ink = Strip(200, 10) };
        Assert.True(new TrayThemeDetector(source).Detect("auto", false));
        Assert.Equal(0, source.WallReads);
    }
    [Fact]
    public void StartOrAltTabOverTheBarKeepsTheColourOnceTheTextWasRead()
    {
        // #650: Start/Alt+Tab made the window check fail and the wallpaper rule flip the icons
        // black for a moment. With the text read once, an unreadable strip keeps the colour.
        var source = new FakeSource { Names = ["dock_64.exe"], Covered = true, Bar = 60, Wall = 138, Ink = Strip(60, 255) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        source.Covered = false; source.Ink = Strip(120, 120);
        Assert.False(detector.Detect("auto", true));
        Assert.Equal(0, source.WallReads); Assert.Equal(0, source.BarReads);
        source.Fail = true;
        Assert.False(detector.Detect("auto", true));
    }
    [Fact]
    public void WithoutReadableTextTheOldBarAndWallpaperRulesStillApply()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 138, Ink = null };
        var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", false));
        Assert.Equal(1, source.InkReads); Assert.Equal(1, source.WallReads);
        Assert.Contains("top bar colour from: wallpaper, mean luminance 138", detector.Report());
    }
    [Fact]
    public void LeavingMyDockFinderForgetsTheTextSoALaterStartUsesTheRulesAgain()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 200, Ink = Strip(60, 255) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        source.Names = []; source.Now += 10; Assert.True(detector.Detect("auto", true));
        source.Names = ["dock_64.exe"]; source.Now += 10; source.Ink = null;
        Assert.True(detector.Detect("auto", false));
        Assert.Equal(1, source.WallReads);
    }
    [Theory]
    [InlineData(165, 255, false)] [InlineData(60, 255, false)] [InlineData(30, 200, false)]
    [InlineData(200, 10, true)] [InlineData(138, 20, true)] [InlineData(240, 60, true)]
    public void ClearTextPixelsDecideTheInk(byte background, byte glyph, bool expected) =>
        Assert.Equal(expected, TrayThemeDetector.ClassifyInk(Strip(background, glyph)));
    [Fact]
    public void NoTextFaintTextOrMixedTextIsUndecided()
    {
        Assert.Null(TrayThemeDetector.ClassifyInk(Strip(138, 138)));
        Assert.Null(TrayThemeDetector.ClassifyInk(Strip(165, 195)));   // too faint: mid-fade
        Assert.Null(TrayThemeDetector.ClassifyInk(Strip(240, 255)));   // white text can't stand out on white
        Assert.Null(TrayThemeDetector.ClassifyInk(Strip(165, 255, glyphs: 1))); // a single stray pixel
        var mixed = Strip(130, 130);
        for (int pixel = 0; pixel < 400; pixel += 10)
        {
            byte value = pixel % 20 == 0 ? (byte)255 : (byte)0;
            mixed[pixel * 4] = mixed[pixel * 4 + 1] = mixed[pixel * 4 + 2] = value;
        }
        Assert.Null(TrayThemeDetector.ClassifyInk(mixed));
    }
    [Fact]
    public void WhiteTextOnTheReportersLightBlueBarIsReadEveryTime()
    {
        // #650, test build 1: in the reporter's screen recording the translucent bar over the
        // light-blue wallpaper measures 194, and the white clock text only reaches about 250
        // after anti-aliasing. The old cut (median + 60, so 254) read that as "unreadable"
        // about half the time and kept a black colour from a window shown before.
        Assert.False(TrayThemeDetector.ClassifyInk(Strip(194, 250)));
        Assert.False(TrayThemeDetector.ClassifyInk(Strip(194, 194 + TrayThemeDetector.InkContrast)));
        Assert.Null(TrayThemeDetector.ClassifyInk(Strip(194, 194 + TrayThemeDetector.InkContrast - 1)));
        // The same bar under a white window: black text on 215.
        Assert.True(TrayThemeDetector.ClassifyInk(Strip(215, 30)));
        Assert.True(TrayThemeDetector.ClassifyInk(Strip(215, 215 - TrayThemeDetector.InkContrast)));
        Assert.Null(TrayThemeDetector.ClassifyInk(Strip(215, 215 - TrayThemeDetector.InkContrast + 1)));
    }
    [Fact]
    public void ReturningToTheDesktopAfterAWhiteWindowTurnsTheIconsWhiteAgain()
    {
        // #650, test build 1: the reporter's video. A white window makes MyDockFinder draw
        // black text (black icons); back on the desktop it draws white text on 194.
        var source = new FakeSource { Names = ["dock_64.exe"], Label = Strip(215, 30) };
        var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", false));
        source.Label = Strip(124, 250); source.Ink = Strip(194, 250);
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: the bar's logo and app name (light text)", detector.Report());
        Assert.Equal(0, source.WallReads); Assert.Equal(0, source.BarReads);
    }
    [Fact]
    public void TheLogoAndAppNameDecideFirstAndTheClockIsNotRead()
    {
        // MyDockFinder's developer: the logo and the app name are always there, so they lead.
        var source = new FakeSource { Names = ["dock_64.exe"], Label = Strip(124, 250), Ink = Strip(200, 10) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        Assert.Equal(1, source.LabelReads); Assert.Equal(0, source.InkReads);
    }
    [Fact]
    public void TheClockDecidesWhenTheLeftEndCantBeReadOrFails()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Label = Strip(150, 150), Ink = Strip(200, 10) };
        var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", false));
        Assert.Contains("top bar colour from: the bar's clock (dark text)", detector.Report());
        source.Ink = Strip(60, 255); source.FailLabel = true;
        Assert.False(detector.Detect("auto", true));
        Assert.Equal(2, source.LabelReads); Assert.Equal(2, source.InkReads); Assert.Equal(0, source.WallReads);
    }
    [Fact]
    public void BothEndsUnreadableKeepsTheColourAndSaysSo()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Label = Strip(124, 250) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        source.Label = Strip(150, 150); source.Ink = null;
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: the bar's text (unreadable now, colour kept)", detector.Report());
        // The numbers behind "unreadable" go into Diagnostics, so a next report shows them.
        Assert.Contains("top bar text: left end: bar 150, 0 light / 0 dark text pixels (6 needed); clock: no capture", detector.Report());
        Assert.Equal(0, source.WallReads);
    }
    [Theory]
    [InlineData("black", true, false)] [InlineData("white", false, true)]
    public void AForcedColourInBetweenDoesNotReplaceTheColourReadFromTheBar(string forced, bool forcedResult, bool readResult)
    {
        // #851 review: Auto reads the bar's text, the user picks the other colour by hand, then
        // goes back to Auto while neither end of the bar can be read. The icons go back to the
        // colour read from the bar, not the forced one.
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Bar = 255, Label = readResult ? Strip(215, 30) : Strip(124, 250) };
        var detector = new TrayThemeDetector(source);
        Assert.Equal(readResult, detector.Detect("auto", forcedResult));
        Assert.Equal(forcedResult, detector.Detect(forced, readResult));
        source.Label = Strip(150, 150); source.Ink = Strip(150, 150);
        Assert.Equal(readResult, detector.Detect("auto", forcedResult));
        Assert.Contains("top bar colour from: the bar's text (unreadable now, colour kept)", detector.Report());
        source.Ink = null; source.FailLabel = true;
        Assert.Equal(readResult, detector.Detect("auto", forcedResult));
        Assert.Equal(0, source.WallReads); Assert.Equal(0, source.BarReads);
    }
    [Fact]
    public void AWindowCoveringTheBarCannotReplaceTheColourReadFromIt()
    {
        // #851 review: the strips are plain desktop rectangles. A full-screen window over the bar
        // (MyDockFinder still running) puts a white page with black text exactly where the logo
        // and the clock were. That must not turn the icons black.
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Label = Strip(124, 250) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        source.LabelCovered = source.ClockCovered = true;
        source.Label = Strip(215, 30); source.Ink = Strip(240, 10);
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: the bar's text (unreadable now, colour kept)", detector.Report());
        Assert.Contains("top bar text: left end: bar 215, 0 light / 40 dark text pixels (6 needed), covered by another window; " +
            "clock: bar 240, 0 light / 40 dark text pixels (6 needed), covered by another window", detector.Report());
        Assert.Equal(new[] { TrayThemeDetector.BarEnd.Left, TrayThemeDetector.BarEnd.Left, TrayThemeDetector.BarEnd.Right }, source.TopChecks);
        // The window goes away and the bar itself now shows black text: that is read.
        source.LabelCovered = source.ClockCovered = false;
        Assert.True(detector.Detect("auto", false));
        Assert.Contains("top bar colour from: the bar's logo and app name (dark text)", detector.Report());
        Assert.Equal(0, source.WallReads);
    }
    [Fact]
    public void ACoveredBarBeforeAnyTextWasReadFallsBackToTheOldRulesNotTheWindow()
    {
        // Wallpaper 40 means white icons; the window's black text over both strips would say black.
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 40, Label = Strip(215, 30), Ink = Strip(215, 30), LabelCovered = true, ClockCovered = true };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: wallpaper, mean luminance 40", detector.Report());
        Assert.Equal(1, source.WallReads);
    }
    [Fact]
    public void AWindowOverTheLeftEndOnlyLetsTheVisibleClockDecide()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Label = Strip(215, 30), LabelCovered = true, Ink = Strip(60, 255) };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: the bar's clock (light text)", detector.Report());
        Assert.Equal(new[] { TrayThemeDetector.BarEnd.Left, TrayThemeDetector.BarEnd.Right }, source.TopChecks);
    }
    [Fact]
    public void AFailedVisibilityCheckDoesNotAcceptTheSample()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 40, Label = Strip(215, 30), Ink = Strip(215, 30), FailTop = true };
        Assert.False(new TrayThemeDetector(source).Detect("auto", true));
        Assert.Equal(1, source.WallReads);
    }
    [Fact]
    public void UnreadableStripsDoNotAskForTheBarsVisibility()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Label = Strip(150, 150), Ink = null };
        Assert.True(new TrayThemeDetector(source).Detect("auto", false));
        Assert.Empty(source.TopChecks);
    }
    // #851 review, second round: the geometry behind BarOnTop. Screen 1920 wide at 100 %: the
    // left strip is x 9..240, y 3..21; MyDockFinder's bar is 0..1920 x 0..24.
    private static readonly TrayThemeDetector.ScreenRect LeftStrip = new(9, 3, 240, 21), ClockStrip = new(1728, 3, 1910, 21);
    private static TrayThemeDetector.StackedWindow DockBar => new(new(0, 0, 1920, 24), true, false, false, true);
    private static TrayThemeDetector.StackedWindow AppWindow(int left, int top, int right, int bottom) => new(new(left, top, right, bottom), true, false, false, false);
    [Fact]
    public void AWindowAboveTheBarOverOnlyTheLogoSideOfTheStripCoversIt()
    {
        // The reviewer's geometry: a window over x 0..60 covers the logo side of the strip while
        // the strip's centre (x 124) still shows the bar. Part of the strip covered = covered.
        Assert.True(TrayThemeDetector.StripCovered(LeftStrip, [AppWindow(0, 0, 60, 900), DockBar]));
        Assert.True(TrayThemeDetector.StripCovered(LeftStrip, [AppWindow(239, 20, 900, 900), DockBar])); // one pixel's corner
        Assert.True(TrayThemeDetector.StripCovered(LeftStrip, [AppWindow(0, 0, 1920, 1080), DockBar]));  // full screen
    }
    [Fact]
    public void AStripOnlyTheBarIsOverIsRead()
    {
        Assert.False(TrayThemeDetector.StripCovered(LeftStrip, [DockBar]));
        // Windows above the bar elsewhere on screen, including ones that only touch the strip's
        // edges (right and bottom are exclusive), don't cover it.
        Assert.False(TrayThemeDetector.StripCovered(LeftStrip,
            [AppWindow(300, 0, 900, 900), AppWindow(0, 21, 900, 900), AppWindow(240, 0, 400, 21), AppWindow(0, 0, 9, 21), AppWindow(0, 0, 900, 3), DockBar]));
    }
    [Fact]
    public void WindowsBelowTheBarInZOrderAreIgnored()
    {
        Assert.False(TrayThemeDetector.StripCovered(LeftStrip, [DockBar, AppWindow(0, 0, 1920, 1080), AppWindow(0, 0, 60, 900)]));
    }
    [Fact]
    public void HiddenCloakedAndClickThroughWindowsAboveTheBarDontCoverIt()
    {
        var over = new TrayThemeDetector.ScreenRect(0, 0, 1920, 1080);
        Assert.False(TrayThemeDetector.StripCovered(LeftStrip, [new(over, false, false, false, false), DockBar])); // hidden or minimized
        Assert.False(TrayThemeDetector.StripCovered(LeftStrip, [new(over, true, true, false, false), DockBar]));   // cloaked Start/Search
        Assert.False(TrayThemeDetector.StripCovered(LeftStrip, [new(over, true, false, true, false), DockBar]));   // click-through overlay
    }
    [Fact]
    public void NoMyDockFinderWindowOverTheStripMeansCovered()
    {
        Assert.True(TrayThemeDetector.StripCovered(LeftStrip, []));
        // The bar hidden: the walk reaches only the dock at the bottom of the screen and the desktop.
        Assert.True(TrayThemeDetector.StripCovered(LeftStrip, [new(new(400, 1000, 1500, 1080), true, false, false, true), new(new(0, 0, 1920, 1080), true, false, false, false)]));
        Assert.True(TrayThemeDetector.StripCovered(LeftStrip, [new(new(0, 0, 1920, 24), false, false, false, true)]));
        Assert.True(TrayThemeDetector.StripCovered(new(9, 3, 9, 21), [DockBar])); // empty strip
    }
    [Fact]
    public void AWindowOverTheLogoSideOfTheLeftStripLetsTheClockDecide()
    {
        // #851 review: a window above the bar covers only the logo side of the left strip and
        // puts black text on white there (enough dark pixels to read as "dark text"); the
        // strip's centre still shows the bar. The left end is unreadable, the clock decides.
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Label = Strip(215, 30), Ink = Strip(60, 255),
            Windows = [AppWindow(0, 0, 60, 900), DockBar] };
        var detector = new TrayThemeDetector(source);
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: the bar's clock (light text)", detector.Report());
        Assert.Contains("top bar text: left end: bar 215, 0 light / 40 dark text pixels (6 needed), covered by another window; " +
            "clock: bar 60, 40 light / 0 dark text pixels (6 needed)", detector.Report());
        // The window moves over part of the clock strip too: both ends covered, the colour stays.
        source.Windows = [AppWindow(0, 0, 60, 900), AppWindow(1800, 0, 1920, 900), DockBar]; source.Ink = Strip(240, 10);
        Assert.False(detector.Detect("auto", true));
        Assert.Contains("top bar colour from: the bar's text (unreadable now, colour kept)", detector.Report());
        Assert.Equal(0, source.WallReads);
    }
    [Fact]
    public void AWindowOverOnlyTheClockStripLeavesTheLeftEndDeciding()
    {
        var source = new FakeSource { Names = ["dock_64.exe"], Wall = 255, Label = Strip(215, 30), Ink = Strip(60, 255),
            Windows = [AppWindow(1800, 0, 1920, 900), DockBar] };
        var detector = new TrayThemeDetector(source);
        Assert.True(detector.Detect("auto", false));
        Assert.Contains("top bar colour from: the bar's logo and app name (dark text)", detector.Report());
        // The left end unreadable now: the clock is read but covered, so the colour stays.
        source.Label = Strip(150, 150);
        Assert.True(detector.Detect("auto", false));
        Assert.Contains("top bar colour from: the bar's text (unreadable now, colour kept)", detector.Report());
        Assert.Contains("top bar text: left end: bar 150, 0 light / 0 dark text pixels (6 needed); " +
            "clock: bar 60, 40 light / 0 dark text pixels (6 needed), covered by another window", detector.Report());
    }
    private sealed class FakeSource : TrayThemeDetector.ISource
    {
        internal double Now = 100;
        internal bool Fail, FailProcesses, Covered, FailLabel, LabelCovered, ClockCovered, FailTop;
        internal int? Bar = 255, Wall = 255;
        internal IReadOnlyCollection<string> Names = [];
        internal byte[]? Ink, Label;
        internal int ProcessReads, WindowReads, BarReads, WallReads, InkReads, LabelReads;
        internal readonly List<TrayThemeDetector.BarEnd> TopChecks = [];
        // When set, BarOnTop runs the real geometry decision over these windows (top first).
        internal TrayThemeDetector.StackedWindow[]? Windows;
        internal int Reads => ProcessReads + WindowReads + BarReads + WallReads + InkReads + LabelReads + TopChecks.Count;
        public double UtcSeconds => Now;
        public IReadOnlyCollection<string> RunningProcessNames() { ProcessReads++; if (Fail || FailProcesses) throw new IOException(); return Names; }
        public bool WindowsUnderBar() { WindowReads++; if (Fail) throw new IOException(); return Covered; }
        public int? TopBarMedian() { BarReads++; if (Fail) throw new IOException(); return Bar; }
        public int? WallpaperMean() { WallReads++; if (Fail) throw new IOException(); return Wall; }
        public byte[]? BarInk() { InkReads++; if (Fail) throw new IOException(); return Ink; }
        public byte[]? BarLabel() { LabelReads++; if (Fail || FailLabel) throw new IOException(); return Label; }
        public bool BarOnTop(TrayThemeDetector.BarEnd end)
        {
            TopChecks.Add(end); if (Fail || FailTop) throw new IOException();
            if (Windows is { } windows) return !TrayThemeDetector.StripCovered(end == TrayThemeDetector.BarEnd.Left ? LeftStrip : ClockStrip, windows);
            return end == TrayThemeDetector.BarEnd.Left ? !LabelCovered : !ClockCovered;
        }
    }
}
