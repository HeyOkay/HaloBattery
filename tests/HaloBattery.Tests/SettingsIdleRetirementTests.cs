using HaloBattery.Core.Interprocess;

namespace HaloBattery.Tests;

public sealed class SettingsIdleRetirementTests
{
    private static string Settings(string file) =>
        File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), "ui", "HaloBattery.Settings", file));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WindowGeometryResultIsReportedButNeverDecidesWhetherTheDeadlineIsArmed(bool saved)
    {
        // The hidden WinUI child retires 45 s after its last surface closes. A failed geometry
        // write used to end idle preparation before the deadline was armed, with no retry, so the
        // child stayed resident and the tray stayed "busy" for updates.
        var order = new List<string>(); var reports = new List<string>();
        bool arm = await UiIdlePreparation.DrainAsync(
            () => { order.Add("window"); return Task.FromResult(saved); },
            () => { order.Add("retirements"); return Task.CompletedTask; },
            () => { order.Add("idle?"); return true; }, reports.Add);
        Assert.True(arm);
        Assert.Equal(new[] { "window", "retirements", "idle?" }, order);
        Assert.Equal(saved ? [] : new[] { UiIdlePreparation.UnsavedWindowState }, reports);
    }

    [Fact]
    public async Task OnlyTheIdleCheckAfterBothDrainsCanRefuseTheDeadline()
    {
        var reports = new List<string>();
        Assert.False(await UiIdlePreparation.DrainAsync(() => Task.FromResult(false), () => Task.CompletedTask, () => false, reports.Add));
        Assert.Single(reports);
        // No hidden Settings window: nothing to drain for it, and nothing to report.
        reports.Clear(); bool retired = false;
        Assert.True(await UiIdlePreparation.DrainAsync(null, () => { retired = true; return Task.CompletedTask; }, () => retired, reports.Add));
        Assert.Empty(reports);
    }

    [Fact]
    public async Task AFailedDurableDrainStillPropagatesSoItIsNeverMistakenForIdle()
    {
        bool asked = false;
        await Assert.ThrowsAsync<IOException>(() => UiIdlePreparation.DrainAsync(
            () => throw new IOException("config save failed"), () => Task.CompletedTask, () => asked = true, _ => { }));
        Assert.False(asked);
    }

    [Fact]
    public void AFailedPreparationIsRetriedOnceUntilOneSucceeds()
    {
        var gate = new UiIdleRetryGate();
        Assert.True(gate.TryTake());
        Assert.False(gate.TryTake()); Assert.False(gate.TryTake()); // A repeating error cannot spin.
        gate.Reset();
        Assert.True(gate.TryTake());
    }

    [Fact]
    public void TheSettingsHostRoutesIdlePreparationThroughThePolicyAndRetriesAFailureOnce()
    {
        // The WinUI host itself has no unit-test seam; this pins only that it uses the tested pieces.
        string lifetime = Settings("MainWindow.RemoteLifetime.cs");
        int drain = lifetime.IndexOf("internal async Task<bool> DrainRemoteWindowWritesAsync()", StringComparison.Ordinal);
        Assert.True(drain >= 0);
        string body = lifetime[drain..]; // The drain is the last member of this partial.
        Assert.Contains("await Bridge.FlushAsync();", body, StringComparison.Ordinal);
        Assert.Contains("return await FlushWindowStateAsync();", body, StringComparison.Ordinal);
        Assert.DoesNotContain("throw new", body, StringComparison.Ordinal);

        string host = Settings("UnifiedTrayHost.RemoteProcess.cs");
        int prepare = host.IndexOf("private async Task PrepareUiIdleAsync()", StringComparison.Ordinal);
        int end = host.IndexOf("private async Task WaitForUiIdleAsync(", prepare, StringComparison.Ordinal);
        string preparation = host[prepare..end];
        Assert.Contains("UiIdlePreparation.DrainAsync(", preparation, StringComparison.Ordinal);
        Assert.Contains("hidden.DrainRemoteWindowWritesAsync", preparation, StringComparison.Ordinal);
        Assert.Contains("if(uiIdleRetry.TryTake())TryEnqueueUi(", preparation, StringComparison.Ordinal);
        Assert.True(preparation.IndexOf("uiIdleRetry.Reset();", StringComparison.Ordinal) < preparation.IndexOf("_=WaitForUiIdleAsync(deadline,ticket);", StringComparison.Ordinal));
    }
}
