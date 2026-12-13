using System.Diagnostics;
using System.Text.Json.Nodes;
using HaloBattery.Core.History;
using HaloBattery.Tray.Shell;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>Lazy day card in the permanent native process. The live HWND is
/// reused on device switching; closing retires its complete native surface.</summary>
internal sealed class NativeSkiaDay : NativeSkiaSurface
{
    private readonly NativeDayRenderer renderer;
    private readonly Action<Action> post;
    private readonly NativeAnimationClock infoClock;
    private NativeSurfaceDismiss? dismissal;
    private BatteryDayData? model;
    private TrayAnchor? anchor;
    private long shownAt, fadeAt,presentationStartedAt;
    private sealed record PendingDay(BatteryDayData Data,TrayAnchor Anchor,bool Activate,long RequestTicks);
    private readonly NativeSurfacePendingRequest<PendingDay> pendingPresentation=new();
    private int queuedShows;
    private float opacity, fadeFrom;
    private double? firstFrameMs;
    private double? prepareElapsedMs;
    private bool pointerInside, fading, fadeShowing, disposed;
    private int generation, shows, reuses;
    public event Action? Changed;
    public event Action? RefreshRequested;
    internal bool NextShowIsNonActivatingResourceProbe {get;set;}
    internal NativeSkiaDay(Action<Action> post, string? fontDirectory = null) : base(post)
    { this.post = post; renderer = new(fontDirectory); infoClock=new(post,AdvanceInfoFade); }

