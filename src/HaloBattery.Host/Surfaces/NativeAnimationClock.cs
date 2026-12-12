using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace HaloBattery.Host.Surfaces;

internal readonly record struct NativeAnimationSample(long Qpc,int Alpha255,int OffsetPixels,double Progress=-1,bool Terminal=false);
internal readonly record struct NativeAnimationRefresh(double DetectedHz,double UsedHz,string Source);
internal readonly record struct NativeAnimationCadence(int SubmitCount,int IntervalCount,double TargetHz,double P50Ms,double P95Ms,double MaxMs,long QpcFrequency,NativeAnimationSample[]? Samples)
{
    internal JsonObject ToJson()=>new(){["SubmitCount"]=SubmitCount,["IntervalCount"]=IntervalCount,["SampleCount"]=Samples?.Length??0,["SamplesTruncated"]=SubmitCount>(Samples?.Length??0),["TargetHz"]=TargetHz,["P50Ms"]=P50Ms,["P95Ms"]=P95Ms,["MaxMs"]=MaxMs,["QpcFrequency"]=QpcFrequency,["Samples"]=new JsonArray((Samples??[]).Select(sample=>(JsonNode)new JsonObject{["Qpc"]=sample.Qpc,["Alpha255"]=sample.Alpha255,["OffsetPixels"]=sample.OffsetPixels,["Progress"]=sample.Progress,["Terminal"]=sample.Terminal}).ToArray()),["Measurement"]="QPC completed CPU submissions; alpha0 start/terminal retained; not DWM presentation FPS"};
}

