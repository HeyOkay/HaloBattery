using System.Diagnostics;

namespace HaloBattery.Host.Surfaces;

/// <summary>Keep honest request latency separate from the visible animation.
/// CPU preparation never consumes part of the accepted entry duration.</summary>
internal sealed class NativeSurfaceTimeline(Func<long>? timestamp=null,long? frequency=null)
{
    private readonly Func<long> now=timestamp??Stopwatch.GetTimestamp;
    private readonly long ticksPerSecond=frequency??Stopwatch.Frequency;
    private bool started;
    internal long RequestTicks {get;private set;}
    internal long AnimationTicks {get;private set;}
    internal long BeginRequest(){RequestTicks=now();AnimationTicks=0;started=false;return RequestTicks;}
    internal void StartAnimation()=>StartAnimationAt(now());
    internal void StartAnimationAt(long ticks){AnimationTicks=ticks;started=true;}
    internal double Progress(int durationMs)
    {
        if(durationMs<=0)throw new ArgumentOutOfRangeException(nameof(durationMs));
        return started?Math.Clamp((now()-AnimationTicks)*1000d/ticksPerSecond/durationMs,0,1):0;
    }
}
