using System.Runtime.InteropServices;

namespace HaloBattery.Tray.Shell;

public enum AdvancedColorMode { Unknown, Sdr, Advanced, Wcg, Hdr }

/// <summary>Only a positively identified ordinary SDR monitor retains the own noise layer.</summary>
public readonly record struct AdvancedColorState(nint Monitor, AdvancedColorMode Mode, string Source, int Error = 0)
{
    public bool UseOwnNoise => Mode == AdvancedColorMode.Sdr;
    // Preserve SDR; compensate linear scRGB over dark Acrylic. Unknown/pending
    // uses the same conservative per-theme value, never a zero-to-noise flash.
    public double NoiseOpacity(double sdrOpacity, bool lightTheme = false) =>
        UseOwnNoise || lightTheme ? sdrOpacity : sdrOpacity * .25;
    public static AdvancedColorState Unknown(string source, int error = 0, nint monitor = 0) => new(monitor, AdvancedColorMode.Unknown, source, error);
}

/// <summary>Read-only CCD query. Call off the UI thread; never changes display configuration.</summary>
public static partial class AdvancedColorMonitor
{
    internal const uint ActivePaths = 2;
    internal const uint MaximumPaths = 128, MaximumModes = 512;
    internal const int MaximumAttempts = 3;
    internal const int InsufficientBuffer = 122;
    internal readonly record struct Path(long SourceAdapter, uint SourceId, long TargetAdapter, uint TargetId);
    internal interface IBackend
    {
        nint Monitor(nint window);
        string? MonitorName(nint monitor);
        int BufferSizes(out uint paths, out uint modes);
        int Paths(uint pathCapacity, uint modeCapacity, out Path[] paths);
        int SourceName(Path path, out string? name);
        int Color2(Path path, out uint flags, out uint mode);
        int Color1(Path path, out uint flags);
    }

    public static AdvancedColorState ReadWindow(nint window) => ReadWindow(window, NativeBackend.Instance);
    internal static AdvancedColorState ReadWindow(nint window, IBackend backend)
    {
        nint monitor = 0;
        try
        {
            if (window == 0) return AdvancedColorState.Unknown("NoWindow", 87);
            monitor = backend.Monitor(window);
            if (monitor == 0) return AdvancedColorState.Unknown("NoMonitor", 1168);
            string? name = backend.MonitorName(monitor);
            if (string.IsNullOrEmpty(name)) return AdvancedColorState.Unknown("NoMonitorName", 1168, monitor);
            Path[] paths = [];
            for (int attempt = 0; attempt < MaximumAttempts; attempt++)
            {
                int error = backend.BufferSizes(out uint pathCount, out uint modeCount);
                if (error != 0) return AdvancedColorState.Unknown("GetDisplayConfigBufferSizes", error, monitor);
                if (pathCount is 0 or > MaximumPaths || modeCount > MaximumModes)
                    return AdvancedColorState.Unknown("DisplayConfigBounds", 87, monitor);
                error = backend.Paths(pathCount, modeCount, out paths);
                if (error == InsufficientBuffer) { if (attempt + 1 == MaximumAttempts) return AdvancedColorState.Unknown("QueryDisplayConfig", error, monitor); continue; }
                if (error != 0) return AdvancedColorState.Unknown("QueryDisplayConfig", error, monitor);
                if (paths.Length > pathCount) return AdvancedColorState.Unknown("DisplayConfigBounds", 87, monitor);
                break;
            }
            AdvancedColorState? unknown = null;
            bool matched = false;
            // Clone paths share a source name. Check all matching targets; never
            // use the primary monitor or another screen's HDR capability as a proxy.
            var names = new Dictionary<(long Adapter, uint Id), string?>();
            foreach (var path in paths)
            {
                var source = (path.SourceAdapter, path.SourceId);
                if (!names.TryGetValue(source, out string? sourceName))
                {
                    if (backend.SourceName(path, out sourceName) != 0) sourceName = null;
                    names.Add(source, sourceName);
                }
                if (!string.Equals(name, sourceName, StringComparison.OrdinalIgnoreCase)) continue;
                matched = true;
                int error2 = backend.Color2(path, out uint flags2, out uint mode);
                if (error2 == 0)
                {
                    var result = Decode2(monitor, flags2, mode);
                    if (result.Mode is AdvancedColorMode.Advanced or AdvancedColorMode.Wcg or AdvancedColorMode.Hdr) return result;
                    if (result.Mode == AdvancedColorMode.Unknown) unknown = result;
                    continue;
                }
                int error1 = backend.Color1(path, out uint flags1);
                if (error1 == 0)
                {
                    var result = Decode1(monitor, flags1);
                    if (result.Mode == AdvancedColorMode.Advanced) return result;
                }
                else unknown = AdvancedColorState.Unknown($"AdvancedColorInfo2:{error2}/Info1", error1, monitor);
            }
            return unknown ?? (matched ? new(monitor, AdvancedColorMode.Sdr, "DisplayConfig:SDR") : AdvancedColorState.Unknown("MonitorPathNotFound", 1168, monitor));
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException or InvalidOperationException)
        {
            return AdvancedColorState.Unknown("DisplayConfigUnavailable", 50, monitor);
        }
    }

