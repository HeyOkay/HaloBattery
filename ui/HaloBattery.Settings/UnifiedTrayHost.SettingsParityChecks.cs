using System.Text.Json;
using System.Text.Json.Nodes;

namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    private async Task<JsonNode?> HandleSettingsParityQa(JsonObject request)
    {
        string command = request["command"]?.GetValue<string>() ?? "";
        if (!command.StartsWith("feature-parity-", StringComparison.Ordinal)) return null;
        if (!FeatureChecksAllowed || !FeatureVerificationGuard.Allowed)
            throw new InvalidOperationException("Settings parity QA requires the nonce-authenticated isolated host.");
        switch (command)
        {
            case "feature-parity-general-exit":
                return await (settings ?? throw new InvalidOperationException("Settings is not open."))
                    .CheckGeneralExitForFeatureAsync(request);
            case "feature-parity-families":
                return await (settings ?? throw new InvalidOperationException("Settings is not open."))
                    .CheckFamilyMotionAsync(request["action"]?.GetValue<string>() ?? "snapshot",
                        request["position"]?.GetValue<string>() ?? "header",
                        request["pointer"]?.GetValue<string>() ?? "none");
            case "feature-parity-snapshot": break;
            case "feature-parity-animations":
                return await (settings ?? throw new InvalidOperationException("Settings is not open."))
                    .VerifySettingsAnimationsAsync(request["scope"]?.GetValue<string>() ?? "all");
            case "feature-parity-invoke":
                await (settings ?? throw new InvalidOperationException("Settings is not open."))
                    .InvokeSettingsParityControlAsync(request["labelKey"]?.GetValue<string>() ?? "",
                        request["value"], request["action"]?.GetValue<string>() ?? "invoke");
                // Frame-capture triggers must not serialize the complete Settings
                // model while the short native transition is being presented.
                if (request["minimal"]?.GetValue<bool>() == true)
                    return new JsonObject { ["Accepted"] = true };
                break;
            case "feature-parity-command":
                if (bridge is null) throw new InvalidOperationException("Settings is not open.");
                bridge.SendCommand(request["name"]?.GetValue<string>() ?? "", request["args"] as JsonObject ?? new());
                await Task.Delay(50);
                break;
            case "feature-parity-close-licenses":
                (settings ?? throw new InvalidOperationException("Settings is not open.")).CloseSettingsParityLicenseDialog();
                await Task.Delay(50);
                break;
            default: throw new ArgumentException("Unknown Settings parity QA command.");
        }
        return new JsonObject
        {
            ["State"] = JsonSerializer.SerializeToNode(State(), SettingsJson.Context.UiState),
            ["Settings"] = settings?.SettingsParitySnapshot(),
            ["LaunchIntent"] = lastSettingsLaunchIntent?.DeepClone(),
            ["LowSoundIntent"] = lastLowSoundIntent, ["LowSoundIntentCount"] = lowSoundIntentCount,
            ["Hwnd"] = settings is { } owner ? WinRT.Interop.WindowNative.GetWindowHandle(owner).ToInt64() : null
        };
    }
}
