using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace HaloBattery.Tray.Shell;

/// <summary>Source icon-colour policy. True means a light bar and therefore black tray ink.</summary>
public sealed class TrayThemeDetector
{
    private readonly object gate = new();
    private readonly ISource source;
    private bool previous; // halo_battery.pyw:1617 initializes light_taskbar=False before compute_light.
    private double lastProcessCheck = double.NegativeInfinity;
    private bool shellRunning;
    // #650: the colour last read from the bar's own text. Once it has been read, an
    // unreadable moment (MyDockFinder fading between light and dark, a window over the bar)
    // keeps it instead of falling back to the wallpaper/window guess, which is what made the
    // icons flash on Start or Alt+Tab. Kept apart from `previous`, which also holds a forced
    // White/Black: Auto -> Black -> Auto over an unreadable bar must return to the colour
    // read from the bar, not keep the forced one. Null until text is read in a top-bar run.
    private bool? lastInk;
    private string lastRule = "not sampled yet";
    private string lastSamples = "";
    public TrayThemeDetector() : this(new WindowsSource()) { }
    internal TrayThemeDetector(ISource source) => this.source = source ?? throw new ArgumentNullException(nameof(source));

    // halo_battery.pyw:2411-2426. No timers: the existing host invokes detection.
    public bool Detect(string? mode, bool windowsFallback)
    {
        lock (gate)
        {
            bool result;
            if (mode == "white") result = false;
            else if (mode == "black") result = true;
            else
            {
                bool topBar = mode == "topbar" || mode == "auto" && MyDockFinderRunning();
                if (!topBar) lastInk = null;
                result = topBar ? SampleInk() ?? SampleBar() ?? previous : windowsFallback;
            }
            return previous = result;
        }
    }
    /// <summary>Diagnostics lines for the last automatic decision. Cached; never samples the screen.</summary>
    public IReadOnlyList<string> Report()
    {
        lock (gate)
        {
            return lastSamples.Length == 0
                ? [$"MyDockFinder detected: {shellRunning}", "top bar colour from: " + lastRule]
                : [$"MyDockFinder detected: {shellRunning}", "top bar colour from: " + lastRule, "top bar text: " + lastSamples];
        }
    }
    private bool? SampleInk()
    {
        // #650: MyDockFinder's developer says the logo and the app name at the bar's left end
        // are always drawn, in the bar's text colour, so they decide first. The clock at the
        // right end is the fallback for a moment the left end can't be read.
        lastSamples = "";
        try
        {
            byte[]? left = source.BarLabel(); lastSamples = "left end: " + DescribeInk(left);
            if (Read(left, BarEnd.Left) is { } label) return Seen(label, "the bar's logo and app name");
        }
        catch { lastSamples = "left end: capture failed"; }
        try
        {
            byte[]? right = source.BarInk(); lastSamples += "; clock: " + DescribeInk(right);
            if (Read(right, BarEnd.Right) is { } clock) return Seen(clock, "the bar's clock");
        }
        catch { lastSamples += "; clock: capture failed"; }
        if (lastInk is { } kept) { lastRule = "the bar's text (unreadable now, colour kept)"; return kept; }
        return null;
        bool? Read(byte[]? pixels, BarEnd end)
        {
            if (pixels is null || ClassifyInk(pixels) is not { } ink) return null;
            // The strips are plain desktop rectangles: a window over the bar (MyDockFinder still
            // running) can put its own high-contrast content exactly there. Only a strip that
            // MyDockFinder's bar is actually drawn on counts; a covered one is unreadable.
            bool onTop;
            try { onTop = source.BarOnTop(end); }
            catch { onTop = false; }
            if (onTop) return ink;
            lastSamples += ", covered by another window"; return null;
        }
        bool Seen(bool light, string where)
        {
            lastInk = light; lastRule = where + (light ? " (dark text)" : " (light text)"); return light;
        }
    }
    public bool NeedsMonitoring(string? mode)
    {
        lock (gate) return mode == "topbar" || mode == "auto" && MyDockFinderRunning();
    }
    private bool MyDockFinderRunning()
    {
        double now = source.UtcSeconds;
        if (now - lastProcessCheck >= 10)
        {
            try { shellRunning = source.RunningProcessNames().Any(IsMyDockFinder); }
            catch { shellRunning = false; }
            lastProcessCheck = now;
        }
        return shellRunning;
    }
    private bool? SampleBar()
    {
        // halo/icons.py:712-729: no successful sample means keep the last answer,
        // not an unrelated switch back to the Windows setting.
        try
        {
            if (source.WindowsUnderBar())
            {
                int? bar = source.TopBarMedian(); lastRule = $"windows under the bar, strip luminance {bar?.ToString() ?? "unreadable"}";
                return ClassifyBar(bar, previous);
            }
            int? wall = source.WallpaperMean(); lastRule = $"wallpaper, mean luminance {wall?.ToString() ?? "unreadable"}";
            return ClassifyWallpaper(wall, previous);
        }
        catch { return previous; }
    }

