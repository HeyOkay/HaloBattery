using HaloBattery.Tray.Shell;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    // Only the explicit nonce-protected, isolated-profile memory experiment opts in.
    // Ordinary launches retain the exact existing presentation methods below.
    private readonly bool featureQuietTray=FeatureVerificationGuard.ProfileEnabled &&
        Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_QUIET_TRAY")=="1";
    private int featureIgnoredTrayInputs;

    private bool IgnoreFeatureTrayInput(string action)
    {
        if(!featureQuietTray)return false;
        Interlocked.Increment(ref featureIgnoredTrayInputs);
        UiEventLog.Write("Feature memory ignored tray input: "+action);
        return true;
    }
    void ITrayPresentation.ShowFlyout(TrayDeviceView device,TrayAnchor anchor)
    {
        if(!IgnoreFeatureTrayInput("flyout"))ShowFlyout(device,anchor);
    }
    void ITrayPresentation.ShowSettings(TrayDeviceView device)
    {
        if(!IgnoreFeatureTrayInput("settings"))ShowSettings(device);
    }
    void ITrayPresentation.ShowContextMenu(TrayDeviceView device,TrayAnchor anchor)
    {
        if(!IgnoreFeatureTrayInput("menu"))ShowContextMenu(device,anchor);
    }

    private void VerifyFeatureQuietTray()
    {
        if(!FeatureChecksAllowed || !featureQuietTray)
            throw new InvalidOperationException("Quiet-tray check requires explicit isolated memory mode.");
        int before=featureIgnoredTrayInputs;
        var beforeSettings=settings;var beforeDay=dayWindow;
        var device=new TrayDeviceView("verification:input","Input routing check","",null,false,false,"mouse");
        var anchor=new TrayAnchor(0,0,20,20);
        var presentation=(ITrayPresentation)this;
        presentation.ShowFlyout(device,anchor);
        presentation.ShowSettings(device);
        presentation.ShowContextMenu(device,anchor);
        if(featureIgnoredTrayInputs!=before+3 || !ReferenceEquals(beforeSettings,settings) || !ReferenceEquals(beforeDay,dayWindow))
            throw new InvalidOperationException("Quiet memory mode forwarded a native tray presentation callback.");
    }
}