/// <summary>High-resolution, one-shot animation pacing on the existing UI owner.
/// No owned thread, periodic timer, idle polling, timer-resolution change or GPU.
/// One signaled native wait can enqueue at most one dispatcher callback. The next
/// wait is armed only after that callback has finished drawing.</summary>
internal sealed class NativeAnimationClock : IDisposable
{
    internal interface IOneShot : IDisposable {void Arm(TimeSpan delay);}
    private sealed class Run(long origin,double intervalTicks,double hz)
    {
        internal readonly long Origin=origin;internal readonly double IntervalTicks=intervalTicks,Hz=hz;
        internal long? Deadline;
        internal IOneShot? Timer;internal int Active=1,Pending;
        internal readonly NativeAnimationSample[] Submits=new NativeAnimationSample[128];internal int Count,TotalSubmits;
    }
    private readonly Action<Action> post;private readonly Action frame;
    private readonly Func<long> timestamp;private readonly long frequency;private readonly Func<Action,IOneShot> factory;
    private Run? current;private NativeAnimationCadence last;private bool disposed;
    internal bool IsActive=>current is {} run&&Volatile.Read(ref run.Active)!=0;
    internal int PendingFrames=>current is {} run?Volatile.Read(ref run.Pending):0;
    internal NativeAnimationClock(Action<Action> post,Action frame,Func<Action,IOneShot>? factory=null,Func<long>? timestamp=null,long? frequency=null)
    {
        this.post=post;this.frame=frame;this.factory=factory??(callback=>new HighResolutionOneShot(callback));
        this.timestamp=timestamp??Stopwatch.GetTimestamp;this.frequency=frequency??Stopwatch.Frequency;
        if(this.frequency<=0)throw new ArgumentOutOfRangeException(nameof(frequency));
    }
    internal void Begin(double hz)
    {
        ObjectDisposedException.ThrowIf(disposed,this);Stop();
        if(!double.IsFinite(hz)||hz<=0)throw new ArgumentOutOfRangeException(nameof(hz));
        hz=Math.Clamp(hz,30,360);var run=new Run(timestamp(),frequency/hz,hz);current=run;
        try{run.Timer=factory(()=>Signaled(run));}catch{current=null;Volatile.Write(ref run.Active,0);throw;}
    }
    internal void ScheduleNext()
    {
        var run=current;if(run is null||Volatile.Read(ref run.Active)==0)return;
        long now=timestamp();double elapsed=Math.Max(0,now-run.Origin);
        // Absolute QPC slots prevent render cost from accumulating as drift.
        // Missed slots are dropped rather than replayed in a catch-up burst.
        double due=run.Origin+(Math.Floor(elapsed/run.IntervalTicks)+1)*run.IntervalTicks;
        if(run.Deadline is {} deadline)due=Math.Min(due,deadline);
        try{run.Timer!.Arm(TimeSpan.FromTicks(Math.Max(1,(long)Math.Ceiling((due-now)*TimeSpan.TicksPerSecond/frequency))));}
        catch{Stop();throw;}
    }
    internal void SetDeadlineAt(long animationStartTicks,int durationMs)
    {
        if(durationMs<=0)throw new ArgumentOutOfRangeException(nameof(durationMs));
        var run=current;if(run is null||Volatile.Read(ref run.Active)==0)return;
        // A final deadline survives dropped intermediate refresh slots. The UI
        // still evaluates clamped progress1 if dispatch occurs after this time.
        run.Deadline=checked(animationStartTicks+(long)Math.Ceiling(durationMs*frequency/1000d));
    }
    private bool Current(Run run)=>ReferenceEquals(Volatile.Read(ref current),run)&&Volatile.Read(ref run.Active)!=0;
    private void Signaled(Run run)
    {
        if(!Current(run)||Interlocked.CompareExchange(ref run.Pending,1,0)!=0)return;
        post(()=>
        {
            if(!Current(run))return;Interlocked.Exchange(ref run.Pending,0);
            try{frame();}catch{Stop();throw;}if(Current(run))ScheduleNext();
        });
    }
    internal void RecordSubmission(long ticks,int alpha255=255,int offsetPixels=0,double progress=-1,bool terminal=false)
    {
        var run=current;if(run is null||Volatile.Read(ref run.Active)==0)return;++run.TotalSubmits;
        var sample=new NativeAnimationSample(ticks,alpha255,offsetPixels,progress,terminal);
        if(run.Count<run.Submits.Length)run.Submits[run.Count++]=sample;
        else run.Submits[^1]=sample; // Keep the terminal frame even under excess invalidations.
    }
    internal NativeAnimationCadence Snapshot()
    {
        var run=current;if(run is null)return last;
        var samples=run.Submits.AsSpan(0,run.Count).ToArray();int intervals=Math.Max(0,run.Count-1);if(intervals==0)return new(run.TotalSubmits,0,run.Hz,0,0,0,frequency,samples);
        var values=new double[intervals];for(int i=0;i<intervals;i++)values[i]=Math.Max(0,run.Submits[i+1].Qpc-run.Submits[i].Qpc)*1000d/frequency;
        Array.Sort(values);return new(run.TotalSubmits,intervals,run.Hz,Percentile(values,.5),Percentile(values,.95),values[^1],frequency,samples);
    }
    private static double Percentile(double[] sorted,double percentile)
    {double index=(sorted.Length-1)*percentile;int lower=(int)Math.Floor(index),upper=(int)Math.Ceiling(index);return sorted[lower]+(sorted[upper]-sorted[lower])*(index-lower);}
    internal void Stop()
    {
        var run=current;if(run is null)return;last=Snapshot();current=null;Volatile.Write(ref run.Active,0);
        run.Timer?.Dispose();run.Timer=null;Interlocked.Exchange(ref run.Pending,0);
    }
    public void Dispose(){if(disposed)return;Stop();disposed=true;}

    internal static NativeAnimationRefresh RefreshRateAt(int x,int y)
    {
        var monitor=new MONITORINFOEX{Size=(uint)Marshal.SizeOf<MONITORINFOEX>(),Device=""};
        if(GetMonitorInfoW(NativeSurfaceInterop.MonitorFromPoint(new(x,y),2),ref monitor))
        {
            var mode=new DEVMODE{Size=220};
            if(EnumDisplaySettingsW(monitor.Device,-1,ref mode)&&mode.Frequency>1)return new(mode.Frequency,Math.Clamp(mode.Frequency,30,360),"EnumDisplaySettingsW");
        }
        return new(0,60,"UnknownFallback60Hz");
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct MONITORINFOEX
    {internal uint Size;internal NativeSurfaceInterop.RECT Monitor,Work;internal uint Flags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]internal string Device;}
    // Windows SDK wingdi.h DEVMODEW,220bytes; dmSize68,dmDisplayFrequency184.
    [StructLayout(LayoutKind.Explicit,Size=220)] private struct DEVMODE
    {[FieldOffset(68)]internal ushort Size;[FieldOffset(184)]internal uint Frequency;}
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfoW(nint monitor,ref MONITORINFOEX info);
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool EnumDisplaySettingsW(string device,int mode,ref DEVMODE data);

