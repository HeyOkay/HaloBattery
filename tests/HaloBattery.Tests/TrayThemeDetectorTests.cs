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
    private sealed class FakeSource : TrayThemeDetector.ISource
    {
        internal double Now = 100;
        internal bool Fail, FailProcesses, Covered;
        internal int? Bar = 255, Wall = 255;
        internal IReadOnlyCollection<string> Names = [];
        internal int ProcessReads, WindowReads, BarReads, WallReads;
        internal int Reads => ProcessReads + WindowReads + BarReads + WallReads;
        public double UtcSeconds => Now;
        public IReadOnlyCollection<string> RunningProcessNames() { ProcessReads++; if (Fail || FailProcesses) throw new IOException(); return Names; }
        public bool WindowsUnderBar() { WindowReads++; if (Fail) throw new IOException(); return Covered; }
        public int? TopBarMedian() { BarReads++; if (Fail) throw new IOException(); return Bar; }
        public int? WallpaperMean() { WallReads++; if (Fail) throw new IOException(); return Wall; }
    }
}