    internal interface ISource
    {
        double UtcSeconds { get; }
        IReadOnlyCollection<string> RunningProcessNames();
        bool WindowsUnderBar();
        int? TopBarMedian();
        int? WallpaperMean();
        /// <summary>BGRA strip over the left end of the top bar: MyDockFinder's logo and the app name.</summary>
        byte[]? BarLabel();
        /// <summary>BGRA strip over the right end of the top bar, where MyDockFinder draws its clock.</summary>
        byte[]? BarInk();
        /// <summary>
        /// True when MyDockFinder's own window is what is drawn over that end's WHOLE strip, i.e.
        /// no other window covers any part of it and the bar isn't hidden (<see cref="StripCovered"/>).
        /// Asked only before a sample is accepted.
        /// </summary>
        bool BarOnTop(BarEnd end);
    }
    internal enum BarEnd { Left, Right }
    /// <summary>A screen rectangle, right and bottom exclusive (as GetWindowRect returns it).</summary>
    internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
    {
        internal bool IsEmpty => Right <= Left || Bottom <= Top;
        internal bool Overlaps(ScreenRect other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
    }
    /// <summary>One top-level window as the strip check sees it. Visible is false for a minimized window.</summary>
    internal readonly record struct StackedWindow(ScreenRect Bounds, bool Visible, bool Cloaked, bool ClickThrough, bool Dock);
    /// <summary>
    /// #851 review: whether a strip of the bar can't be taken as MyDockFinder's text. Walks the
    /// top-level windows from the top of the z-order down to MyDockFinder's first window over
    /// the strip (its bar). Any visible, uncloaked, non-click-through window above it that
    /// overlaps ANY part of the strip covers it: even a window over just the logo side can put
    /// enough of its own high-contrast pixels into the strip to set the colour, while the
    /// strip's centre still shows the bar. Hidden or cloaked surfaces (Start and Search stay
    /// "visible" but cloaked) and click-through overlays are skipped; windows below the bar are
    /// never reached. No MyDockFinder window over the strip (bar hidden) also means covered.
    /// </summary>
    internal static bool StripCovered(ScreenRect strip, IEnumerable<StackedWindow> topFirst)
    {
        if (strip.IsEmpty) return true;
        foreach (var window in topFirst)
        {
            if (!window.Visible || window.Cloaked || !window.Bounds.Overlaps(strip)) continue;
            if (window.Dock) return false;
            if (window.ClickThrough) continue;
            return true;
        }
        return true;
    }
    /// <summary>
    /// #650: MyDockFinder picks its own text colour, and over a mid-tone wallpaper its rule
    /// and our luminance guess disagree. Its text is drawn in the colour our icons should
    /// use, so read that: glyph pixels clearly brighter than the bar mean light text (a dark
    /// bar, so false); clearly darker mean dark text (true). Null when there is no clear text
    /// in the strip (text hidden, mid-fade, or both kinds of pixel).
    /// "Clearly" is measured against the bar itself: on the reporter's translucent bar over a
    /// light-blue wallpaper (luminance 194) the white text only reaches about 250, so an
    /// absolute "bright" cut left that bar unreadable about half the time.
    /// </summary>
    internal static bool? ClassifyInk(ReadOnlySpan<byte> bgra)
    {
        var (_, bright, dark, needed) = InkCounts(bgra);
        if (bright >= needed && bright >= 3 * dark) return false;
        if (dark >= needed && dark >= 3 * bright) return true;
        return null;
    }
    internal static (int Background, int Bright, int Dark, int Needed) InkCounts(ReadOnlySpan<byte> bgra)
    {
        int background = MedianLuminance(bgra), count = bgra.Length / 4;
        int brightCut = background + InkContrast, darkCut = background - InkContrast;
        int bright = 0, dark = 0;
        for (int i = 0; i < bgra.Length; i += 4)
        {
            int value = Luminance(bgra[i + 2], bgra[i + 1], bgra[i]);
            if (value >= brightCut) bright++;
            else if (value <= darkCut) dark++;
        }
        return (background, bright, dark, Math.Max(6, count / 200));
    }
    // For Diagnostics: what one end of the bar looked like at the last read.
    internal static string DescribeInk(byte[]? bgra)
    {
        if (bgra is null) return "no capture";
        var (background, bright, dark, needed) = InkCounts(bgra);
        return $"bar {background}, {bright} light / {dark} dark text pixels ({needed} needed)";
    }
    internal const int InkContrast = 40;
    internal static bool IsMyDockFinder(string name) => name.Equals("dock_64.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("dock_32.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("mydockfinder.exe", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("mydock", StringComparison.OrdinalIgnoreCase);
    internal static bool? ClassifyBar(int? luminance, bool? previous) => luminance is null ? previous :
        luminance >= 150 ? true : luminance <= 105 ? false : previous;
    internal static bool? ClassifyWallpaper(int? luminance, bool? previous) => luminance is null ? previous :
        luminance >= 130 ? true : luminance <= 115 ? false : previous;

    // halo/icons.py:605-671. WindowFromPoint already chooses the visible hit-tested
    // window. The source does not enumerate behind overlays or apply IsZoomed,
    // cloak, rectangle-size or foreground filters; do not invent those gates.
    internal static bool CountsAsWindow(string windowClass, string executable, long extendedStyle) =>
        !ShellClasses.Contains(windowClass) && !ShellExecutables.Contains(executable) && !IsMyDockFinder(executable) &&
        (extendedStyle & (0x20 | 0x80)) == 0;
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "progman", "workerw", "shell_traywnd", "shell_secondarytraywnd", "xamlexplorerhostislandwindow",
        "multitaskingviewframe", "taskswitcherwnd", "foregroundstaging", "windows.ui.core.corewindow",
        "applicationframeinputsinkwindow", "tasklistthumbnailwnd", "notifyiconoverflowwindow",
        "toplevelwindowforoverflowxamlisland", "xaml_windowedpopupclass", "#32768", "tooltips_class32", "syshadow"
    };
    private static readonly HashSet<string> ShellExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "shellexperiencehost.exe", "startmenuexperiencehost.exe", "searchhost.exe", "searchapp.exe",
        "searchui.exe", "textinputhost.exe", "lockapp.exe", "shellhost.exe"
    };
    internal static int Luminance(byte red, byte green, byte blue) => (19595 * red + 38470 * green + 7471 * blue + 32768) >> 16;
    internal static int MedianLuminance(ReadOnlySpan<byte> bgra)
    {
        if (bgra.Length == 0 || bgra.Length % 4 != 0) throw new ArgumentException("A complete BGRA sample is required.", nameof(bgra));
        Span<int> histogram = stackalloc int[256];
        histogram.Clear();
        for (int i = 0; i < bgra.Length; i += 4) histogram[Luminance(bgra[i + 2], bgra[i + 1], bgra[i])]++;
        int accumulated = 0, count = bgra.Length / 4;
        for (int value = 0; value < histogram.Length; value++)
        {
            accumulated += histogram[value];
            if ((long)accumulated * 2 >= count) return value;
        }
        return 0;
    }

    private sealed class WindowsSource : ISource
    {
        private readonly Dictionary<uint, string> processNames = new();
        private readonly HashSet<uint> dockProcesses = new(); // MyDockFinder pids from the last process list.
        private (string Path, long Modified, long Length)? wallpaperKey;
        private int? wallpaperMean;
        public double UtcSeconds => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d;
        public IReadOnlyCollection<string> RunningProcessNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            nint snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot == 0 || snapshot == -1) return names;
            try
            {
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>(), ExeFile = "" };
                if (!Process32FirstW(snapshot, ref entry)) return names;
                dockProcesses.Clear();
                do
                {
                    names.Add(entry.ExeFile.ToLowerInvariant());
                    if (IsMyDockFinder(entry.ExeFile)) dockProcesses.Add(entry.ProcessId);
                } while (Process32NextW(snapshot, ref entry));
            }
            finally { CloseHandle(snapshot); }
            return names;
        }
        private string ProcessName(uint pid)
        {
            if (processNames.TryGetValue(pid, out string? cached)) return cached;
            string name = "";
            nint process = OpenProcess(0x1000, false, pid);
            if (process != 0)
            {
                try
                {
                    var path = new StringBuilder(520); uint length = 520;
                    if (QueryFullProcessImageNameW(process, 0, path, ref length)) name = Path.GetFileName(path.ToString().Replace('/', '\\')).ToLowerInvariant();
                }
                finally { CloseHandle(process); }
            }
            if (processNames.Count > 256) processNames.Clear();
            processNames[pid] = name; return name;
        }
        private static double DpiScale()
        {
            try { return Math.Max(1, GetDpiForSystem() / 96d); }
            catch (EntryPointNotFoundException) { return 1; }
        }
        public bool WindowsUnderBar()
        {
            int width = GetSystemMetrics(0), y = (int)Math.Round(48 * DpiScale());
            if (width <= 0) return false;
            bool all = true;
            foreach (double fraction in new[] { .1, .3, .5, .7, .9 })
            {
                nint window = WindowFromPoint(new() { X = (int)(width * fraction), Y = y });
                if (window == 0) { all = false; continue; }
                nint root = GetAncestor(window, 2); if (root == 0) root = window;
                var windowClass = new StringBuilder(128); GetClassNameW(root, windowClass, 128);
                GetWindowThreadProcessId(root, out uint pid);
                if (!CountsAsWindow(windowClass.ToString(), ProcessName(pid), GetWindowLongPtrW(root, -20).ToInt64())) all = false;
            }
            return all;
        }
        public int? TopBarMedian()
        {
            int width = GetSystemMetrics(0), x = (int)(width * .6);
            double scale = DpiScale(); int height = Math.Max(4, (int)Math.Round(16 * scale));
            byte[]? pixels = Capture(x, (int)Math.Round(4 * scale), width - x, height, Math.Min(width - x, 400), height);
            return pixels is null ? null : MedianLuminance(pixels);
        }
        private static ScreenRect Strip(BarEnd end)
        {
            // Left: from just inside the left edge to an eighth of the width: the logo and the
            // app name (and menu titles after a short name), all in the bar's text colour. Our
            // icons sit at the right end, so they can't be read back here.
            // Right: the right tenth of the bar: MyDockFinder's clock and control icon, left of
            // which sit the tray icons (ours included), so our own colour isn't read back.
            int width = GetSystemMetrics(0);
            int x = end == BarEnd.Left ? (int)(width * .005) : (int)(width * .9);
            int right = end == BarEnd.Left ? width / 8 : (int)(width * .995);
            double scale = DpiScale(); int top = (int)Math.Round(3 * scale), height = Math.Max(6, (int)Math.Round(18 * scale));
            return new(x, top, right, top + height);
        }
        public byte[]? BarLabel() => CaptureStrip(Strip(BarEnd.Left));
        public byte[]? BarInk() => CaptureStrip(Strip(BarEnd.Right));
        private static byte[]? CaptureStrip(ScreenRect strip)
        {
            int width = strip.Right - strip.Left, height = strip.Bottom - strip.Top;
            return Capture(strip.Left, strip.Top, width, height, Math.Min(width, 400), height);
        }
        // #851 review: a sample counts only while MyDockFinder's bar is what is drawn over the
        // whole strip; the decision is StripCovered. No hit-test shortcut: a MyDockFinder hit at
        // the strip's centre said nothing about a window over the strip's other parts.
        public bool BarOnTop(BarEnd end)
        {
            ScreenRect strip = Strip(end);
            return !StripCovered(strip, TopLevelWindows(strip));
        }
        // Top-level windows from the top of the z-order down, read lazily: StripCovered stops
        // at the bar (or the first window covering the strip), so windows below it aren't read.
        // The owning process is looked up only for a window over the strip (the rest never count).
        private IEnumerable<StackedWindow> TopLevelWindows(ScreenRect strip)
        {
            nint window = GetTopWindow(0);
            for (int guard = 0; window != 0 && guard < 4096; guard++, window = GetWindow(window, 2))
            {
                if (!IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out Rect bounds)) { yield return default; continue; }
                var rect = new ScreenRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                if (Cloaked(window)) { yield return new(rect, true, true, false, false); continue; }
                bool clickThrough = (GetWindowLongPtrW(window, -20).ToInt64() & 0x20) != 0; // WS_EX_TRANSPARENT
                yield return new(rect, true, false, clickThrough, rect.Overlaps(strip) && IsDockWindow(window));
            }
        }
        private bool IsDockWindow(nint window)
        {
            GetWindowThreadProcessId(window, out uint pid);
            return pid != 0 && (dockProcesses.Contains(pid) || IsMyDockFinder(ProcessName(pid)));
        }
        private static bool Cloaked(nint window)
        {
            // Hidden UWP surfaces (Start, Search) stay "visible" but cloaked over the screen.
            try { return DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0; }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }
        public int? WallpaperMean()
        {
            var path = new StringBuilder(1024);
            string file = SystemParametersInfoW(0x73, 1024, path, 0) ? path.ToString() : "";
            try
            {
                var metadata = new FileInfo(file);
                if (metadata.Exists)
                {
                    var key = (file, metadata.LastWriteTimeUtc.Ticks, metadata.Length);
                    if (wallpaperKey != key)
                    {
                        wallpaperKey = key;
                        try { wallpaperMean = DecodeWallpaper(file); }
                        catch { wallpaperMean = null; }
                    }
                    if (wallpaperMean is not null) return wallpaperMean;
                }
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { }
            byte[]? screen = Capture(0, 0, GetSystemMetrics(0), GetSystemMetrics(1), 64, 36);
            if (screen is null) return null;
            long total = 0;
            for (int i = 0; i < screen.Length; i += 4) total += Luminance(screen[i + 2], screen[i + 1], screen[i]);
            return (int)Math.Round(total / (screen.Length / 4d));
        }
        private static unsafe int? DecodeWallpaper(string path)
        {
            using var codec = SKCodec.Create(path);
            if (codec is null) return null;
            double draftScale = Math.Min(1, Math.Max(160d / codec.Info.Width, 90d / codec.Info.Height));
            var dimensions = codec.GetScaledDimensions((float)draftScale);
            // Bound transient decode memory; oversized/unsupported images take
            // the source's64x36 screen-capture fallback, never an unbounded allocation.
            if (dimensions.Width <= 0 || dimensions.Height <= 0 || (long)dimensions.Width * dimensions.Height > 16_777_216) return null;
            var info = new SKImageInfo(dimensions.Width, dimensions.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var bitmap = SKBitmap.Decode(codec, info);
            if (bitmap is null) return null;
            var gray = new byte[checked(bitmap.Width * bitmap.Height)];
            byte* pixels = (byte*)bitmap.GetPixels();
            for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
            {
                byte* pixel = pixels + y * bitmap.RowBytes + x * 4;
                gray[y * bitmap.Width + x] = (byte)Luminance(pixel[2], pixel[1], pixel[0]);
            }
            return WallpaperLuminance(gray, bitmap.Width, bitmap.Height);
        }
    }

    // Pillow's default L-image resize is separable bicubic, a=-.5, with
    // downsampling support widened by scale and22-bit fixed coefficients.
    internal static int WallpaperLuminance(byte[] gray, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height != gray.Length) throw new ArgumentException("Invalid grayscale wallpaper.");
        var horizontal = ResampleCoefficients(width, 64); var vertical = ResampleCoefficients(height, 36);
        var rows = new byte[checked(64 * height)];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < 64; x++)
        {
            var coefficient = horizontal[x]; long sum = 1 << 21;
            for (int i = 0; i < coefficient.Weights.Length; i++) sum += gray[y * width + coefficient.Start + i] * (long)coefficient.Weights[i];
            rows[y * 64 + x] = (byte)Math.Clamp(sum >> 22, 0, 255);
        }
        long total = 0;
        for (int y = 0; y < 36; y++)
        for (int x = 0; x < 64; x++)
        {
            var coefficient = vertical[y]; long sum = 1 << 21;
            for (int i = 0; i < coefficient.Weights.Length; i++) sum += rows[(coefficient.Start + i) * 64 + x] * (long)coefficient.Weights[i];
            total += Math.Clamp(sum >> 22, 0, 255);
        }
        return (int)Math.Round(total / (64d * 36));
    }
    private sealed record Coefficient(int Start, int[] Weights);
    private static Coefficient[] ResampleCoefficients(int source, int target)
    {
        double scale = source / (double)target, filterScale = Math.Max(scale, 1), support = 2 * filterScale;
        var result = new Coefficient[target];
        for (int i = 0; i < target; i++)
        {
            double center = (i + .5) * scale;
            int start = Math.Max(0, (int)(center - support + .5)), end = Math.Min(source, (int)(center + support + .5));
            var weights = new double[end - start]; double total = 0;
            for (int j = 0; j < weights.Length; j++) { weights[j] = Cubic((start + j - center + .5) / filterScale); total += weights[j]; }
            result[i] = new(start, weights.Select(value => { double normalized = value / total * (1 << 22); return (int)(normalized + (normalized < 0 ? -.5 : .5)); }).ToArray());
        }
        return result;
    }
    private static double Cubic(double value)
    {
        double x = Math.Abs(value);
        return x < 1 ? ((1.5 * x - 2.5) * x) * x + 1 : x < 2 ? (((-.5 * x + 2.5) * x - 4) * x) + 2 : 0;
    }

    // halo/icons.py:508-545. HALFTONE/SRCCOPY with no CAPTUREBLT, no input,
    // no picker, no foreground activation and no captured cursor overlay.
    private static byte[]? Capture(int x, int y, int width, int height, int outputWidth, int outputHeight)
    {
        if (width <= 0 || height <= 0 || outputWidth <= 0 || outputHeight <= 0 || (long)outputWidth * outputHeight > 102_400) return null;
        nint screen = GetDC(0); if (screen == 0) return null;
        nint memory = 0, bitmap = 0, previous = 0; bool selected = false;
        try
        {
            memory = CreateCompatibleDC(screen); if (memory == 0) return null;
            bitmap = CreateCompatibleBitmap(screen, outputWidth, outputHeight); if (bitmap == 0) return null;
            previous = SelectObject(memory, bitmap); if (previous == 0 || previous == -1) return null;
            selected = true; SetStretchBltMode(memory, 4);
            if (!StretchBlt(memory, 0, 0, outputWidth, outputHeight, screen, x, y, width, height, 0x00CC0020)) return null;
            SelectObject(memory, previous); selected = false; // GetDIBits requires the bitmap to be unselected.
            var info = new BitmapInfo { Size = 40, Width = outputWidth, Height = -outputHeight, Planes = 1, BitCount = 32 };
            var bytes = new byte[checked(outputWidth * outputHeight * 4)];
            return GetDIBits(memory, bitmap, 0, (uint)outputHeight, bytes, ref info, 0) == outputHeight ? bytes : null;
        }
        finally
        {
            if (selected) SelectObject(memory, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, ImageSize; public int XPelsPerMeter, YPelsPerMeter; public uint ColorsUsed, ColorsImportant;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct ProcessEntry
    {
        public uint Size, Usage, ProcessId; public nuint DefaultHeap; public uint ModuleId, Threads, ParentId;
        public int BasePriority; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }
    [DllImport("kernel32.dll")] private static extern nint CreateToolhelp32Snapshot(uint flags, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Process32FirstW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Process32NextW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint GetTopWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int maximum);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SystemParametersInfoW(uint action, uint parameter, StringBuilder value, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool StretchBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint rasterOperation);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint first, uint count, [Out] byte[] bytes, ref BitmapInfo info, uint usage);
}
