namespace HaloBattery.Host.Surfaces;

internal enum NativeMenuHoverKind { Open, Close, DeepClose, Outside }

/// <summary>Latest-hover wins, including stale WM_TIMER messages left in the
/// queue after KillTimer. The deadline must elapse for the current row.</summary>
internal sealed class NativeMenuHoverState(Func<long>? milliseconds=null)
{
    private readonly Func<long> now=milliseconds??(()=>Environment.TickCount64);
    private object? owner;private int? row;private long deadline;private Action? action;private NativeMenuHoverKind kind;
    internal bool Matches(object source,int? index,NativeMenuHoverKind purpose=NativeMenuHoverKind.Open)=>ReferenceEquals(source,owner)&&row==index&&kind==purpose&&action is not null;
    internal bool IsScheduledFor(object source)=>ReferenceEquals(source,owner)&&action is not null;
    internal NativeMenuHoverKind? Kind=>action is null?null:kind;
    internal int RemainingMs=>(int)Math.Clamp(deadline-now(),0,200);
    internal void Schedule(object source,int? index,Action callback,NativeMenuHoverKind purpose=NativeMenuHoverKind.Open){owner=source;row=index;kind=purpose;action=callback;deadline=now()+200;}
    internal Action? Take(object source){if(!IsScheduledFor(source)||RemainingMs>0)return null;var result=action;Cancel();return result;}
    internal void Cancel(){owner=null;row=null;action=null;deadline=0;}
}
