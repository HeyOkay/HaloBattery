// Compiled in a disposable directory with the *previous release's* Core/Updates sources.
// Exercise the manual Update path, including the old parser, digest, extractor, installer
// and runner. A local transport serves the final ZIP without publishing anything.
using System.Net;
using System.Text.Json;
using HaloBattery.Core.Updates;

if (args.Length != 4) return 2; // The old host must never start another update after rollback.
var (previous, next, archive, digest) = (args[0], args[1], args[2], args[3]);
string app = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
var context = new UpdateRuntimeContext(previous, previous == next ? "pre-release" : "stable",
    app, Environment.ProcessPath!, app, Path.Combine(Directory.GetParent(app)!.FullName, "stage"));
bool exitRequested = false;
var callbacks = new UpdateServiceCallbacks
{
    OpenRelease = _ => throw new InvalidOperationException("Unexpected fallback to the browser."),
    RequestExit = () => exitRequested = true,
    CommitAsync = (intent, _) =>
    {
        if (intent.Kind == "install")
            File.WriteAllText(Path.Combine(app, "intent.json"), intent.Changes.ToJsonString());
        return Task.FromResult(true);
    }
};
using var http = new HttpClient(new CandidateFeed(next, archive, digest));
// Hosted Windows runners are administrators. Model a standard user's manual request
// using the same internal test seam as the updater unit tests. Never assume a signature.
using var updates = new ApplicationUpdateService(new UpdateProcessSecurity(false, _ => false),
    context, callbacks, http: http);
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
var offer = await updates.CheckAsync(cancellationToken: timeout.Token);
if (offer.Version != next || !offer.InstallOk || offer.Release?.ArchiveUri is null)
{
    Console.Error.WriteLine($"Previous updater rejected offer: {offer.Status} {offer.InstallReason} {offer.Message}");
    return 1;
}
if (!await updates.StartUpdateAsync(timeout.Token) || !exitRequested)
{
    Console.Error.WriteLine($"Previous updater rejected installation: {updates.Snapshot.Message}");
    return 1;
}
return 0;

sealed class CandidateFeed(string version, string archive, string digest) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        string name = $"HaloBattery-{version}.zip";
        string url = $"https://github.com/HeyOkay/HaloBattery/releases/download/v{version}/{name}";
        HttpContent content = request.RequestUri?.AbsoluteUri switch
        {
            UpdatePackageClient.LatestApi => new StringContent(JsonSerializer.Serialize(new
            {
                tag_name = "v" + version, draft = false, prerelease = false,
                html_url = $"https://github.com/HeyOkay/HaloBattery/releases/tag/v{version}",
                assets = new[] { new { name, browser_download_url = url, size = new FileInfo(archive).Length, digest = "sha256:" + digest } }
            })),
            var uri when uri == url => new StreamContent(File.OpenRead(archive)),
            _ => throw new InvalidOperationException($"Unexpected update URL {request.RequestUri}")
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}
