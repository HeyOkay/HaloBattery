using System.Diagnostics.CodeAnalysis;

namespace HaloBattery.Host.Surfaces;

/// <summary>Exactly one known successor, held only through the current exit.
/// The scheduled callback consumes the latest value, never an older capture.</summary>
internal sealed class NativeSurfacePendingRequest<T> where T:class
{
    private T? latest;private long version;private bool scheduled;
    internal T? Latest=>latest;
    internal void Replace(T request){ArgumentNullException.ThrowIfNull(request);latest=request;}
    internal bool TrySchedule(double exitProgress,byte alpha,out long ticket)
    {
        ticket=version;
        if(latest is null||scheduled||exitProgress!=1||alpha!=0)return false;
        scheduled=true;ticket=++version;return true;
    }
    internal bool TryTake(long ticket,[NotNullWhen(true)] out T? request)
    {
        request=null;if(!scheduled||ticket!=version)return false;
        request=latest;latest=null;scheduled=false;return request is not null;
    }
    internal void Cancel(){latest=null;scheduled=false;version++;}
}
