using System.Text.Json.Nodes;
using System.Security.Cryptography;
namespace HaloBattery.Settings;

internal sealed partial class UnifiedTrayHost
{
    private async Task<JsonNode?> HandleIconifyShellQa(JsonObject request)
    {
        string command=request["command"]?.GetValue<string>()??"";
        if(!command.StartsWith("feature-iconify-",StringComparison.Ordinal))return null;
        if(!FeatureChecksAllowed)throw new InvalidOperationException("Feature diagnostics require the opt-in demo host.");
        string key=request["key"]?.GetValue<string>()??"demo:mouse";
        string action=command["feature-iconify-".Length..];
        if(settings is not {IsClosingSettings:false})await ShowSettings(key,"devices");
        var owner=settings??throw new InvalidOperationException("Settings did not open.");
        if(action=="apply-and-exit")
        {
            owner.BeginFeatureApplyAndExit();
            var accepted=FeatureShellSnapshot();accepted["AcceptedApplyThenExit"]=true;
            Exit();return accepted;
        }
        JsonObject catalog;
        if(action=="capture")
        {
            string path=SafeQaPath(request["path"]?.GetValue<string>()??throw new ArgumentException("Capture path required."));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            DemoDesktopCapture.Capture(CustomMenuNative.Bounds(WinRT.Interop.WindowNative.GetWindowHandle(owner)),path);
            catalog=owner.IconifyFeatureSnapshot();
        }
        else catalog=await owner.IconifyFeatureActionAsync(action,key,request["query"]?.GetValue<string>(),request["iconId"]?.GetValue<string>());
        var result=FeatureShellSnapshot();result["Catalog"]=catalog;result["TraySelection"]=runtime.CustomIconDiagnostics(key);
        if(previewSession is { } preview)result["RenderedPreview"]=new JsonObject
        {
            ["AssetId"]=preview.LastAssetId,
            ["PngSha256"]=preview.LastPng is {Length:>0} png?Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(png))):null
        };
        return result;
    }
}
