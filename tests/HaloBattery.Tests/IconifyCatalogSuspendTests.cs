using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Iconify;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tests;

public sealed class IconifyCatalogSuspendTests
{
    private static readonly IconRenderOptions State = new(65, Size: 80);

    [Fact]
    public async Task SuspendCancelsBrowsingThenReusesServiceWithFreshReviewedCacheAndRetainedSelection()
    {
        using var f = new Fixture(); using var client = f.Client();
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var search = service.RequestAsync(new(1, "search", "dev", "demo:circle"), State, 20);
        await f.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.SuspendAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
        Assert.Equal(1, Volatile.Read(ref f.Cancelled));
        Assert.False(f.Release.Task.IsCompleted);

        var applied = await service.RequestAsync(new(2, "apply", "dev", IconId: "demo:circle"), State, 20);
        Assert.Null(applied["errorCode"]); Assert.True(applied["applied"]!.GetValue<bool>());
        string id = applied["assetId"]!.GetValue<string>(); service.SetSelectedAssets([id]);
        var glyph = Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile, id));
        int requests = Volatile.Read(ref f.Requests);

        // The warmed registry must be released, not silently trusted on reopen.
        byte[] reviewed = File.ReadAllBytes(f.RegistryPath);
        byte[] replaced = (byte[])reviewed.Clone(); replaced[0] ^= 1; File.WriteAllBytes(f.RegistryPath, replaced);
        await service.SuspendAsync();
        var rejected = await service.RequestAsync(new(3, "details", "dev", IconId: "demo:circle"), State, 20);
        Assert.Equal("license_unverified", rejected["errorCode"]!.GetValue<string>());
        Assert.Equal(requests, Volatile.Read(ref f.Requests));
        File.WriteAllBytes(f.RegistryPath, reviewed);

        var reopened = await service.RequestAsync(new(4, "details", "dev", IconId: "demo:circle"), State, 20);
        Assert.Null(reopened["errorCode"]); Assert.NotNull(reopened["detail"]);
        // Profile source/selected files remain offline usable, and selected IDs survive Hide.
        var licenses = await service.RequestAsync(new(5, "licenses"), State, 20);
        Assert.Equal("demo:circle", Assert.Single((JsonArray)licenses["attributions"]!)!["id"]!.GetValue<string>());
        Assert.Equal(requests, Volatile.Read(ref f.Requests));
        Assert.Equal(glyph.MasterPng, Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile, id)).MasterPng);
    }

    [Fact]
    public async Task SuspendPreservesAcceptedApplyAndOrdersRapidReopenThenDispose()
    {
        using var f = new Fixture(); using var client = f.Client();
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var applying = service.RequestAsync(new(6, "apply", "dev", IconId: "demo:circle"), State, 20);
        await f.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var suspended = service.SuspendAsync();
        var reopened = service.RequestAsync(new(7, "details", "dev", IconId: "demo:circle"), State, 20);
        // Stateless restore still bypasses both the lane and the suspension barrier.
        var restored = await service.RequestAsync(new(8, "restore", "dev"), State, 20).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(restored["applied"]!.GetValue<bool>());
        Assert.False(suspended.IsCompleted); Assert.False(applying.IsCompleted); Assert.False(reopened.IsCompleted);
        Assert.Equal(0, Volatile.Read(ref f.Cancelled));
        f.Release.TrySetResult();

        var applied = await applying.WaitAsync(TimeSpan.FromSeconds(10));
        await suspended.WaitAsync(TimeSpan.FromSeconds(10));
        var detail = await reopened.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(applied["applied"]!.GetValue<bool>()); Assert.Null(detail["errorCode"]); Assert.NotNull(detail["detail"]);
        Assert.Equal(0, Volatile.Read(ref f.Cancelled));
        string id = applied["assetId"]!.GetValue<string>(); Assert.NotNull(VerifiedPreviewGlyph.Load(f.Profile, id));

        // Dispose can race a new Hide cleanup. Both operations finish, with no reuse after Exit.
        var finalHide = service.SuspendAsync(); service.Dispose();
        await finalHide.WaitAsync(TimeSpan.FromSeconds(5));
        await service.SuspendAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<ObjectDisposedException>(() => { _ = service.RequestAsync(new(9, "details", "dev", IconId: "demo:circle"), State, 20); });
        Assert.NotNull(VerifiedPreviewGlyph.Load(f.Profile, id));
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken); }

    private sealed class Fixture : IDisposable
    {
        private const string Body = "<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"currentColor\"/>";
        private readonly string root = Path.Combine(Path.GetTempPath(), "HaloBatteryIconifySuspend-" + Guid.NewGuid().ToString("N"));
        private readonly JsonObject entry;
        internal string Profile => Path.Combine(root, "profile");
        internal string Catalog => Path.Combine(root, "catalog");
        internal string RegistryPath => Path.Combine(Catalog, "registry.json.gz");
        internal string RegistrySha256 { get; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Requests, Cancelled;
        internal Fixture()
        {
            Directory.CreateDirectory(Profile); Directory.CreateDirectory(Path.Combine(Catalog, "manifests"));
            string escaped = JsonEncodedText.Encode(Body, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
            string canonical = "{\"body\":\"" + escaped + "\",\"hFlip\":false,\"height\":16,\"left\":0,\"rotate\":0,\"top\":0,\"vFlip\":false,\"width\":16}";
            string fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
            string manifestPath = Path.Combine(Catalog, "manifests", "demo.json.gz");
            Gzip(manifestPath, Encoding.UTF8.GetBytes(new JsonObject { ["circle"] = fingerprint }.ToJsonString()));
            entry = new() { ["name"] = "Test Icons", ["author"] = new JsonObject { ["name"] = "Tests" },
                ["license"] = new JsonObject { ["spdx"] = "MIT", ["title"] = "MIT", ["url"] = "https://example.invalid/license" },
                ["license_text"] = "Copyright test", ["notices"] = new JsonArray(), ["provenance"] = new JsonObject(), ["current_policy"] = new JsonObject(),
                ["icons_count"] = 1, ["icons_manifest"] = "demo.json.gz", ["icons_sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifestPath))) };
            Gzip(RegistryPath, Encoding.UTF8.GetBytes(new JsonObject { ["schema"] = 1, ["iconify_revision"] = "fixture", ["collections"] = new JsonObject { ["demo"] = entry.DeepClone() } }.ToJsonString()));
            RegistrySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(RegistryPath)));
        }
        internal HttpClient Client() => new(new Handler(async (request, token) =>
        {
            int call = Interlocked.Increment(ref Requests);
            Assert.Equal("https", request.RequestUri!.Scheme); Assert.Equal("api.iconify.design", request.RequestUri.Host);
            if (call == 1)
            {
                Entered.TrySetResult();
                try { await Release.Task.WaitAsync(token); }
                catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); throw; }
            }
            JsonObject response = request.RequestUri.AbsolutePath == "/collections"
                ? new JsonObject { ["demo"] = entry.DeepClone() }
                : new JsonObject { ["prefix"] = "demo", ["icons"] = new JsonObject { ["circle"] = new JsonObject { ["body"] = Body } } };
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(response.ToJsonString(), Encoding.UTF8, "application/json") };
        }));
        private static void Gzip(string path, byte[] raw) { using var file = File.Create(path); using var gzip = new GZipStream(file, CompressionLevel.SmallestSize); gzip.Write(raw); }
        public void Dispose()
        {
            Release.TrySetResult();
            string full = Path.GetFullPath(root), temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("HaloBatteryIconifySuspend-", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe fixture cleanup.");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }
    }
}
