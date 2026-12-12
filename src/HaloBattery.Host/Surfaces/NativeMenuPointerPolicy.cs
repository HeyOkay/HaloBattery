namespace HaloBattery.Host.Surfaces;

internal readonly record struct NativeMenuPointerPlan(int? ImmediateCloseDepth,NativeMenuHoverKind? Delay,int? DelayedCloseDepth);

/// <summary>Logical menu-tree transitions independent of HWNDs and pointer IO.
/// An old sibling retires immediately; only admission of its replacement waits.</summary>
internal static class NativeMenuPointerPolicy
{
    internal static NativeMenuPointerPlan Evaluate(int levels,int? hitDepth,int? hitRow,int? openChildRow,bool hasChildren)
    {
        if(levels<1)throw new ArgumentOutOfRangeException(nameof(levels));
        if(hitDepth is not {} depth)return levels>1?new(null,NativeMenuHoverKind.Outside,0):default;
        if(depth<0||depth>=levels)throw new ArgumentOutOfRangeException(nameof(hitDepth));
        bool descendants=depth+1<levels;
        if(hitRow is {} row)
        {
            if(descendants&&openChildRow==row)
                return depth+2<levels?new(null,NativeMenuHoverKind.DeepClose,depth+1):default;
            return new(descendants?depth:null,hasChildren?NativeMenuHoverKind.Open:null,null);
        }
        return descendants?new(null,NativeMenuHoverKind.Close,depth):default;
    }
}
