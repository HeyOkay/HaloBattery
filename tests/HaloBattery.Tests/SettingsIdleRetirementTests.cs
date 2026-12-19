namespace HaloBattery.Tests;

public sealed class SettingsIdleRetirementTests
{
    private static string Settings(string file) =>
        File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(), "ui", "HaloBattery.Settings", file));

    [Fact]
    public void UnsavedWindowGeometryNeverPreventsTheIdleDeadlineFromArming()
    {
        // The hidden WinUI child retires 45 s after its last surface closes. A failed geometry
        // write used to throw out of idle preparation before the deadline was armed, with no
        // retry, so the child stayed resident and the tray stayed "busy" for updates.
        string lifetime = Settings("MainWindow.RemoteLifetime.cs");
        Assert.Contains("internal async Task<bool> DrainRemoteWindowWritesAsync()", lifetime, StringComparison.Ordinal);
        Assert.Contains("await Bridge.FlushAsync();", lifetime, StringComparison.Ordinal);
        Assert.Contains("return await FlushWindowStateAsync();", lifetime, StringComparison.Ordinal);
        Assert.DoesNotContain("throw", lifetime, StringComparison.Ordinal);

        string host = Settings("UnifiedTrayHost.RemoteProcess.cs");
        int prepare = host.IndexOf("private async Task PrepareUiIdleAsync()", StringComparison.Ordinal);
        int drain = host.IndexOf("if(settings is {IsSettingsWindowHidden:true} hidden&&!await hidden.DrainRemoteWindowWritesAsync())", prepare, StringComparison.Ordinal);
        int arm = host.IndexOf("_=WaitForUiIdleAsync(deadline,ticket);", prepare, StringComparison.Ordinal);
        int end = host.IndexOf("private async Task WaitForUiIdleAsync(", prepare, StringComparison.Ordinal);
        Assert.True(prepare >= 0 && prepare < drain && drain < arm && arm < end);
        // Nothing between the drain and the deadline returns or throws because of the geometry result.
        string between = host[drain..arm];
        Assert.DoesNotContain("throw", between, StringComparison.Ordinal);
        Assert.Contains("retiring without it", between, StringComparison.Ordinal);
    }
}
