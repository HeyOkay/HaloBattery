using System.Text.Json.Nodes;
namespace HaloBattery.Settings;
internal sealed partial class UnifiedTrayHost
{
    private DemoShellDiagnostics? profileFeatureDiagnostics;
    private int featureExitPending;
    private bool FeatureChecksAllowed=>UnifiedProgram.Connection is not null && FeatureVerificationGuard.Allowed || runtime.Demo && demoShellDiagnostics is not null || profileFeatureDiagnostics is not null;
    private void StartProfileFeatureChecks()
    {
        if(UnifiedProgram.Connection is not null)return; // Authenticated parent proxies this endpoint.
        if(runtime.Demo||!FeatureVerificationGuard.ProfileEnabled)return;
        profileFeatureDiagnostics=new(Environment.GetEnvironmentVariable("HALOBATTERY_FEATURE_QA_TOKEN")!,uiQueue,HandleProfileFeatureCheck,Log,TryEnqueueUi);
        profileFeatureDiagnostics.ResponseWritten+=()=>
        {if(Interlocked.Exchange(ref featureExitPending,0)!=0)TryEnqueueUi(Exit);};
    }
    private async Task<JsonNode?> HandleProfileFeatureCheck(JsonObject request)
    {
        string command=request["command"]?.GetValue<string>()??"";
        if(!FeatureVerificationGuard.ProfileEnabled)throw new InvalidOperationException("Not an isolated verification profile.");
        if(command=="feature-exit"){Interlocked.Exchange(ref featureExitPending,1);return new JsonObject{["Accepted"]=true};}
        return await HandleSettingsParityQa(request) ?? await HandleIconifyShellQa(request) ?? await HandleFeatureShellQa(request)
            ?? throw new ArgumentException("Only feature verification commands are available.");
    }
}
