namespace HaloBattery.Tray;

/// <summary>Same existence lease as halo/diagnostic_guard.py. No wait or mutex ownership.</summary>
internal sealed class ProbeInstanceGuard : IDisposable
{
    public const string InstanceName = @"Global\HaloBattery_single_instance";
    private IDisposable? resource;

    private ProbeInstanceGuard(IDisposable resource) => this.resource = resource;

    public static ProbeInstanceGuard Acquire(Func<string, (IDisposable Resource, bool CreatedNew)>? create = null)
    {
        var (resource, createdNew) = (create ?? CreateMutex)(InstanceName);
        if (!createdNew)
        {
            resource.Dispose();
            throw new IOException("Close HaloBattery and any other diagnostic before running --probe.");
        }
        return new(resource);
    }

    private static (IDisposable Resource, bool CreatedNew) CreateMutex(string name)
    {
        try
        {
            var mutex = new Mutex(initiallyOwned: false, name, out bool createdNew);
            return (mutex, createdNew);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            throw new IOException("Exclusive device access unavailable.", error);
        }
    }

    public void Dispose() => Interlocked.Exchange(ref resource, null)?.Dispose();
}