    private sealed unsafe class HighResolutionOneShot : IOneShot
    {
        private readonly Action callback;private nint timer,wait;private GCHandle root;private int disposed;
        // SDK synchapi.h/threadpoolapiset.h. Relative due time is100ns; period0
        // and tolerableDelay0. Re-register each native wait before its signal.
        // https://learn.microsoft.com/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw
        // https://learn.microsoft.com/windows/win32/api/synchapi/nf-synchapi-setwaitabletimerex
        // https://learn.microsoft.com/windows/win32/api/threadpoolapiset/nf-threadpoolapiset-setthreadpoolwait
        internal HighResolutionOneShot(Action callback)
        {
            this.callback=callback;timer=CreateWaitableTimerExW(0,0,2,0x1f0003);
            if(timer==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                root=GCHandle.Alloc(this);wait=CreateThreadpoolWait(&OnWait,GCHandle.ToIntPtr(root),0);
                if(wait==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            catch{if(root.IsAllocated)root.Free();CloseHandle(timer);timer=0;throw;}
        }
        public void Arm(TimeSpan delay)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);long due=-Math.Max(1,delay.Ticks);
            SetThreadpoolWait(wait,timer,0);
            if(!SetWaitableTimerEx(timer,ref due,0,0,0,0,0))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        [UnmanagedCallersOnly(CallConvs=[typeof(CallConvStdcall)])]
        private static void OnWait(nint instance,nint context,nint wait,uint result)
        {
            try{if(result==0&&GCHandle.FromIntPtr(context).Target is HighResolutionOneShot owner&&Volatile.Read(ref owner.disposed)==0)owner.callback();}
            catch(Exception error){Trace.WriteLine("Native animation clock callback: "+error);}
        }
        public void Dispose()
        {
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            // Disable queueing before draining: callbacks never wait for the UI.
            // https://learn.microsoft.com/windows/win32/api/threadpoolapiset/nf-threadpoolapiset-waitforthreadpoolwaitcallbacks
            SetThreadpoolWait(wait,0,0);CancelWaitableTimer(timer);WaitForThreadpoolWaitCallbacks(wait,true);
            CloseThreadpoolWait(wait);CloseHandle(timer);wait=timer=0;if(root.IsAllocated)root.Free();
        }
        [DllImport("kernel32",ExactSpelling=true,SetLastError=true)] private static extern nint CreateWaitableTimerExW(nint attributes,nint name,uint flags,uint access);
        [DllImport("kernel32",ExactSpelling=true,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SetWaitableTimerEx(nint timer,ref long due,int period,nint completion,nint argument,nint wake,uint tolerance);
        [DllImport("kernel32",ExactSpelling=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool CancelWaitableTimer(nint timer);
        [DllImport("kernel32",ExactSpelling=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
        [DllImport("kernel32",ExactSpelling=true,SetLastError=true)] private static extern nint CreateThreadpoolWait(delegate* unmanaged[Stdcall]<nint,nint,nint,uint,void> callback,nint context,nint environment);
        [DllImport("kernel32",ExactSpelling=true)] private static extern void SetThreadpoolWait(nint wait,nint handle,nint timeout);
        [DllImport("kernel32",ExactSpelling=true)] private static extern void WaitForThreadpoolWaitCallbacks(nint wait,[MarshalAs(UnmanagedType.Bool)]bool cancelPending);
        [DllImport("kernel32",ExactSpelling=true)] private static extern void CloseThreadpoolWait(nint wait);
    }
}