    internal void Show(BatteryDayData data, TrayAnchor trayAnchor)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        bool activate=!NextShowIsNonActivatingResourceProbe;NextShowIsNonActivatingResourceProbe=false;
        var request=new PendingDay(data,trayAnchor,activate,Stopwatch.GetTimestamp());
        if(IsClosing)
        {
            pendingPresentation.Replace(request);queuedShows++;firstFrameMs=null;Changed?.Invoke();return;
        }
        Present(request);
    }
    private void Present(PendingDay request)
    {
        var data=request.Data;var trayAnchor=request.Anchor;bool activate=request.Activate;
        bool reuse = IsVisible;
        shownAt=request.RequestTicks;presentationStartedAt=Stopwatch.GetTimestamp(); ++generation; ++shows; if (reuse) ++reuses;
        model = data; anchor = trayAnchor;
        infoClock.Stop();pointerInside = false; fading = false; opacity = 0;
        long prepareStarted = Stopwatch.GetTimestamp();
        renderer.Prepare(data);
        prepareElapsedMs = Stopwatch.GetElapsedTime(prepareStarted).TotalMilliseconds;
        Position(beginShow: true);
        firstFrameMs = FirstFrameTicks >= shownAt ? Stopwatch.GetElapsedTime(shownAt, FirstFrameTicks).TotalMilliseconds : null;
        dismissal?.Dispose();
        dismissal = new(post,hwnd=>OwnsWindow(hwnd),(x,y)=>ContainsVisualPoint(x,y)||
            anchor is { } a && x >= a.Left && x < a.Right && y >= a.Top && y < a.Bottom, () => Hide());
        if (activate)
        {
            NativeSurfaceInterop.SetForegroundWindow(Handle);
            NativeSurfaceInterop.SetFocus(Handle);
            if (FromWidget) RestackLiveSurfaces();
        }
        StartTimer(2, 60000); Changed?.Invoke();
    }
    protected override Action? TakePendingExitContinuation(double progress,byte alpha)
    {
        if(!pendingPresentation.TrySchedule(progress,alpha,out long ticket))return null;
        return ()=>
        {
            if(disposed||!pendingPresentation.TryTake(ticket,out var request))return;
            try{Present(request);}
            catch{pendingPresentation.Cancel();base.Hide(false);throw;}
        };
    }
    internal void ApplyModel(BatteryDayData data)
    {
        if (!IsVisible || disposed) return;
        if(IsClosing)
        {
            if(pendingPresentation.Latest is {} pending&&pending.Data.Key==data.Key)pendingPresentation.Replace(pending with{Data=data});
            return;
        }
        float oldHeight = renderer.Height;
        model = data;renderer.Prepare(data,Scale);
        if (Math.Abs(oldHeight - renderer.Height) > .01f) Position(); else Invalidate();
        Changed?.Invoke();
    }
    private void Position(bool beginShow = false)
    {
        if (model is null || anchor is null) return;
        int cx = anchor.Left + (anchor.Right - anchor.Left) / 2, cy = anchor.Top + (anchor.Bottom - anchor.Top) / 2;
        var monitor = new NativeSurfaceInterop.MONITORINFO { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeSurfaceInterop.MONITORINFO>() };
        NativeSurfaceInterop.GetMonitorInfoW(NativeSurfaceInterop.MonitorFromPoint(new(cx, cy), 2), ref monitor);
        var work = monitor.Work;
        float scale = NativeSurfaceInterop.DpiAt(cx, cy) / 96f;
        renderer.Prepare(model,scale);
        int width = (int)Math.Round(NativeDayLayout.Width * scale), height = (int)Math.Ceiling(renderer.Height * scale);
        var taskbar = Taskbar(monitor, anchor);
        SetMotionDirection(NativeSurfaceInterop.TaskbarEdge(cx, cy));
        SetWorkArea(work);
        var position = NativeDayLayout.Place(cx, cy, width, height, work.Left, work.Top, work.Right, work.Bottom,
            taskbar.Left, taskbar.Top, taskbar.Right, taskbar.Bottom, scale);
        if (beginShow) ShowAt(position.X, position.Y, width, height, model.Light);
        else RepositionAt(position.X, position.Y, width, height, Light);
    }
    private static NativeSurfaceInterop.RECT Taskbar(NativeSurfaceInterop.MONITORINFO monitor, TrayAnchor tray)
    {
        var m = monitor.Monitor; var w = monitor.Work;
        if (w.Bottom < m.Bottom) return new(m.Left, w.Bottom, m.Right, m.Bottom);
        if (w.Top > m.Top) return new(m.Left, m.Top, m.Right, w.Top);
        if (w.Left > m.Left) return new(m.Left, m.Top, w.Left, m.Bottom);
        if (w.Right < m.Right) return new(w.Right, m.Top, m.Right, m.Bottom);
        // Auto-hidden taskbar retains the closest monitor edge, not the cursor.
        int cx = tray.Left + (tray.Right - tray.Left) / 2, cy = tray.Top + (tray.Bottom - tray.Top) / 2;
        var edges = new[] { (Math.Abs(cy - m.Bottom), 0), (Math.Abs(cy - m.Top), 1), (Math.Abs(cx - m.Left), 2), (Math.Abs(cx - m.Right), 3) };
        return edges.MinBy(e => e.Item1).Item2 switch
        {
            1 => new(w.Left, w.Top - 1, w.Right, w.Top), 2 => new(w.Left - 1, w.Top, w.Left, w.Bottom),
            3 => new(w.Right, w.Top, w.Right + 1, w.Bottom), _ => new(w.Left, w.Bottom, w.Right, w.Bottom + 1)
        };
    }
    protected override void Draw(SKCanvas canvas, SKRect bounds, float scale)
    {
        if (model is not null) renderer.Draw(canvas, model.Light == Light ? model : model with { Light = Light }, scale, NativeSurfaceInterop.Accent(Light), opacity);
    }
    protected override void OnDpiChanged() => Position();
    protected override void OnThemeChanged(bool light)
    {
        if (model is not null) model = model with { Light = light };
    }
    protected override void OnMouseMove(float xDip, float yDip) => Hover(renderer.InfoTarget.Contains(xDip,yDip));
    protected override void OnMouseLeave() => Hover(false);
    internal void Hover(bool inside)
    {
        if (!IsVisible || pointerInside == inside) return;
        pointerInside = inside;
        if (inside) { if (opacity > 0) Fade(true); else StartTimer(4, NativeDayLayout.HoverDelayMs); }
        else { StopTimer(4); Fade(false); }
    }
    private void Fade(bool show)
    {
        if(!NativeSurfaceInterop.AnimationsEnabled())
        {
            opacity=show?1:0;fadeShowing=show;fading=false;infoClock.Stop();Invalidate();return;
        }
        if (show == fadeShowing && fading) return;
        if (!show && opacity == 0) { fading = false; infoClock.Stop(); return; }
        fadeShowing = show; fadeFrom = opacity; fadeAt = Stopwatch.GetTimestamp(); fading = true;
        var bounds=NativeSurfaceInterop.Bounds(Handle);
        infoClock.Begin(NativeAnimationClock.RefreshRateAt(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2).UsedHz);
        infoClock.ScheduleNext();
    }
    protected override void OnTimer(nuint id)
    {
        if (id == 2)
        {
            RefreshRequested?.Invoke();
        }
        else if (id == 4)
        {
            StopTimer(4); if (pointerInside) Fade(true);
        }
    }
    private void AdvanceInfoFade()
    {
        if(!IsVisible||!fading){infoClock.Stop();return;}
        double t = Math.Clamp(Stopwatch.GetElapsedTime(fadeAt).TotalMilliseconds / (fadeShowing ? NativeDayLayout.FadeInMs : NativeDayLayout.FadeOutMs), 0, 1);
        float eased=NativeDayLayout.InfoEasing(t);
        opacity = fadeFrom + ((fadeShowing ? 1 : 0) - fadeFrom) * eased;
        Invalidate();infoClock.RecordSubmission(Stopwatch.GetTimestamp(),(int)Math.Round(opacity*255));
        if(t>=1){fading=false;infoClock.Stop();}
    }
    protected override void OnKeyDown(uint key)
    {
        if (key != 0x1B) return;
        if (opacity > 0 || pointerInside) { pointerInside = false; Fade(false); } else Hide();
    }
    internal new void Hide(bool animated = true)
    {
        pendingPresentation.Cancel();
        dismissal?.Dispose(); dismissal = null;
        StopTimer(2); StopTimer(4); infoClock.Stop(); pointerInside = false; fading = false;
        base.Hide(animated);
    }
    protected override void OnDismissed()
    {
        pendingPresentation.Cancel();
        dismissal?.Dispose(); dismissal = null;
        StopTimer(2); StopTimer(4); infoClock.Stop(); pointerInside = false; fading = false; opacity = 0;
        model = null; anchor = null;
        renderer.ReleaseTransientAssets();
        Changed?.Invoke();
    }
    internal JsonObject Diagnostics() => new()
    {
        ["Kind"] = "NativeSkiaDay", ["Visible"] = IsVisible, ["Handle"] = Handle.ToInt64(),
        ["Generation"] = generation, ["Shows"] = shows, ["LiveReuses"] = reuses,
        ["Closing"]=IsClosing,["QueuedShows"]=queuedShows,["PendingDeviceKey"]=pendingPresentation.Latest?.Data.Key,["QueuedRequestQpc"]=pendingPresentation.Latest?.RequestTicks,
        ["RequestQpc"]=shownAt,["PresentationStartedQpc"]=presentationStartedAt,["QueuedWaitMs"]=presentationStartedAt>=shownAt&&shownAt!=0?Stopwatch.GetElapsedTime(shownAt,presentationStartedAt).TotalMilliseconds:null,
        ["DeviceKey"] = model?.Key, ["DeviceName"] = model?.Name, ["Light"] = Light,
        ["Number"] = model is null ? null : NativeDayLayout.Number(model), ["HasPercent"] = model is not null && NativeDayLayout.HasPercent(model),
        ["WidthDip"] = NativeDayLayout.Width, ["HeightDip"] = renderer.Height, ["Scale"] = Scale,
        ["PlotWidth"] = NativeDayLayout.PlotWidth, ["PlotHeight"] = NativeDayLayout.PlotHeight,
        ["SummaryHeight"]=renderer.SummaryHeight,["PlotTop"]=renderer.Geometry.PlotTop,
        ["HeadingTop"]=renderer.Geometry.HeadingTop,["Surface"]=SurfaceVisualDiagnostics(),
        ["MediumNominalMetricFamily"]=renderer.MediumMetricFamily,
        ["NameLayout"]=new JsonObject{["x"]=renderer.NameBounds.Left,["y"]=renderer.NameBounds.Top,["width"]=renderer.NameBounds.Width,["height"]=renderer.NameBounds.Height},
        ["TodayLayout"]=new JsonObject{["x"]=renderer.TodayBounds.Left,["y"]=renderer.TodayBounds.Top,["width"]=renderer.TodayBounds.Width,["height"]=renderer.TodayBounds.Height},
        ["InfoTarget"]=new JsonObject{["x"]=renderer.InfoTarget.Left,["y"]=renderer.InfoTarget.Top,["width"]=renderer.InfoTarget.Width,["height"]=renderer.InfoTarget.Height},
        ["Foreground"] = renderer.Foreground.ToString(), ["Secondary"] = renderer.Secondary.ToString(),
        ["Battery"] = renderer.Battery.ToString(), ["Charging"] = renderer.Charging.ToString(),
        ["Progress"] = model is null ? null : NativeDayLayout.Progress(model),
        ["MarkerX"] = model is null ? null : NativeDayLayout.Progress(model) * NativeDayLayout.PlotWidth,
        ["Bars"] = model is null ? 0 : NativeDayLayout.Bars(model).Length,
        ["Forecast"] = model is not null && NativeDayLayout.Projection(model).Length > 0,
        ["InfoOpacity"] = opacity, ["InfoPointerInside"] = pointerInside,
        ["InfoAnimationActive"] = infoClock.IsActive, ["InfoAnimationCadence"] = infoClock.Snapshot().ToJson(),
        ["FirstFrameMs"] = firstFrameMs,
        ["PrepareElapsedMs"] = prepareElapsedMs,
        ["Phases"] = PhaseDiagnostics(),
        ["TextRasterizer"] = NativeDirectWriteTextRasterizer.Diagnostics(),
        ["FrameCount"] = FrameCount, ["EntryDurationMs"] = 250, ["ExitDurationMs"] = 167, ["OffsetDip"] = 36,
        ["GapDip"] = 12, ["Acrylic"] = AcrylicEnabled, ["GrainOpacity"] = GrainOpacity,
        ["OriginalUnhintedGoogleSans"] = renderer.FontsLoaded, ["ContainsWinUI"] = false,
        ["Ticks"] = model is null ? new JsonArray() : new JsonArray(NativeDayLayout.Ticks(model).Select(t => (JsonNode)new JsonObject { ["Position"] = t.Position, ["Label"] = t.Label }).ToArray())
    };
    public override void Dispose()
    {
        if (disposed) return;
        Hide(false); disposed = true; infoClock.Dispose(); base.Dispose(); renderer.Dispose(); Changed = null; RefreshRequested = null;
    }
}
