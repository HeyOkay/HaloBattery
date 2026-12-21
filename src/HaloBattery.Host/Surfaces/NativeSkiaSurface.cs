using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Shell;
using HaloBattery.Core.Presentation;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>One reusable, software rasterized, per-pixel-alpha shell HWND.</summary>
internal abstract class NativeSkiaSurface : IDisposable
{
    private static readonly NativeSurfaceInterop.WndProc procedure=WindowProcedure;
    private static readonly Dictionary<nint,NativeSkiaSurface> windows=[];
    private static readonly Queue<JsonObject> recentTransitions=[];
    private static long nextPresentationOrder;
    private static readonly HashSet<string> registered=[];
    internal static int LiveWindowCount=>windows.Count;
    private static NativeBackdropBackend configuredBackdrop=NativeBackdropBackend.CanonicalTintSwca;
    private static bool configuredFrameHint=NativeBackdropMaterial.DefaultNativeFrameHint,configuredCustomShadow=true;
    internal static void ConfigureBackdrop(NativeBackdropBackend backend,bool nativeFrameHint,bool customShadow=true)
    {configuredBackdrop=backend;configuredFrameHint=nativeFrameHint;configuredCustomShadow=customShadow;}
    internal static JsonObject BackdropConfigurationDiagnostics()=>new(){["Backend"]=configuredBackdrop.ToString(),["NativeFrameHint"]=configuredFrameHint,["CustomShadow"]=configuredCustomShadow,["AppliesOnNewShow"]=true};
    private readonly Action<Action> post;
    private SKSurface? raster,supersampled; private nint memoryDc,bitmap,oldBitmap;private int supersampling=4;
    private int width,height,x,y; private bool entering,animating,fadeOnly,disposed,preparing,presenting,mapped,rasterDirty=true;
    private long presentationOrder,geometryCommits,lastGeometryQpc,zeroPreparedQpc,mappedQpc,lastSubmitQpc,entryTerminalQpc,exitTerminalQpc,retiredQpc;
    private double submittedProgress;private NativeSurfaceInterop.RECT? presentationRect;
    private NativeSurfaceLayerPosition[] lastLayers=[];
    private string? retirementGeometryError;
    private readonly NativeSurfaceTimeline timeline=new();private long rasterReadyTicks;
    private byte opacity=255; private readonly SKPaint paint=new(){IsAntialias=true};
    private NativeSurfaceFrame frame=new(1,0);private double exitStartOpacity=1,exitStartTranslation;
    private NativeAnimationClock? animationClock;private NativeAnimationCadence? entryCadence,exitCadence;
    private NativeAnimationRefresh refresh;private double clockSetupMs;
    private NativeSurfaceShadowLayer? shadowLayer;private double shadowPrepareMs;
    private NativeSurfaceBackdropLayer? backdropLayer;
    private NativeBackdropBackend showBackdrop;private bool showFrameHint=NativeBackdropMaterial.DefaultNativeFrameHint,showCustomShadow=true;
    private AdvancedColorState color=AdvancedColorState.Unknown("Pending");private AdvancedColorRefresh? colorRefresh;
    private SKImage? noiseTile;private bool noiseAttempted;internal string NoiseSource {get;private set;}="NotLoaded";
    private TrayTaskbarEdge motionEdge=TrayTaskbarEdge.Bottom;private NativeSurfaceInterop.RECT? workArea,lastViewport;private bool animationsEnabled;
    private NativeSurfaceRegionMask? regionMask;private float regionScale,regionCorner;
    private bool forwardingBackdropPointer,liveReuse,awaitingPendingPresentation;
    internal nint Handle {get;private set;} public bool IsVisible {get;private set;}
    internal bool IsClosing=>IsVisible&&!entering;
    internal bool FromWidget { get; set; }
    internal bool Light {get;private set;} internal float Scale {get;private set;}=1;
    internal bool AcrylicEnabled {get;private set;} internal long FirstFrameTicks {get;private set;}
    internal long LastShowTicks {get;private set;} internal long FrameCount {get;private set;}
    private double windowEnsureMs,classRegistrationMs,windowCreateMs,dpiResolveMs,bufferSetupMs,acrylicMs,showWindowMs,rasterDrawMs,noiseMs,noiseDecodeMs,noiseRasterMs,contentDrawMs,shapingMs,downsampleMs,updateLayeredWindowMs;
    internal JsonObject PhaseDiagnostics()=>new()
    {
        ["WindowEnsureMs"]=windowEnsureMs,["DpiResolveMs"]=dpiResolveMs,["BufferSetupMs"]=bufferSetupMs,["AcrylicMs"]=acrylicMs,["ShowWindowMs"]=showWindowMs,
        ["ClassRegistrationMs"]=classRegistrationMs,["WindowCreateMs"]=windowCreateMs,["NoiseDecodeMs"]=noiseDecodeMs,["NoiseRasterMs"]=noiseRasterMs,
        ["RasterDrawMs"]=rasterDrawMs,["NoiseMs"]=noiseMs,["ContentDrawMs"]=contentDrawMs,["ShapingMs"]=shapingMs,["DownsampleMs"]=downsampleMs,["UpdateLayeredWindowMs"]=updateLayeredWindowMs,
        ["ClockSetupMs"]=clockSetupMs,["ShadowPrepareMs"]=shadowPrepareMs,["AnimationClock"]=AnimationDiagnostics(),
    };
    internal JsonObject AnimationDiagnostics()=>new()
    {
        ["Backend"]="CreateWaitableTimerExW HIGH_RESOLUTION + native threadpool wait",["DetectedRefreshHz"]=refresh.DetectedHz,["UsedRefreshHz"]=refresh.UsedHz,["RefreshSource"]=refresh.Source,
        ["Active"]=animationClock?.IsActive==true,["PendingDispatcherFrames"]=animationClock?.PendingFrames??0,
        ["RequestQpc"]=timeline.RequestTicks,["RasterReadyQpc"]=rasterReadyTicks,["AnimationStartQpc"]=timeline.AnimationTicks,["FirstFrameQpc"]=FirstFrameTicks,
        ["Entry"]=(entering&&animating?animationClock?.Snapshot():entryCadence)?.ToJson(),["Exit"]=(!entering&&animating?animationClock?.Snapshot():exitCadence)?.ToJson(),
        ["GroupCommit"]=TransitionDiagnostics(),["RecentTerminals"]=RecentTransitionsDiagnostics(),
    };
    internal int AnimationDurationMs=>entering?OpenDurationMs:CloseDurationMs;internal float EntryTranslationDip=>fadeOnly?0:(float)NativeSurfaceMotion.EntryDip;
    internal double GrainOpacity=>HasGrain?color.NoiseOpacity(.02,Light):0;
    internal int RasterSupersampling=>supersampling;
    public event Action? Hidden; internal event Action? FramePresented;
    protected NativeSkiaSurface(Action<Action> post){this.post=post;}
    protected virtual float CornerRadiusDip=>8;
    protected virtual float BorderWidthDip=>1;
    protected virtual bool HasGrain=>true;
    protected virtual bool HasNativeShadow=>false;
    protected virtual bool HasDropShadow=>showCustomShadow;
    protected virtual bool HasSystemAcrylic=>true;
    protected virtual int OpenDurationMs=>NativeSurfaceMotion.EntryMs;
    protected virtual int CloseDurationMs=>NativeSurfaceMotion.ExitMs;
    protected virtual string MaterialKind=>"Separate constant-alpha DWM backdrop; transparent CPU content; material/corners unverified until composited capture";
    protected virtual SKColor SurfaceFill=>SKColors.Transparent;
    protected virtual NativeSurfaceFrame EvaluateMotion(bool entering,bool fadeOnly,double progress,double startOpacity,double startTranslation)=>NativeSurfaceMotion.Evaluate(entering,fadeOnly,progress,startOpacity,startTranslation);
    internal void SetMotionDirection(TrayTaskbarEdge edge)=>motionEdge=edge;
    internal void SetWorkArea(NativeSurfaceInterop.RECT work){workArea=work;lastViewport=null;}
    internal nint ShadowHandle=>shadowLayer?.Handle??0;
    internal nint BackdropHandle=>backdropLayer?.Handle??0;
    internal nint[] WindowsBottomToTop=>NativeBackdropMaterial.WindowsBottomToTop(ShadowHandle,BackdropHandle,Handle);
    internal bool OwnsWindow(nint hwnd)=>hwnd!=0&&(hwnd==Handle||hwnd==ShadowHandle||hwnd==BackdropHandle);
    internal static JsonArray RecentTransitionsDiagnostics()=>new(recentTransitions.Select(value=>(JsonNode)value.DeepClone()).ToArray());
    private JsonObject TransitionDiagnostics()
    {
        static JsonObject Layer(NativeSurfaceLayerPosition layer,bool observe)=>new(){["Hwnd"]=layer.Window.ToInt64(),["X"]=layer.Bounds.Left,["Y"]=layer.Bounds.Top,["Width"]=layer.Bounds.Width,["Height"]=layer.Bounds.Height,["ObservedRect"]=observe?Rectangle(NativeSurfaceInterop.Bounds(layer.Window)):null,["ObservedAboveHwnd"]=observe?(long?)NativeSurfaceInterop.GetWindow(layer.Window,3).ToInt64():null};
        static JsonObject Rectangle(NativeSurfaceInterop.RECT r)=>new(){["X"]=r.Left,["Y"]=r.Top,["Width"]=r.Width,["Height"]=r.Height};
        return new(){["Kind"]=GetType().Name,["LiveReuse"]=liveReuse,["AwaitingPendingPresentation"]=awaitingPendingPresentation,["PresentationOrder"]=presentationOrder,["GeometryBackend"]="Begin/Defer/EndDeferWindowPos; same-parent top-level HWNDs; NOACTIVATE",["GeometryCommits"]=geometryCommits,["GeometryQpc"]=lastGeometryQpc,["ZeroPreparedQpc"]=zeroPreparedQpc,["MappedQpc"]=mappedQpc,["SubmissionQpc"]=lastSubmitQpc,["Progress"]=submittedProgress,["Alpha255"]=opacity,["TranslationDip"]=frame.TranslationDip,["EntryTerminalQpc"]=entryTerminalQpc,["ExitTerminalQpc"]=exitTerminalQpc,["RetiredQpc"]=retiredQpc,["RetirementGeometryError"]=retirementGeometryError,["OwnedRasterEvidence"]=raster is null?null:NativeSurfaceRasterEvidence.Capture(raster).ToJson(),["Mapped"]=mapped,["AlphaAtomic"]=false,["DwmPresentationAtomic"]=false,["LayersBottomToTop"]=new JsonArray(lastLayers.Select(layer=>(JsonNode)Layer(layer,Handle!=0)).ToArray())};
    }
    private void RetainTerminal()
    {
        var receipt=TransitionDiagnostics();receipt["Direction"]=entering?"Entry":"Exit";
        if(recentTransitions.Count==24)recentTransitions.Dequeue();recentTransitions.Enqueue(receipt);
    }
    private NativeSurfaceLayerPosition[] LayerPositions()
    {
        if(presentationRect is not {} rect)return [];
        List<NativeSurfaceLayerPosition> layers=[];
        if(ShadowHandle!=0)layers.Add(new(ShadowHandle,shadowLayer!.BoundsAt(rect)));
        if(BackdropHandle!=0)layers.Add(new(BackdropHandle,rect));
        if(Handle!=0)layers.Add(new(Handle,rect));return layers.ToArray();
    }
    internal static void RestackLiveSurfaces()=>CommitLiveGeometry();
    private static void CommitLiveGeometry()
    {
        var surfaces=windows.Values.Where(surface=>surface.IsVisible&&surface.presentationRect.HasValue).OrderBy(surface=>surface.presentationOrder).ToArray();
        var layers=surfaces.SelectMany(surface=>surface.LayerPositions()).ToArray();if(layers.Length==0)return;
        var top=layers[^1].Bounds;
        // The DWM shadow extends beyond the clipped client area. Keep the
        // complete group behind the taskbar through the last exit frame.
        nint after = NativeSurfaceInterop.TaskbarInsertAfterAt(top.Left+top.Width/2,top.Top+top.Height/2);
        NativeSurfaceWindowBatch.Commit(NativeSurfaceWindowBatch.Plan(layers, after));
        long committed=Stopwatch.GetTimestamp();foreach(var surface in surfaces){surface.lastLayers=surface.LayerPositions();surface.lastGeometryQpc=committed;surface.geometryCommits++;}
    }
    internal bool ContainsVisualPoint(int screenX,int screenY)
    {
        if(!IsVisible||Handle==0||workArea is {} work&&!work.Contains(screenX,screenY))return false;
        var rect=NativeSurfaceInterop.Bounds(Handle);
        return rect.Contains(screenX,screenY)&&(regionMask is null||regionMask.Contains(screenX-rect.Left,screenY-rect.Top));
    }
    internal JsonObject SurfaceVisualDiagnostics()
    {
        var rect=Handle==0?new NativeSurfaceInterop.RECT(x,y,x+width,y+height):NativeSurfaceInterop.Bounds(Handle);
        static JsonObject Rectangle(NativeSurfaceInterop.RECT r)=>new(){["X"]=r.Left,["Y"]=r.Top,["Width"]=r.Width,["Height"]=r.Height};
        var full=ShadowHandle!=0?NativeSurfaceInterop.Bounds(ShadowHandle):rect;
        return new(){["VisualRect"]=Rectangle(rect),["FullRect"]=Rectangle(full),["CornerRadiusDip"]=CornerRadiusDip,["BorderDip"]=BorderWidthDip,["BorderPhysical"]=BorderWidthDip*Scale,
            ["Visible"]=IsVisible,["ContentRasterBytes"]=raster is null?0:(long)width*height*4,["SupersampledContentBytes"]=supersampled is null?0:(long)width*height*4*supersampling*supersampling,
            ["RegionMaskBinary"]=true,["RegionMaskApplied"]=regionMask is not null&&lastViewport.HasValue,["RegionMaskSource"]="Nonzero alpha outer boundary of owned CPU rounded silhouette",["RegionMaskBands"]=regionMask?.BandCount??0,["RegionMaskSoftParity"]=false,
            ["Material"]=MaterialKind,["NativeShadow"]=HasDropShadow&&HasSystemAcrylic,["ContentClassNativeShadow"]=HasNativeShadow,["DropShadow"]=HasDropShadow,["ShadowHwnd"]=ShadowHandle.ToInt64(),["ShadowBufferBytes"]=shadowLayer?.BufferBytes??0,["ShadowPaddingDip"]=HasDropShadow?NativeDwmShadowProfile.CapturePaddingDip:0,["ShadowSigmaPhysical"]=null,["ShadowColorAlpha"]=null,["ShadowOffsetDip"]=null,
            ["ShadowProfile"]=NativeDwmShadowProfile.Diagnostics(HasDropShadow&&HasSystemAcrylic,BackdropHandle,ShadowHandle),["ShadowCoordinator"]=shadowLayer?.Diagnostics(),["NativeShadowObservationScope"]="Visual shadow belongs to the DWM backdrop; third HWND is a transparent coordinator. Native visual parameters are not authored.",["PotentialNativeShadowOverlap"]=false,["CpuShadowOverlay"]=false,
            ["BackdropHwnd"]=BackdropHandle.ToInt64(),["Backdrop"]=backdropLayer?.Diagnostics(),["ContentUsesSwca"]=false,["ContentFillAlpha"]=SurfaceFill.Alpha,
            ["OpenDurationMs"]=OpenDurationMs,["CloseDurationMs"]=CloseDurationMs,["MotionEdge"]=motionEdge.ToString(),["AnimationsEnabled"]=animationsEnabled,["WorkArea"]=workArea is {} work?Rectangle(work):null,["Viewport"]=lastViewport is {} clip?Rectangle(clip):null};
    }
    protected abstract void Draw(SKCanvas canvas,SKRect bounds,float scale);
    protected virtual void OnMouseMove(float xDip,float yDip){} protected virtual void OnMouseDown(float xDip,float yDip){}
    protected virtual void OnMouseLeave(){}
    protected virtual void OnMouseWheel(int delta){}
    protected virtual void OnMouseUp(float xDip,float yDip){} protected virtual void OnMouseDoubleClick(float xDip,float yDip)=>OnMouseDown(xDip,yDip); protected virtual void OnKeyDown(uint key){}
    protected virtual void OnCharacter(char value){} protected virtual void OnDismissed(){}
    protected virtual void OnTimer(nuint id){} protected virtual void OnDpiChanged(){} protected virtual void OnThemeChanged(bool light){}
    protected virtual bool IsInputTransparent=>false;
    protected virtual int CursorAt(float xDip,float yDip)=>NativeSurfaceCursor.Arrow;
    protected virtual IEnumerable<(string Name,float X,float Y)> CursorProbePoints()=>[("body",width/Scale/2,height/Scale/2)];
    private (float X,float Y)? cursorProbePoint;
    internal JsonObject ProbeCursors()
    {
        var points=new JsonArray();var rect=NativeSurfaceInterop.Bounds(Handle);
        foreach(var point in CursorProbePoints())
        {
            cursorProbePoint=(point.X,point.Y);
            try{var result=NativeSurfaceCursor.Probe(Handle,rect.Left+(int)(point.X*Scale),rect.Top+(int)(point.Y*Scale),CursorAt(point.X,point.Y));result["Point"]=point.Name;points.Add((JsonNode)result);}
            finally{cursorProbePoint=null;}
        }
        return new(){["Content"]=points,["InputTransparent"]=IsInputTransparent,["Backdrop"]=backdropLayer?.ProbeCursor(),["Coordinator"]=shadowLayer?.ProbeCursor()};
    }
    protected virtual Action? TakePendingExitContinuation(double progress,byte alpha)=>null;
    internal void ShowAt(int x,int y,int widthPx,int heightPx,bool light,bool fadeOnly=false)
    {
        ObjectDisposedException.ThrowIf(disposed,this);awaitingPendingPresentation=false;bool wasVisible=IsVisible;liveReuse=wasVisible;LastShowTicks=timeline.BeginRequest();StopAnimationClock();entryCadence=exitCadence=null;showWindowMs=0;
        zeroPreparedQpc=mappedQpc=lastSubmitQpc=entryTerminalQpc=exitTerminalQpc=retiredQpc=0;retirementGeometryError=null;presentationOrder=++nextPresentationOrder;
        showBackdrop=configuredBackdrop;showFrameHint=configuredFrameHint;showCustomShadow=configuredCustomShadow;
        if(!HasDropShadow){shadowLayer?.Dispose();shadowLayer=null;}
        preparing=true;
        try
        {
            long phase=Stopwatch.GetTimestamp();EnsureWindow();windowEnsureMs=Stopwatch.GetElapsedTime(phase).TotalMilliseconds;phase=Stopwatch.GetTimestamp();
            this.x=x;this.y=y;Scale=NativeSurfaceInterop.DpiAt(x,y)/96f;Light=light;this.fadeOnly=fadeOnly;
            dpiResolveMs=Stopwatch.GetElapsedTime(phase).TotalMilliseconds;phase=Stopwatch.GetTimestamp();
            EnsureBuffer(Math.Clamp(widthPx,1,8192),Math.Clamp(heightPx,1,8192));
            bufferSetupMs=Stopwatch.GetElapsedTime(phase).TotalMilliseconds;phase=Stopwatch.GetTimestamp();
            ApplyMaterial();FirstFrameTicks=0;animationsEnabled=NativeSurfaceInterop.AnimationsEnabled();
            acrylicMs=Stopwatch.GetElapsedTime(phase).TotalMilliseconds;rasterDrawMs=noiseMs=contentDrawMs=shapingMs=downsampleMs=updateLayeredWindowMs=0;
            entering=true;animating=false;opacity=0;rasterDirty=true;
            // Preparing a new CPU buffer never changes the last submitted live
            // HWND image. Do not map or advance the entry curve until it is ready.
            if (FromWidget) NativeSurfaceInterop.PrepareWidgetPopup(new(x, y, x + width, y + height));
            PrepareRaster();rasterReadyTicks=Stopwatch.GetTimestamp();
            phase=Stopwatch.GetTimestamp();if(animationsEnabled)BeginAnimationClock();clockSetupMs=Stopwatch.GetElapsedTime(phase).TotalMilliseconds;
            IsVisible=true;animating=animationsEnabled;preparing=false;
            // Commit all three zero-alpha images while a cold group is still
            // hidden. Reveal is one HDWP transaction after all submissions.
            PaintFrame(initialFrame:true);
            if(!animationsEnabled)PaintFrame();
        }
        catch
        {
            // A failed cold prepare must not leave an unshown HWND/buffer pool.
            // A live reuse keeps its last submitted image until normal dismissal.
            if(!wasVisible)
            {
                StopAnimationClock();animating=false;IsVisible=false;mapped=false;presentationRect=null;
                shadowLayer?.Dispose();shadowLayer=null;
                backdropLayer?.Dispose();backdropLayer=null;
                if(Handle!=0){windows.Remove(Handle);NativeSurfaceInterop.DestroyWindow(Handle);Handle=0;}
                ReleaseBuffer();noiseTile?.Dispose();noiseTile=null;noiseAttempted=false;
                if(!windows.Values.Any(window=>window.IsVisible))NativeSurfaceText.ClearCache();
            }
            throw;
        }
        finally{preparing=false;}
        if(animating)animationClock?.ScheduleNext();
        colorRefresh??=new AdvancedColorRefresh(()=>AdvancedColorMonitor.ReadWindow(Handle),post,state=>{if(!disposed){color=state;Invalidate();}});colorRefresh.Request();
    }
    internal void Hide(bool animated=true)
    {
        if(disposed||!IsVisible)return;
        // A known pending successor is the only reason to retain a zero group.
        // Cancellation retires it immediately; do not animate another167ms.
        if(awaitingPendingPresentation){awaitingPendingPresentation=false;CompleteHide();return;}
        animated&=NativeSurfaceInterop.AnimationsEnabled();if(animated&&animating&&!entering)return;
        if(animated){StopAnimationClock();exitStartOpacity=frame.Opacity;exitStartTranslation=frame.TranslationDip;entering=false;animating=true;BeginAnimationClock();timeline.StartAnimation();animationClock?.SetDeadlineAt(timeline.AnimationTicks,AnimationDurationMs);animationClock?.ScheduleNext();}
        else
        {
            StopAnimationClock();exitStartOpacity=frame.Opacity;exitStartTranslation=frame.TranslationDip;
            entering=false;animating=true;PaintFrame(terminalFrame:true);
        }
    }
    private void CompleteHide()
    {
        awaitingPendingPresentation=false;StopAnimationClock();animating=false;
        bool retained = FromWidget && opacity == 0 && WidgetInputLease.Retain(Handle, post);
        var retiring = retained ? lastLayers.Where(layer => layer.Window != Handle).ToArray() : lastLayers;
        try{if(retiring.Length>0)NativeSurfaceWindowBatch.Commit(NativeSurfaceWindowBatch.Plan(retiring,0,NativeSurfaceWindowBatch.NoMoveOrSize|4|NativeSurfaceWindowBatch.Hide));}
        catch(Win32Exception error)
        {
            // A failed HDWP must not leak the already-zero group. Destroy it
            // normally and preserve the error; never claim a successful batch.
            retirementGeometryError=error.Message;Trace.WriteLine("Native surface retirement batch: "+error);
        }
        mapped=false;IsVisible=false;
        backdropLayer?.Dispose();backdropLayer=null;shadowLayer?.Dispose();shadowLayer=null;OnDismissed();
        colorRefresh?.Dispose();colorRefresh=null;shadowLayer?.Dispose();shadowLayer=null;windows.Remove(Handle);
        if (!retained) NativeSurfaceInterop.DestroyWindow(Handle);
        Handle=0;ReleaseBuffer();presentationRect=null;
        noiseTile?.Dispose();noiseTile=null;noiseAttempted=false;lastViewport=null;
        retiredQpc=Stopwatch.GetTimestamp();RetainTerminal();
        if(!windows.Values.Any(window=>window.IsVisible))NativeSurfaceText.ClearCache();Hidden?.Invoke();
    }
    protected void Invalidate(){rasterDirty=true;if(IsVisible&&!disposed&&!preparing)PaintFrame();}
    private void BeginAnimationClock()
    {
        refresh=NativeAnimationClock.RefreshRateAt(x,y);
        animationClock??=new(post,()=>{if(!disposed&&IsVisible&&animating)PaintFrame();});animationClock.Begin(refresh.UsedHz);
    }
    private void StopAnimationClock()
    {
        if(animationClock is not {IsActive:true} clock)return;
        if(entering)entryCadence=clock.Snapshot();else exitCadence=clock.Snapshot();clock.Stop();
    }
    internal void ApplyTheme(bool light)
    {
        Light=light;if(Handle!=0)ApplyMaterial();
        OnThemeChanged(light);colorRefresh?.Request();Invalidate();
    }
    protected void RepositionAt(int x,int y,int widthPx,int heightPx,bool light)
    {
        if(!IsVisible){ShowAt(x,y,widthPx,heightPx,light);return;}
        this.x=x;this.y=y;Scale=NativeSurfaceInterop.DpiAt(x,y)/96f;
        if(Light!=light){Light=light;ApplyMaterial();}
        EnsureBuffer(Math.Clamp(widthPx,1,8192),Math.Clamp(heightPx,1,8192));Invalidate();
    }
    protected void FocusForInput(){if(Handle!=0)NativeSurfaceInterop.SetFocus(Handle);}
    protected void StartTimer(nuint id,uint milliseconds){if(Handle!=0)NativeSurfaceInterop.SetTimer(Handle,id,milliseconds,0);}
    protected void StopTimer(nuint id){if(Handle!=0)NativeSurfaceInterop.KillTimer(Handle,id);}
    private void EnsureWindow()
    {
        classRegistrationMs=windowCreateMs=0;
        if(Handle!=0)return;
        string className=HasNativeShadow?"HaloBattery.SoftwareSkiaSurface":"HaloBattery.SoftwareSkiaSurface.NoShadow";
        long start=Stopwatch.GetTimestamp();RegisterWindowClass(className,HasNativeShadow);classRegistrationMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start=Stopwatch.GetTimestamp();
        Handle=NativeSurfaceInterop.CreateWindowExW(0x80000|0x80|0x8|(IsInputTransparent?0x20u:0),className,"HaloBattery tray surface",0x80000000,0,0,1,1,0,0,NativeSurfaceInterop.GetModuleHandleW(null),0);
        windowCreateMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(Handle==0)throw new Win32Exception(Marshal.GetLastWin32Error());windows.Add(Handle,this);
    }
    private static void RegisterWindowClass(string name,bool nativeShadow)
    {
        if(registered.Contains(name))return;
        var cls=NativeSurfaceCursor.WindowClass(name,procedure,nativeShadow?0x20008u:8u);
        if(NativeSurfaceInterop.RegisterClassW(ref cls)==0)throw new Win32Exception(Marshal.GetLastWin32Error());registered.Add(name);
    }
    internal static void PreRegisterWindowClasses()
    {
        RegisterWindowClass("HaloBattery.SoftwareSkiaSurface.NoShadow",false);
        NativeSurfaceShadowLayer.PreRegisterWindowClass();
        NativeSurfaceBackdropLayer.PreRegisterWindowClass();
    }
    private void ApplyMaterial()
    {
        // The per-pixel content HWND must never own SWCA. DWM ignored its AA
        // alpha/region and filled square corners in the measured old backend.
        NativeSurfaceInterop.DisableAcrylic(Handle);
        NativeSurfaceInterop.ConfigureChrome(Handle,Light,false);
        if(HasSystemAcrylic)
        {backdropLayer??=new(Handle,ContainsVisualPoint,OnBackdropMessage);backdropLayer.Prepare(Light,showBackdrop,showFrameHint);AcrylicEnabled=backdropLayer.MaterialApiSucceeded;}
        else{backdropLayer?.Dispose();backdropLayer=null;AcrylicEnabled=false;}
    }
    private void EnsureBuffer(int w,int h)
    {
        if(w==width&&h==height&&raster is not null)return;ReleaseBuffer();width=w;height=h;
        memoryDc=NativeSurfaceInterop.CreateCompatibleDC(0);var info=new NativeSurfaceInterop.BITMAPINFO{Size=40,Width=w,Height=-h,Planes=1,BitCount=32};
        bitmap=NativeSurfaceInterop.CreateDIBSection(memoryDc,ref info,0,out var bits,0,0);
        if(bitmap==0||memoryDc==0)throw new Win32Exception(Marshal.GetLastWin32Error());oldBitmap=NativeSurfaceInterop.SelectObject(memoryDc,bitmap);
        raster=SKSurface.Create(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Premul),bits,w*4)??throw new InvalidOperationException("Cannot create software Skia surface.");
        // Bound both dimensions and allocation even on malformed/oversized
        // geometry; ordinary menu/day sizes always use the accepted 4x raster.
        supersampling=Math.Clamp(Math.Min(8192/Math.Max(w,h),(int)Math.Sqrt(16_777_216d/w/h)),1,4);
        supersampled=SKSurface.Create(new SKImageInfo(w*supersampling,h*supersampling,SKColorType.Bgra8888,SKAlphaType.Premul))??throw new InvalidOperationException("Cannot create supersampled software surface.");
    }
    private void ReleaseBuffer(){regionMask=null;lastViewport=null;supersampled?.Dispose();supersampled=null;raster?.Dispose();raster=null;if(memoryDc!=0&&oldBitmap!=0)NativeSurfaceInterop.SelectObject(memoryDc,oldBitmap);if(bitmap!=0)NativeSurfaceInterop.DeleteObject(bitmap);if(memoryDc!=0)NativeSurfaceInterop.DeleteDC(memoryDc);memoryDc=bitmap=oldBitmap=0;}
    private void EnsureNoise()
    {
        if(noiseAttempted)return;noiseAttempted=true;
        string path=Path.Combine(AppContext.BaseDirectory,"Microsoft.UI.Xaml","Assets","NoiseAsset_256x256_PNG.png");
        noiseTile=NativeSurfaceNoiseAsset.Load(path,out string status);NoiseSource=status;
    }
    private void PrepareRaster()
    {
        if(raster is null||supersampled is null||!rasterDirty)return;
        bool firstFrame=FirstFrameTicks==0;
        long rasterStart=Stopwatch.GetTimestamp();
        if(HasDropShadow)
        {
            long shadowStart=Stopwatch.GetTimestamp();shadowLayer??=new();shadowLayer.Prepare(width,height,Scale,Light);
            if(firstFrame)shadowPrepareMs=Stopwatch.GetElapsedTime(shadowStart).TotalMilliseconds;
        }
        var canvas=supersampled.Canvas;canvas.Clear(SKColors.Transparent);canvas.Save();canvas.Scale(Scale*supersampling);
        var bounds=new SKRect(0,0,width/Scale,height/Scale);using var clip=new SKRoundRect(bounds,CornerRadiusDip,CornerRadiusDip);canvas.ClipRoundRect(clip,SKClipOperation.Intersect,true);
        paint.Style=SKPaintStyle.Fill;paint.Color=SurfaceFill;canvas.DrawRect(bounds,paint);
        long noiseStart=Stopwatch.GetTimestamp();if(HasGrain)EnsureNoise();double decodeElapsed=Stopwatch.GetElapsedTime(noiseStart).TotalMilliseconds;
        long noiseRasterStart=Stopwatch.GetTimestamp();paint.IsAntialias=false;paint.ColorF=new SKColorF(1,1,1,(float)GrainOpacity);
        // Keep the accepted opaque SDK bytes and float paint opacity separate.
        // Final BGRA8 presentation still quantizes the composed result; it is
        // not equivalent to a floating-point HDR compositor target.
        if(HasGrain&&noiseTile is not null)for(int yy=0;yy<height;yy+=256)for(int xx=0;xx<width;xx+=256)
            canvas.DrawImage(noiseTile!,new SKRect(xx/Scale,yy/Scale,(xx+256)/Scale,(yy+256)/Scale),new SKSamplingOptions(SKFilterMode.Nearest),paint);
        double noiseRasterElapsed=Stopwatch.GetElapsedTime(noiseRasterStart).TotalMilliseconds,noiseElapsed=Stopwatch.GetElapsedTime(noiseStart).TotalMilliseconds;long contentStart=Stopwatch.GetTimestamp();double shapeStart=NativeSurfaceText.TotalShapeMilliseconds;
        paint.IsAntialias=true;using(NativeSurfaceText.BeginPhysicalPass(supersampling))Draw(canvas,bounds,Scale);double contentElapsed=Stopwatch.GetElapsedTime(contentStart).TotalMilliseconds,shapeElapsed=NativeSurfaceText.TotalShapeMilliseconds-shapeStart;
        float inset=BorderWidthDip/2;paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=BorderWidthDip;paint.Color=NativeMenuVisualContract.Contour;canvas.DrawRoundRect(new SKRect(inset,inset,bounds.Right-inset,bounds.Bottom-inset),CornerRadiusDip-inset,CornerRadiusDip-inset,paint);paint.Style=SKPaintStyle.Fill;canvas.Restore();canvas.Flush();
        long downsampleStart=Stopwatch.GetTimestamp();
        NativeSurfaceRaster.DownsampleBox(supersampled,raster,supersampling);
        if(regionMask is null||regionScale!=Scale||regionCorner!=CornerRadiusDip)
        {regionMask=NativeSurfaceRegionMask.FromOuterAlpha(raster);regionScale=Scale;regionCorner=CornerRadiusDip;lastViewport=null;}
        if(firstFrame){rasterDrawMs=Stopwatch.GetElapsedTime(rasterStart).TotalMilliseconds;noiseMs=noiseElapsed;noiseDecodeMs=decodeElapsed;noiseRasterMs=noiseRasterElapsed;contentDrawMs=contentElapsed;shapingMs=shapeElapsed;downsampleMs=Stopwatch.GetElapsedTime(downsampleStart).TotalMilliseconds;}
        rasterDirty=false;
    }
    private void PaintFrame(bool initialFrame=false,bool terminalFrame=false)
    {
        if(preparing||presenting||raster is null||supersampled is null)return;presenting=true;
        Action? resumeAfterFrame=null;
        try
        {
            bool firstFrame=FirstFrameTicks==0;PrepareRaster();
            double progress=initialFrame?0:terminalFrame?1:animating?timeline.Progress(AnimationDurationMs):1;
            frame=initialFrame?EvaluateMotion(true,fadeOnly,0,1,0):animating?EvaluateMotion(entering,fadeOnly,progress,exitStartOpacity,exitStartTranslation):new(1,0);
            opacity=NativeSurfaceMotion.Alpha255(frame.Opacity);submittedProgress=progress;
            var motion=NativeSurfaceViewport.Motion(motionEdge,frame.TranslationDip,Scale);var dest=new NativeSurfaceInterop.POINT(x+motion.X,y+motion.Y);
            presentationRect=new(dest.X,dest.Y,dest.X+width,dest.Y+height);
            // Every live group is positioned in one USER transaction. Ordering
            // by presentation, not by whichever exit timer happened to fire,
            // keeps outgoing groups below newer incoming groups.
            CommitLiveGeometry();ApplyViewport(presentationRect.Value);
            long layeredStart=Stopwatch.GetTimestamp();
            shadowLayer?.Present(dest.X,dest.Y,opacity,workArea);
            backdropLayer?.Present(dest.X,dest.Y,width,height,opacity);
            var size=new NativeSurfaceInterop.SIZE(width,height);var origin=new NativeSurfaceInterop.POINT();var blend=new NativeSurfaceInterop.BLEND{Alpha=opacity,Format=1};
            if(!NativeSurfaceInterop.UpdateLayeredWindowPixels(Handle,0,0,ref size,memoryDc,ref origin,0,ref blend,2))throw new Win32Exception(Marshal.GetLastWin32Error());
            if(firstFrame)updateLayeredWindowMs=Stopwatch.GetElapsedTime(layeredStart).TotalMilliseconds;
            if(initialFrame)zeroPreparedQpc=Stopwatch.GetTimestamp();
            if(!mapped)
            {
                long mapStart=Stopwatch.GetTimestamp();
                NativeSurfaceWindowBatch.Commit(NativeSurfaceWindowBatch.Plan(lastLayers,0,NativeSurfaceWindowBatch.NoMoveOrSize|4|NativeSurfaceWindowBatch.Show));
                mapped=true;backdropLayer?.MarkVisible();mappedQpc=Stopwatch.GetTimestamp();showWindowMs=Stopwatch.GetElapsedTime(mapStart).TotalMilliseconds;
            }
            long submittedAt=Stopwatch.GetTimestamp();lastSubmitQpc=submittedAt;
            bool terminal=!initialFrame&&progress>=1&&(animating||entering&&entryTerminalQpc==0);
            if(animating)animationClock?.RecordSubmission(submittedAt,opacity,(int)Math.Round(frame.TranslationDip*Scale),progress,terminal);
            if(initialFrame){timeline.StartAnimationAt(submittedAt);animationClock?.SetDeadlineAt(submittedAt,AnimationDurationMs);}
            FrameCount++;if(FirstFrameTicks==0)FirstFrameTicks=submittedAt;
            if(terminal)
            {
                if(entering)entryTerminalQpc=submittedAt;else exitTerminalQpc=submittedAt;
                StopAnimationClock();animating=false;
                if(entering)RetainTerminal();
                else
                {
                    resumeAfterFrame=TakePendingExitContinuation(progress,opacity);
                    if(resumeAfterFrame is not null){awaitingPendingPresentation=true;RetainTerminal();}
                    else CompleteHide();
                }
            }
            FramePresented?.Invoke();
        }
        finally
        {
            presenting=false;
            // Dispatch only after the terminal submission has completely left
            // the painting critical section, even for an inline test dispatcher.
            if(resumeAfterFrame is not null)post(resumeAfterFrame);
        }
    }
    private void ApplyViewport(NativeSurfaceInterop.RECT window)
    {
        var clip=workArea is {} work?NativeSurfaceViewport.Clip(window,work):new NativeSurfaceInterop.RECT(0,0,width,height);
        if(lastViewport is {} prior&&prior.Left==clip.Left&&prior.Top==clip.Top&&prior.Right==clip.Right&&prior.Bottom==clip.Bottom)return;
        var rectangles=regionMask?.Intersect(clip)??[clip];
        using var region=new NativeRegionOwnership(NativeSurfaceInterop.CreateWindowRegion(rectangles));
        if(region.Handle==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        if(NativeSurfaceInterop.SetWindowRgn(Handle,region.Handle,false)==0)throw new Win32Exception(Marshal.GetLastWin32Error());
        region.TransferToWindow();
        lastViewport=clip; // USER owns the successful region and its lifetime.
    }
    private static nint WindowProcedure(nint hwnd,uint message,nuint wp,nint lp)
    {
        if(!windows.TryGetValue(hwnd,out var self))return NativeSurfaceInterop.DefWindowProcW(hwnd,message,wp,lp);
        try
        {
            float px=(short)(lp.ToInt64()&0xffff)/self.Scale,py=(short)((lp.ToInt64()>>16)&0xffff)/self.Scale;
            switch(message)
            {
                case 0x14:return 1;case 0x0f:NativeSurfaceInterop.ValidateRect(hwnd,0);if(self.IsVisible)self.PaintFrame();return 0;
                case 0x84:if(self.IsInputTransparent||!self.ContainsVisualPoint((short)(lp.ToInt64()&0xffff),(short)((lp.ToInt64()>>16)&0xffff)))return -1;break;
                case 0x20:
                    if(NativeSurfaceCursor.IsClient(lp))
                    {
                        var point=self.cursorProbePoint;
                        if(point is null&&NativeSurfaceInterop.GetCursorPos(out var screen))
                        {var rect=NativeSurfaceInterop.Bounds(hwnd);point=((screen.X-rect.Left)/self.Scale,(screen.Y-rect.Top)/self.Scale);}
                        return NativeSurfaceCursor.HandleClient(point is {} p?self.CursorAt(p.X,p.Y):NativeSurfaceCursor.Arrow);
                    }
                    break;
                case 0x113:self.OnTimer(wp);return 0;
                case 0x200:if(!self.forwardingBackdropPointer){var tracking=new NativeSurfaceInterop.TRACKMOUSEEVENT{Size=(uint)Marshal.SizeOf<NativeSurfaceInterop.TRACKMOUSEEVENT>(),Flags=2,Window=hwnd};NativeSurfaceInterop.TrackMouseEvent(ref tracking);}self.OnMouseMove(px,py);return 0;
                case 0x2a3:
                    // Glyph pixels and transparent gaps can switch the native
                    // recipient within this one surface. Reconcile the pointer
                    // instead of treating that as leaving the combined panel.
                    if(NativeSurfaceInterop.GetCursorPos(out var cursor)&&self.ContainsVisualPoint(cursor.X,cursor.Y))
                    {var bounds=NativeSurfaceInterop.Bounds(hwnd);self.OnMouseMove((cursor.X-bounds.Left)/self.Scale,(cursor.Y-bounds.Top)/self.Scale);}
                    else self.OnMouseLeave();return 0;
                case 0x20a:self.OnMouseWheel((short)((wp>>16)&0xffff));return 0;
                case 0x201:self.OnMouseDown(px,py);return 0;case 0x202:self.OnMouseUp(px,py);return 0;case 0x203:self.OnMouseDoubleClick(px,py);return 0;
                case 0x100:self.OnKeyDown((uint)wp);return 0;case 0x102:self.OnCharacter((char)wp);return 0;
                case 0x10:self.Hide();return 0;
                case 0x2e0:
                    self.Scale=((uint)wp&0xffff)/96f;var suggested=Marshal.PtrToStructure<NativeSurfaceInterop.RECT>(lp);self.x=suggested.Left;self.y=suggested.Top;
                    self.EnsureBuffer(Math.Clamp(suggested.Width,1,8192),Math.Clamp(suggested.Height,1,8192));self.OnDpiChanged();self.Invalidate();self.colorRefresh?.Request();return 0;
                case 0x7e:self.colorRefresh?.Request();return 0;
                case 0x1a:case 0x31a:
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))self.ApplyTheme(key?.GetValue("AppsUseLightTheme") is not int value||value!=0);
                    return 0;
            }
        }
        catch(Exception error){System.Diagnostics.Trace.WriteLine("Native surface callback: "+error);}
        return NativeSurfaceInterop.DefWindowProcW(hwnd,message,wp,lp);
    }
    internal void OnBackdropMessage(uint message,nuint wParam,nint lParam)
    {
        if(disposed||!IsVisible||Handle==0||!NativeBackdropInput.IsPointerMessage(message))return;
        // Direct dispatch of an observed same-thread HWND message, not OS
        // SendInput/SendMessage injection. Focus/keyboard/IME remain content-owned.
        bool prior=forwardingBackdropPointer;forwardingBackdropPointer=true;
        try{WindowProcedure(Handle,message,wParam,lParam);}finally{forwardingBackdropPointer=prior;}
    }
    public virtual void Dispose(){if(disposed)return;if(IsVisible)Hide(false);disposed=true;animationClock?.Dispose();animationClock=null;colorRefresh?.Dispose();colorRefresh=null;shadowLayer?.Dispose();shadowLayer=null;backdropLayer?.Dispose();backdropLayer=null;if(Handle!=0){windows.Remove(Handle);NativeSurfaceInterop.DestroyWindow(Handle);Handle=0;}ReleaseBuffer();noiseTile?.Dispose();noiseTile=null;paint.Dispose();GC.SuppressFinalize(this);}
}