    internal static AdvancedColorState Decode2(nint monitor, uint flags, uint mode) => mode switch
    {
        1 => new(monitor, AdvancedColorMode.Wcg, "AdvancedColorInfo2:WCG"),
        2 => new(monitor, AdvancedColorMode.Hdr, "AdvancedColorInfo2:HDR"),
        0 when (flags & 2) != 0 => new(monitor, AdvancedColorMode.Advanced, "AdvancedColorInfo2:Active"),
        0 => new(monitor, AdvancedColorMode.Sdr, "AdvancedColorInfo2:SDR"),
        _ => AdvancedColorState.Unknown("AdvancedColorInfo2:UnknownMode", 87, monitor),
    };
    internal static AdvancedColorState Decode1(nint monitor, uint flags) => (flags & 6) != 0
        ? new(monitor, AdvancedColorMode.Advanced, "AdvancedColorInfo1:Enabled")
        : new(monitor, AdvancedColorMode.Sdr, "AdvancedColorInfo1:SDR");

    // ABI source: Windows SDK10.0.26100.0 um/wingdi.h lines2931-3010,
    //3062-3080,3167-3241. OldInfo32bytes, Info2=36 (UINT32 union), Header20.
    // https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-displayconfiggetdeviceinfo
    // https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-querydisplayconfig
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct Luid
    {
        internal uint Low; internal int High;
        internal readonly long Value => ((long)High << 32) | Low;
        internal static Luid From(long value) => new() { Low = unchecked((uint)value), High = (int)(value >> 32) };
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct Header
    { internal uint Type, Size; internal Luid Adapter; internal uint Id; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct ColorInfo1
    { internal Header Header; internal uint Flags, Encoding, Bits; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct ColorInfo2
    { internal Header Header; internal uint Flags, Encoding, Bits, Mode; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal unsafe struct SourceDeviceName
    { internal Header Header; internal fixed char Name[32]; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct SourceInfo
    { internal Luid Adapter; internal uint Id, ModeIndex, Status; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct TargetInfo
    {
        internal Luid Adapter; internal uint Id, ModeIndex, Technology, Rotation, Scaling;
        internal uint RefreshNumerator, RefreshDenominator, ScanLine; internal int Available; internal uint Status;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct PathInfo
    { internal SourceInfo Source; internal TargetInfo Target; internal uint Flags; }
    [StructLayout(LayoutKind.Explicit, Size = 64)] internal struct ModeInfo
    { [FieldOffset(0)] internal ulong Alignment; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct Rect
    { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal unsafe struct MonitorInfo
    { internal uint Size; internal Rect Monitor, Work; internal uint Flags; internal fixed char Device[32]; }

    internal static Header RequestHeader(Path path, uint type, uint size, bool source = false) => new()
    { Type = type, Size = size, Adapter = Luid.From(source ? path.SourceAdapter : path.TargetAdapter), Id = source ? path.SourceId : path.TargetId };

    private sealed unsafe partial class NativeBackend : IBackend
    {
        internal static readonly NativeBackend Instance = new();
        public nint Monitor(nint window) => MonitorFromWindow(window, 2);
        public string? MonitorName(nint monitor)
        {
            MonitorInfo info = new() { Size = (uint)sizeof(MonitorInfo) };
            return GetMonitorInfo(monitor, ref info) != 0 ? ReadName(info.Device) : null;
        }
        public int BufferSizes(out uint paths, out uint modes) => GetDisplayConfigBufferSizes(ActivePaths, out paths, out modes);
        public int Paths(uint pathCapacity, uint modeCapacity, out Path[] paths)
        {
            paths = [];
            if (pathCapacity is 0 or > MaximumPaths || modeCapacity > MaximumModes) return 87;
            var nativePaths = new PathInfo[(int)pathCapacity]; var modes = new ModeInfo[(int)modeCapacity];
            uint pathCount = pathCapacity, modeCount = modeCapacity; int error;
            fixed (PathInfo* path = nativePaths) fixed (ModeInfo* mode = modes)
                error = QueryDisplayConfig(ActivePaths, ref pathCount, path, ref modeCount, mode, 0);
            if (error != 0) return error;
            if (pathCount > pathCapacity || modeCount > modeCapacity) return 87;
            paths = new Path[(int)pathCount];
            for (int i = 0; i < paths.Length; i++)
                paths[i] = new(nativePaths[i].Source.Adapter.Value, nativePaths[i].Source.Id, nativePaths[i].Target.Adapter.Value, nativePaths[i].Target.Id);
            return 0;
        }
        private static string ReadName(char* value)
        {
            var name = new ReadOnlySpan<char>(value, 32); int end = name.IndexOf('\0');
            return new string(end < 0 ? name : name[..end]);
        }
        public int SourceName(Path path, out string? name)
        {
            SourceDeviceName info = new() { Header = RequestHeader(path, 1, (uint)sizeof(SourceDeviceName), true) };
            int error = DisplayConfigGetDeviceInfo(&info.Header); name = error == 0 ? ReadName(info.Name) : null; return error;
        }
        public int Color2(Path path, out uint flags, out uint mode)
        {
            ColorInfo2 info = new() { Header = RequestHeader(path, 15, (uint)sizeof(ColorInfo2)) };
            int error = DisplayConfigGetDeviceInfo(&info.Header); flags = info.Flags; mode = info.Mode; return error;
        }
        public int Color1(Path path, out uint flags)
        {
            ColorInfo1 info = new() { Header = RequestHeader(path, 9, (uint)sizeof(ColorInfo1)) };
            int error = DisplayConfigGetDeviceInfo(&info.Header); flags = info.Flags; return error;
        }
        [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint window, uint flags);
        [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);
        [LibraryImport("user32.dll")] private static partial int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [LibraryImport("user32.dll")] private static partial int QueryDisplayConfig(uint flags, ref uint paths, PathInfo* pathArray, ref uint modes, ModeInfo* modeArray, nint topology);
        [LibraryImport("user32.dll")] private static partial int DisplayConfigGetDeviceInfo(Header* request);
    }
}

/// <summary>One nonblocking CCD worker, coalesced requests and generation-guarded UI publication.</summary>
public sealed class AdvancedColorRefresh : IDisposable
{
    private readonly object gate = new();
    private readonly Func<AdvancedColorState> query;
    private readonly Action<Action> dispatch, schedule;
    private readonly Action<AdvancedColorState> changed;
    private long generation;
    private bool running, pending, disposed, publicationQueued;
    private long publicationGeneration;
    private AdvancedColorState publication;
    public AdvancedColorRefresh(Func<AdvancedColorState> query, Action<Action> dispatch, Action<AdvancedColorState> changed)
        : this(query, dispatch, changed, action => { _ = Task.Run(action); }) { }
    internal AdvancedColorRefresh(Func<AdvancedColorState> query, Action<Action> dispatch, Action<AdvancedColorState> changed, Action<Action> schedule)
    { this.query = query; this.dispatch = dispatch; this.changed = changed; this.schedule = schedule; }
    public bool IsQueryInFlight { get { lock (gate) return running; } }
    public void Request()
    {
        long epoch; bool launch;
        lock (gate)
        {
            if (disposed) return;
            epoch = ++generation; pending = true; launch = !running; if (launch) running = true;
        }
        Publish(epoch, AdvancedColorState.Unknown("Pending"));
        if (launch) schedule(Run);
    }
    private void Run()
    {
        while (true)
        {
            long epoch;
            lock (gate)
            {
                if (disposed) { running = false; return; }
                epoch = generation; pending = false;
            }
            AdvancedColorState result;
            try { result = query(); }
            catch (Exception) { result = AdvancedColorState.Unknown("QueryFailed", 31); }
            lock (gate)
            {
                if (disposed) { running = false; return; }
                if (pending || epoch != generation) continue;
                running = false;
            }
            Publish(epoch, result); return;
        }
    }
    private void Publish(long epoch, AdvancedColorState state)
    {
        lock (gate)
        {
            if (disposed || epoch != generation) return;
            publicationGeneration = epoch; publication = state;
            if (publicationQueued) return;
            publicationQueued = true;
        }
        dispatch(() =>
        {
            lock (gate)
            {
                publicationQueued = false;
                if (!disposed && publicationGeneration == generation) changed(publication);
            }
        });
    }
    public void Dispose() { lock (gate) { disposed = true; generation++; pending = false; } }
}
