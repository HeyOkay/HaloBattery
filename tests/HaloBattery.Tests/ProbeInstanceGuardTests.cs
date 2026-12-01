using HaloBattery.Tray;

namespace HaloBattery.Tests;

public sealed class ProbeInstanceGuardTests
{
    private sealed class Handle : IDisposable
    {
        public int Closed { get; private set; }
        public void Dispose() => Closed++;
    }

    [Fact]
    public void ExistingPythonOrDiagnosticInstanceRefusesAndClosesOurHandle()
    {
        var handle = new Handle();
        var error = Assert.Throws<IOException>(() => ProbeInstanceGuard.Acquire(name =>
        {
            Assert.Equal(@"Global\HaloBattery_single_instance", name);
            return (handle, false);
        }));
        Assert.Contains("Close HaloBattery", error.Message);
        Assert.Equal(1, handle.Closed);
    }

    [Fact]
    public void CreatedLeaseRetainsItsHandleUntilExplicitIdempotentDisposal()
    {
        var handle = new Handle();
        var lease = ProbeInstanceGuard.Acquire(_ => (handle, true));
        Assert.Equal(0, handle.Closed);
        lease.Dispose();
        lease.Dispose();
        Assert.Equal(1, handle.Closed);
    }

    [Fact]
    public void GuardCreationFailurePropagatesBeforeAnyLeaseCanBeReturned()
    {
        Assert.Throws<IOException>(() => ProbeInstanceGuard.Acquire(_ => throw new IOException("denied")));
    }
}
