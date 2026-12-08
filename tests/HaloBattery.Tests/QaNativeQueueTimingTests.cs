using HaloBattery.Core.Diagnostics;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

[Collection("QA timing isolated")]
public sealed class QaNativeQueueTimingTests
{
    private sealed class Shell : ITrayShellApi
    {
        public bool Notify(TrayOperation operation, TrayEntry entry, nint icon = 0, string title = "", string body = "") => true;
    }
    private static QaTimingSnapshot Stage(string name) => QaTimingProbe.ReadStages().Single(x => x.Name == name);
    [Fact]
    public void QueuedUiAdmissionIsMeasuredUntilOwnerStartsWithoutChangingBlockingOrReentrancy()
    {
        using var host = new NativeTrayHost(testShell: new Shell());
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Exception? firstError = null, secondError = null;
        bool firstResult = false, secondResult = false;
        var before = Stage("UiAdmissionOwnerQueue");
        QaTimingProbe.Enabled = true;
        var first = new Thread(() =>
        {
            try { firstResult = host.QueryFullscreenState(() => { entered.Set(); release.Wait(); return true; }); }
            catch (Exception error) { firstError = error; }
        });
        var second = new Thread(() =>
        {
            try { secondResult = host.TryInvokeUiEnqueue(() => host.QueryFullscreenState(() => true)); }
            catch (Exception error) { secondError = error; }
        });
        bool secondStarted = false;
        try
        {
            first.Start();
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            second.Start(); secondStarted = true;
            Assert.True(SpinWait.SpinUntil(() => Stage("UiAdmissionOwnerQueue").Started > before.Started, TimeSpan.FromSeconds(5)));
            var queued = Stage("UiAdmissionOwnerQueue");
            Assert.Equal(before.Completed, queued.Completed);
            Assert.True(second.IsAlive);
        }
        finally
        {
            release.Set();
            Assert.True(first.Join(TimeSpan.FromSeconds(5)));
            if (secondStarted) Assert.True(second.Join(TimeSpan.FromSeconds(5)));
            QaTimingProbe.Enabled = false;
        }
        Assert.Null(firstError); Assert.Null(secondError);
        Assert.True(firstResult); Assert.True(secondResult);
        var after = Stage("UiAdmissionOwnerQueue");
        Assert.Equal(before.Started + 1, after.Started);
        Assert.Equal(before.Completed + 1, after.Completed);
        Assert.True(after.TotalTicks > before.TotalTicks);
        // The nested owner query executes inline and therefore adds no queue sample.
        Assert.Equal(Stage("FullscreenOwnerQueue").Started, Stage("FullscreenOwnerQueue").Completed);
    }
}
