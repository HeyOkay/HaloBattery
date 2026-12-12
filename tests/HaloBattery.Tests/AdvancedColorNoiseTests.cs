using System.Runtime.InteropServices;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class AdvancedColorNoiseTests
{
    private static AdvancedColorState Sdr(nint monitor = 1) => new(monitor, AdvancedColorMode.Sdr, "fixture");
    private static AdvancedColorState Hdr(nint monitor = 2) => new(monitor, AdvancedColorMode.Hdr, "fixture");
    private sealed class Backend : AdvancedColorMonitor.IBackend
    {
        public List<string> Calls { get; } = [];
        public nint MonitorHandle { get; set; } = 11;
        public string? Name { get; set; } = @"\\.\DISPLAY1";
        public uint PathCount { get; set; } = 1;
        public uint ModeCount { get; set; } = 2;
        public int BufferError { get; set; }
        public Exception? QueryException { get; set; }
        public Queue<int> PathErrors { get; } = new();
        public AdvancedColorMonitor.Path[] Items { get; set; } = [new(10, 1, 20, 5)];
        public Dictionary<uint, string?> Names { get; } = new() { [1] = @"\\.\DISPLAY1", [2] = @"\\.\DISPLAY2" };
        public Dictionary<uint, (int Error, uint Flags, uint Mode)> NewColor { get; } = new() { [5] = (0, 0, 0) };
        public Dictionary<uint, (int Error, uint Flags)> OldColor { get; } = new() { [5] = (0, 0) };
        public nint Monitor(nint window) { Calls.Add("monitor"); return MonitorHandle; }
        public string? MonitorName(nint monitor) { Calls.Add("monitor-name"); return Name; }
        public int BufferSizes(out uint paths, out uint modes)
        { Calls.Add("buffers"); paths = PathCount; modes = ModeCount; return BufferError; }
        public int Paths(uint pathCapacity, uint modeCapacity, out AdvancedColorMonitor.Path[] paths)
        {
            Calls.Add($"paths:{pathCapacity}/{modeCapacity}");
            if (QueryException is not null) throw QueryException;
            paths = Items; return PathErrors.Count == 0 ? 0 : PathErrors.Dequeue();
        }
        public int SourceName(AdvancedColorMonitor.Path path, out string? name)
        { Calls.Add($"source:{path.SourceId}"); return Names.TryGetValue(path.SourceId, out name) ? 0 : 1168; }
        public int Color2(AdvancedColorMonitor.Path path, out uint flags, out uint mode)
        {
            Calls.Add($"info2:{path.TargetId}");
            var value = NewColor.GetValueOrDefault(path.TargetId, (87, 0u, 0u));
            flags = value.Item2; mode = value.Item3; return value.Item1;
        }
        public int Color1(AdvancedColorMonitor.Path path, out uint flags)
        {
            Calls.Add($"info1:{path.TargetId}"); var value = OldColor.GetValueOrDefault(path.TargetId, (50, 0u));
            flags = value.Item2; return value.Item1;
        }
    }

    [Theory]
    [InlineData(0u, 0u, AdvancedColorMode.Sdr, .02)]
    [InlineData(241u, 0u, AdvancedColorMode.Sdr, .02)] // Capability/user preference bits alone are not active color.
    [InlineData(2u, 0u, AdvancedColorMode.Advanced, .005)]
    [InlineData(2u, 1u, AdvancedColorMode.Wcg, .005)]
    [InlineData(2u, 2u, AdvancedColorMode.Hdr, .005)]
    [InlineData(0u, 1u, AdvancedColorMode.Wcg, .005)]
    [InlineData(0u, 2u, AdvancedColorMode.Hdr, .005)]
    [InlineData(0u, 99u, AdvancedColorMode.Unknown, .005)]
    public void Info2UsesActiveModeForAcmAndHdrRatherThanCapabilities(uint flags, uint mode, AdvancedColorMode expected, double opacity)
    {
        var state = AdvancedColorMonitor.Decode2(17, flags, mode);
        Assert.Equal(expected, state.Mode);
        Assert.Equal(opacity, state.NoiseOpacity(.02));
        Assert.Equal(expected == AdvancedColorMode.Sdr, state.UseOwnNoise);
    }

    [Theory]
    [InlineData(0u, AdvancedColorMode.Sdr)]
    [InlineData(1u, AdvancedColorMode.Sdr)]
    [InlineData(8u, AdvancedColorMode.Sdr)]
    [InlineData(2u, AdvancedColorMode.Advanced)]
    [InlineData(3u, AdvancedColorMode.Advanced)]
    [InlineData(4u, AdvancedColorMode.Advanced)]
    public void LegacyEnabledAndEnforcedWideColorCompensateOwnNoise(uint flags, AdvancedColorMode expected)
    {
        var backend = new Backend(); backend.NewColor[5] = (87, 0, 0); backend.OldColor[5] = (0, flags);
        var state = AdvancedColorMonitor.ReadWindow(1, backend);
        Assert.Equal(expected, state.Mode);
        Assert.Equal(expected == AdvancedColorMode.Sdr ? .02 : .005, state.NoiseOpacity(.02));
        Assert.Equal(new[] { "monitor", "monitor-name", "buffers", "paths:1/2", "source:1", "info2:5", "info1:5" }, backend.Calls);
    }

    [Fact]
    public void ModernInfoIsPreferredAndLegacyApiIsNotCalledAfterSuccess()
    {
        var backend = new Backend(); backend.NewColor[5] = (0, 2, 1); backend.OldColor[5] = (0, 0);
        Assert.Equal(AdvancedColorMode.Wcg, AdvancedColorMonitor.ReadWindow(1, backend).Mode);
        Assert.DoesNotContain("info1:5", backend.Calls);
    }

    [Fact]
    public void UnavailableOrFailedQueriesUseConservativeDarkOpacity()
    {
        foreach (var backend in new[]
        {
            new Backend { BufferError = 5 },
            new Backend { QueryException = new EntryPointNotFoundException() },
            new Backend { MonitorHandle = 0 }, new Backend { Name = null },
        })
        {
            var result = AdvancedColorMonitor.ReadWindow(1, backend);
            Assert.Equal(AdvancedColorMode.Unknown, result.Mode); Assert.Equal(.005, result.NoiseOpacity(.02));
        }
        var both = new Backend(); both.NewColor[5] = (87, 0, 0); both.OldColor[5] = (5, 0);
        Assert.Equal(AdvancedColorMode.Unknown, AdvancedColorMonitor.ReadWindow(1, both).Mode);
        Assert.Equal(new[] { "info2:5", "info1:5" }, both.Calls.Where(c => c.StartsWith("info", StringComparison.Ordinal)));
        var noWindow = new Backend(); Assert.False(AdvancedColorMonitor.ReadWindow(0, noWindow).UseOwnNoise); Assert.Empty(noWindow.Calls);
    }

    [Theory]
    [InlineData(0u, 2u)]
    [InlineData(129u, 2u)]
    [InlineData(1u, 513u)]
    public void NativeAllocationCountsAreBoundedBeforeQuery(uint paths, uint modes)
    {
        var backend = new Backend { PathCount = paths, ModeCount = modes };
        Assert.Equal(AdvancedColorMode.Unknown, AdvancedColorMonitor.ReadWindow(1, backend).Mode);
        Assert.DoesNotContain(backend.Calls, c => c.StartsWith("paths:", StringComparison.Ordinal));
    }

    [Fact]
    public void BufferRacesRetryThreeTimesAtMostWithoutReadingIncompletePaths()
    {
        var recovered = new Backend(); recovered.PathErrors.Enqueue(122); recovered.PathErrors.Enqueue(122); recovered.PathErrors.Enqueue(0);
        Assert.True(AdvancedColorMonitor.ReadWindow(1, recovered).UseOwnNoise);
        Assert.Equal(3, recovered.Calls.Count(c => c == "buffers")); Assert.Equal(1, recovered.Calls.Count(c => c == "info2:5"));
        var changing = new Backend(); for (int i = 0; i < 4; i++) changing.PathErrors.Enqueue(122);
        var result = AdvancedColorMonitor.ReadWindow(1, changing);
        Assert.Equal(AdvancedColorMode.Unknown, result.Mode); Assert.Equal(122, result.Error);
        Assert.Equal(3, changing.Calls.Count(c => c.StartsWith("paths:", StringComparison.Ordinal)));
        Assert.DoesNotContain(changing.Calls, c => c.StartsWith("info", StringComparison.Ordinal));
    }

    [Fact]
    public void ColorFromAnotherMonitorCannotSuppressOrdinarySdr()
    {
        var backend = new Backend { Name = @"\\.\DISPLAY2", PathCount = 2, Items = [new(10, 1, 20, 5), new(10, 2, 20, 6)] };
        backend.NewColor[5] = (0, 2, 2); backend.NewColor[6] = (0, 1, 0);
        var result = AdvancedColorMonitor.ReadWindow(1, backend);
        Assert.Equal(AdvancedColorMode.Sdr, result.Mode); Assert.Equal((nint)11, result.Monitor);
        Assert.DoesNotContain("info2:5", backend.Calls); Assert.Contains("info2:6", backend.Calls);
    }

    [Fact]
    public void NoMatchingPathDoesNotGuessThePrimaryMonitor()
    {
        var backend = new Backend { Name = @"\\.\DISPLAY3" };
        Assert.False(AdvancedColorMonitor.ReadWindow(1, backend).UseOwnNoise);
        Assert.DoesNotContain(backend.Calls, c => c.StartsWith("info", StringComparison.Ordinal));
    }

    [Fact]
    public void ClonedTargetsUseAdvancedColorIfAnyMatchingTargetNeedsIt()
    {
        var backend = new Backend { PathCount = 2, Items = [new(10, 1, 20, 5), new(10, 1, 20, 6)] };
        backend.NewColor[5] = (0, 0, 0); backend.NewColor[6] = (0, 2, 2);
        Assert.Equal(AdvancedColorMode.Hdr, AdvancedColorMonitor.ReadWindow(1, backend).Mode);
        Assert.Equal(1, backend.Calls.Count(c => c == "source:1"));
        backend.NewColor[6] = (5, 0, 0); backend.OldColor[6] = (5, 0);
        Assert.Equal(AdvancedColorMode.Unknown, AdvancedColorMonitor.ReadWindow(1, backend).Mode);
    }

    [Fact]
    public void CcdLayoutsAndRequestPacketsMatchThePrimarySdkHeader()
    {
        Assert.Equal(8, Marshal.SizeOf<AdvancedColorMonitor.Luid>());
        Assert.Equal(20, Marshal.SizeOf<AdvancedColorMonitor.Header>());
        Assert.Equal(32, Marshal.SizeOf<AdvancedColorMonitor.ColorInfo1>());
        Assert.Equal(36, Marshal.SizeOf<AdvancedColorMonitor.ColorInfo2>());
        Assert.Equal(84, Marshal.SizeOf<AdvancedColorMonitor.SourceDeviceName>());
        Assert.Equal(72, Marshal.SizeOf<AdvancedColorMonitor.PathInfo>());
        Assert.Equal(64, Marshal.SizeOf<AdvancedColorMonitor.ModeInfo>());
        Assert.Equal(104, Marshal.SizeOf<AdvancedColorMonitor.MonitorInfo>());
        Assert.Equal((nint)20, Marshal.OffsetOf<AdvancedColorMonitor.PathInfo>(nameof(AdvancedColorMonitor.PathInfo.Target)));
        Assert.Equal((nint)32, Marshal.OffsetOf<AdvancedColorMonitor.ColorInfo2>(nameof(AdvancedColorMonitor.ColorInfo2.Mode)));
        long source = unchecked((long)0x89abcdef01234567UL), target = 0x1234567887654321;
        var path = new AdvancedColorMonitor.Path(source, 7, target, 8);
        var header2 = AdvancedColorMonitor.RequestHeader(path, 15, 36);
        Assert.Equal(15u, header2.Type); Assert.Equal(36u, header2.Size); Assert.Equal(target, header2.Adapter.Value); Assert.Equal(8u, header2.Id);
        var header1 = AdvancedColorMonitor.RequestHeader(path, 9, 32);
        Assert.Equal(9u, header1.Type); Assert.Equal(32u, header1.Size); Assert.Equal(target, header1.Adapter.Value);
        var sourceHeader = AdvancedColorMonitor.RequestHeader(path, 1, 84, true);
        Assert.Equal(source, sourceHeader.Adapter.Value); Assert.Equal(7u, sourceHeader.Id); Assert.Equal(1u, sourceHeader.Type);
        Assert.Equal(2u, AdvancedColorMonitor.ActivePaths);
    }

    [Fact]
    public void RefreshNeverQueriesInlineAndQueuesOnlyOneWorkerAndPublication()
    {
        var work = new Queue<Action>(); var ui = new Queue<Action>(); var applied = new List<AdvancedColorState>(); int queries = 0;
        using var refresh = new AdvancedColorRefresh(() => { queries++; return Sdr(); }, ui.Enqueue, applied.Add, work.Enqueue);
        for (int i = 0; i < 40; i++) refresh.Request();
        Assert.Equal(0, queries); Assert.Single(work); Assert.Single(ui); Assert.True(refresh.IsQueryInFlight);
        ui.Dequeue()(); Assert.Equal(AdvancedColorMode.Unknown, Assert.Single(applied).Mode);
        work.Dequeue()(); Assert.Equal(1, queries); Assert.Single(ui); Assert.False(refresh.IsQueryInFlight);
        ui.Dequeue()(); Assert.Equal(.02, applied[^1].NoiseOpacity(.02));
    }

    [Fact]
    public void AChangeDuringAQueryRejectsOldMonitorAndCoalescesToNewestState()
    {
        var work = new Queue<Action>(); var ui = new Queue<Action>(); var applied = new List<AdvancedColorState>(); int queries = 0;
        AdvancedColorRefresh? refresh = null;
        refresh = new AdvancedColorRefresh(() =>
        {
            queries++;
            if (queries == 1) { refresh!.Request(); return Sdr(1); }
            return Hdr(2);
        }, ui.Enqueue, applied.Add, work.Enqueue);
        using (refresh)
        {
            refresh.Request(); ui.Dequeue()(); work.Dequeue()();
            Assert.Equal(2, queries); Assert.Single(ui); ui.Dequeue()();
            Assert.Equal(AdvancedColorMode.Hdr, applied[^1].Mode); Assert.Equal((nint)2, applied[^1].Monitor);
            Assert.DoesNotContain(applied, state => state.UseOwnNoise);
        }
    }

    [Fact]
    public void NewRequestInvalidatesAnOldSdrReplyAlreadyQueuedForTheUi()
    {
        var work = new Queue<Action>(); var ui = new Queue<Action>(); var applied = new List<AdvancedColorState>(); var current = Sdr();
        using var refresh = new AdvancedColorRefresh(() => current, ui.Enqueue, applied.Add, work.Enqueue);
        refresh.Request(); ui.Dequeue()(); work.Dequeue()(); // Old SDR is queued, not presented.
        current = Hdr(); refresh.Request(); Assert.Single(ui);
        ui.Dequeue()(); Assert.Equal(AdvancedColorMode.Unknown, applied[^1].Mode);
        work.Dequeue()(); ui.Dequeue()(); Assert.Equal(AdvancedColorMode.Hdr, applied[^1].Mode);
        Assert.DoesNotContain(applied, state => state.UseOwnNoise);
    }

    [Fact]
    public void DisposalBeforeWorkOrAfterCompletionRejectsAllLateCallbacks()
    {
        var work = new Queue<Action>(); var ui = new Queue<Action>(); var applied = new List<AdvancedColorState>(); int queries = 0;
        var refresh = new AdvancedColorRefresh(() => { queries++; return Sdr(); }, ui.Enqueue, applied.Add, work.Enqueue);
        refresh.Request(); refresh.Dispose(); refresh.Dispose(); ui.Dequeue()(); work.Dequeue()(); refresh.Request();
        Assert.Equal(0, queries); Assert.Empty(applied); Assert.Empty(work); Assert.Empty(ui);
        var second = new AdvancedColorRefresh(SdrResult, ui.Enqueue, applied.Add, work.Enqueue);
        second.Request(); ui.Dequeue()(); applied.Clear(); work.Dequeue()(); second.Dispose(); ui.Dequeue()(); Assert.Empty(applied);
        static AdvancedColorState SdrResult() => Sdr();
    }

    [Fact]
    public void QueryFailureUsesConservativeOpacityAndDisposalRejectsPublication()
    {
        var work = new Queue<Action>(); var ui = new Queue<Action>(); var applied = new List<AdvancedColorState>();
        using (var failed = new AdvancedColorRefresh(() => throw new InvalidOperationException("fixture"), ui.Enqueue, applied.Add, work.Enqueue))
        {
            failed.Request(); ui.Dequeue()(); work.Dequeue()(); ui.Dequeue()();
            Assert.Equal("QueryFailed", applied[^1].Source); Assert.All(applied, s => Assert.Equal(.005, s.NoiseOpacity(.02)));
        }
        applied.Clear(); AdvancedColorRefresh? retiring = null;
        retiring = new AdvancedColorRefresh(() => { retiring!.Dispose(); return Sdr(); }, ui.Enqueue, applied.Add, work.Enqueue);
        retiring.Request(); ui.Dequeue()(); applied.Clear(); work.Dequeue()(); Assert.Empty(ui); Assert.Empty(applied); retiring.Dispose();
    }
    [Theory]
    [InlineData(AdvancedColorMode.Sdr, false, .02f)]
    [InlineData(AdvancedColorMode.Sdr, true, .02f)]
    [InlineData(AdvancedColorMode.Advanced, false, .005f)]
    [InlineData(AdvancedColorMode.Advanced, true, .02f)]
    [InlineData(AdvancedColorMode.Wcg, false, .005f)]
    [InlineData(AdvancedColorMode.Wcg, true, .02f)]
    [InlineData(AdvancedColorMode.Hdr, false, .005f)]
    [InlineData(AdvancedColorMode.Hdr, true, .02f)]
    [InlineData(AdvancedColorMode.Unknown, false, .005f)]
    [InlineData(AdvancedColorMode.Unknown, true, .02f)]
    public void EffectiveOpacityMatchesThemeAndColorModeAsAFloat(AdvancedColorMode mode, bool light, float expected)
    {
        var state = new AdvancedColorState(1, mode, "fixture");
        float opacity = (float)state.NoiseOpacity(.02, light);
        Assert.Equal(expected, opacity);
        // The small value is kept as float, not an alpha rounded to1/255.
        if (expected == .005f) Assert.NotEqual(1f / 255, opacity);
    }

    [Fact]
    public void ThemeSwitchRecalculatesTheCurrentModeWithoutAnotherNativeQuery()
    {
        foreach (var mode in Enum.GetValues<AdvancedColorMode>())
        {
            var state = new AdvancedColorState(1, mode, "cached");
            float dark = mode == AdvancedColorMode.Sdr ? .02f : .005f;
            Assert.Equal(dark, (float)state.NoiseOpacity(.02, false));
            Assert.Equal(.02f, (float)state.NoiseOpacity(.02, true));
            Assert.Equal(dark, (float)state.NoiseOpacity(.02, false));
        }
    }

    [Fact]
    public void PendingAndCompletedColorChangesRetainConservativeNoiseThroughThemeChanges()
    {
        var work = new Queue<Action>(); var ui = new Queue<Action>(); var current = Sdr();
        AdvancedColorState applied = AdvancedColorState.Unknown("initial"); bool light = false;
        using var refresh = new AdvancedColorRefresh(() => current, ui.Enqueue, state => applied = state, work.Enqueue);
        float Opacity() => (float)applied.NoiseOpacity(.02, light);
        Assert.Equal(.005f, Opacity());
        refresh.Request(); ui.Dequeue()(); Assert.Equal(.005f, Opacity());
        light = true; Assert.Equal(.02f, Opacity());
        work.Dequeue()(); ui.Dequeue()(); Assert.Equal(.02f, Opacity());
        light = false; Assert.Equal(.02f, Opacity()); // Known SDR.
        current = Hdr(); refresh.Request(); ui.Dequeue()(); Assert.Equal(.005f, Opacity());
        work.Dequeue()(); ui.Dequeue()(); Assert.Equal(.005f, Opacity());
        light = true; Assert.Equal(.02f, Opacity());
        light = false; Assert.Equal(.005f, Opacity());
    }

}
