using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Iconify;
using HaloBattery.Core.Config;
using HaloBattery.Core.Rendering;
using SkiaSharp;

namespace HaloBattery.Tests;

public sealed class IconifyCatalogTests
{
    private static readonly IconRenderOptions State = new(65, Size: 80);
    private const string Mono = "<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"currentColor\"/>";
    private const string Color = "<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"#12ab34\"/>";
    private const string Mixed = "<rect x=\"2\" y=\"2\" width=\"6\" height=\"12\" fill=\"#ff0000\"/><rect x=\"8\" y=\"2\" width=\"6\" height=\"12\" fill=\"currentColor\"/>";

    [Theory]
    [InlineData("monochrome", Mono, 1024)]
    [InlineData("color", Color, 1024)]
    [InlineData("mixed", Mixed, 2048)]
    public async Task SelectionRoundTripsThroughUnchangedValidatorAndKeepsSource(string mode, string body, int width)
    {
        using var f = new Fixture(body); using var client = f.Client(); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(1, "apply", "dev", IconId: "demo:mouse"), State, 20);
        Assert.Null(reply["errorCode"]); Assert.True(reply["applied"]!.GetValue<bool>());
        string id = reply["assetId"]!.GetValue<string>(); Assert.Matches("^[0-9a-f]{64}$", id);
        var selected = Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile, id, f.Catalog)); Assert.Equal(mode, selected.Mode);
        using var bitmap = SKBitmap.Decode(selected.MasterPng); Assert.Equal(width, bitmap.Width); Assert.Equal(1024, bitmap.Height);
        var metadata = JsonNode.Parse(File.ReadAllBytes(Path.Combine(f.Profile, "iconify", "assets", id, "metadata.json")))!;
        Assert.Equal("iconify-selection-v2", metadata["asset_revision"]!.GetValue<string>()); Assert.Equal(f.Fingerprint, metadata["source_hash"]!.GetValue<string>());
        Assert.Equal("Автор 🐭", metadata["author"]!["name"]!.GetValue<string>()); Assert.Contains("Copyright test", metadata["license_text"]!.GetValue<string>());
        Assert.Equal(f.Canonical, File.ReadAllText(Path.Combine(f.Profile, "iconify", "assets", id, "source.json")));
        Assert.False(File.Exists(Path.Combine(f.Profile, "config.json")));
        if (mode == "color") { var ink = bitmap.GetPixel(512, 512); Assert.InRange(ink.Green, (byte)169, (byte)173); Assert.InRange(ink.Red, (byte)16, (byte)20); }
        if (mode == "mixed")
        {
            Assert.Equal(bitmap.GetPixel(412, 512), bitmap.GetPixel(1436, 512));
            Assert.True(bitmap.GetPixel(612, 512).Red < 10); Assert.True(bitmap.GetPixel(1636, 512).Red > 245);
        }
        // Self-sealed modern assets survive current catalogue removal and do not fetch.
        Directory.Move(f.Catalog, f.Catalog + "-removed");
        Assert.NotNull(VerifiedPreviewGlyph.Load(f.Profile, id, f.Catalog));
    }

    [Fact]
    public async Task DetailsHaveIndependent80AndPhysicalPreviewsAndDoNotPersistSelection()
    {
        using var f = new Fixture(Mono); using var client = f.Client(); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(2, "details", "dev", IconId: "demo:mouse"), State with { RingOnly = true, Percentage = true }, 20);
        Assert.Null(reply["errorCode"]); var detail = reply["detail"]!;
        using var large = SKBitmap.Decode(Convert.FromBase64String(detail["preview80"]!.GetValue<string>()));
        using var actual = SKBitmap.Decode(Convert.FromBase64String(detail["previewActual"]!.GetValue<string>()));
        Assert.Equal(80, large.Width); Assert.Equal(20, actual.Width); Assert.Equal(20, detail["actualSize"]!.GetValue<int>());
        Assert.False(Directory.Exists(Path.Combine(f.Profile, "iconify", "assets")));
    }

    [Fact]
    public async Task OfflineFirstSearchHasExactTotalsAnd50NamePagingWithoutRepeatedTimeouts()
    {
        using var f = new Fixture(Mono, 113); using var client = f.Client(offline: true); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var page = await service.RequestAsync(new(3, "search", "dev", "demo:mouse", Start: 50), State, 20);
        Assert.Null(page["errorCode"]); Assert.Equal(113, page["total"]!.GetValue<int>()); Assert.Equal(100, page["nextStart"]!.GetValue<int>());
        Assert.True(page["hasMore"]!.GetValue<bool>()); Assert.True(page["offline"]!.GetValue<bool>()); Assert.Equal(50, page["skipped"]!.GetValue<int>());
        Assert.Empty((JsonArray)page["items"]!); Assert.Equal(2, f.Requests);
        var filtered = await service.RequestAsync(new(4, "search", "dev", "unknown:mouse"), State, 20);
        Assert.Equal(0, filtered["total"]!.GetValue<int>()); Assert.Equal(2, f.Requests);
    }

    [Fact]
    public async Task VerifiedSourceCacheSupportsOfflineSearchAndPrefixWithoutAPI()
    {
        using var f = new Fixture(Mono); f.SeedSource(); using var client = f.Client(offline: true); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var page = await service.RequestAsync(new(5, "search", "dev", "demo:mouse", Size: 40), State, 20);
        Assert.Null(page["errorCode"]); Assert.Equal(1, page["total"]!.GetValue<int>()); Assert.Equal(0, f.Requests);
        var row = Assert.Single((JsonArray)page["items"]!); Assert.Equal("demo:mouse", row!["id"]!.GetValue<string>());
        using var thumbnail = SKBitmap.Decode(Convert.FromBase64String(row["preview"]!.GetValue<string>())); Assert.Equal(40, thumbnail.Width);
    }

    [Fact]
    public async Task ApplyAndRestoreLeaveImmutableSelectionAndLicensesAvailable()
    {
        using var f = new Fixture(Mono); using var client = f.Client(); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var applied = await service.RequestAsync(new(6, "apply", "dev", IconId: "demo:mouse"), State, 20); string id = applied["assetId"]!.GetValue<string>();
        service.SetSelectedAssets([id, id]); int requests = f.Requests;
        var licenses = await service.RequestAsync(new(7, "licenses"), State, 20); var attribution = Assert.Single((JsonArray)licenses["attributions"]!);
        Assert.Equal("demo:mouse", attribution!["id"]!.GetValue<string>()); Assert.Contains("Copyright test", attribution["licenseText"]!.GetValue<string>()); Assert.Equal(requests, f.Requests);
        var reset = await service.RequestAsync(new(8, "restore", "dev"), State, 20); Assert.True(reset["applied"]!.GetValue<bool>()); Assert.Null(reset["assetId"]);
        Assert.NotNull(VerifiedPreviewGlyph.Load(f.Profile, id, f.Catalog));
    }

    [Fact]
    public async Task ConfigSaveReloadAndRestoreKeepVerifiedImmutableAssetOffline()
    {
        using var f = new Fixture(Mono); using var client = f.Client();
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var applied = await service.RequestAsync(new(20, "apply", "dev", IconId: "demo:mouse"), State, 20);
        Assert.Null(applied["errorCode"]); Assert.True(applied["applied"]!.GetValue<bool>());
        string id = applied["assetId"]!.GetValue<string>();
        string configPath = Path.Combine(f.Profile, "config.json");
        var config = ConfigStore.CreateDefaults(); config["custom_icons"] = new JsonObject { ["dev"] = id };
        Assert.True(new ConfigStore(configPath, () => true).Save(config));

        var reloaded = new ConfigStore(configPath, () => false).Load();
        string savedId = reloaded["custom_icons"]!["dev"]!.GetValue<string>(); Assert.Equal(id, savedId);
        // Modern selections validate with no catalogue path and no HTTP dependency.
        var before = Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile, savedId));
        string folder = Path.Combine(f.Profile, "iconify", "assets", savedId);
        byte[] metadata = File.ReadAllBytes(Path.Combine(folder, "metadata.json"));
        byte[] source = File.ReadAllBytes(Path.Combine(folder, "source.json"));

        int requests = f.Requests; using var offlineClient = f.Client(offline: true);
        using var offlineService = new IconifyCatalogService(f.Profile, Path.Combine(f.Catalog, "unavailable"), offlineClient);
        var restored = await offlineService.RequestAsync(new(21, "restore", "dev"), State, 20);
        Assert.True(restored["applied"]!.GetValue<bool>()); Assert.Null(restored["assetId"]); Assert.Equal(requests, f.Requests);
        Assert.True(((JsonObject)reloaded["custom_icons"]!).Remove("dev"));
        Assert.True(new ConfigStore(configPath, () => true).Save(reloaded));
        var afterReset = new ConfigStore(configPath, () => false).Load();
        Assert.Empty(Assert.IsType<JsonObject>(afterReset["custom_icons"]));
        var retained = Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile, savedId));
        Assert.Equal(before.MasterPng, retained.MasterPng);
        Assert.Equal(metadata, File.ReadAllBytes(Path.Combine(folder, "metadata.json")));
        Assert.Equal(source, File.ReadAllBytes(Path.Combine(folder, "source.json")));
        Assert.Equal(requests, f.Requests);
    }

    [Theory]
    [InlineData("body")]
    [InlineData("license")]
    [InlineData("manifest")]
    public async Task UnreviewedSourceOrLicenseOrManifestCannotBecomeSelection(string tamper)
    {
        using var f = new Fixture(Mono); if (tamper == "manifest") f.CorruptManifest();
        using var client = f.Client(changedBody: tamper == "body", changedLicense: tamper == "license"); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(9, "apply", "dev", IconId: "demo:mouse"), State, 20);
        Assert.Equal("license_unverified", reply["errorCode"]!.GetValue<string>()); Assert.False(Directory.Exists(Path.Combine(f.Profile, "iconify", "assets")));
    }

    [Theory]
    [InlineData("<image href=\"https://example.invalid/a.png\"/>")]
    [InlineData("<path d=\"M0 0L16 16\" style=\"stroke:red\"/>")]
    [InlineData("<g><script>1</script></g>")]
    public async Task UnsupportedStaticSvgNeverReachesSelectedStorage(string body)
    {
        using var f = new Fixture(body); using var client = f.Client(); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(10, "apply", "dev", IconId: "demo:mouse"), State, 20);
        Assert.Equal("unsupported_svg", reply["errorCode"]!.GetValue<string>()); Assert.False(Directory.Exists(Path.Combine(f.Profile, "iconify", "assets")));
    }

    [Theory]
    [InlineData("../mouse")]
    [InlineData("demo:../mouse")]
    [InlineData("demo:mouse/other")]
    public async Task InvalidIDsAreRejectedBeforeHTTP(string id)
    {
        using var f = new Fixture(Mono); using var client = f.Client(); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(11, "details", "dev", IconId: id), State, 20);
        Assert.Equal("invalid_request", reply["errorCode"]!.GetValue<string>()); Assert.Equal(0, f.Requests);
    }

    [Fact]
    public async Task PngTamperIsRejectedByExistingValidator()
    {
        using var f = new Fixture(Color); using var client = f.Client(); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(12, "apply", "dev", IconId: "demo:mouse"), State, 20); string id = reply["assetId"]!.GetValue<string>();
        string png = Path.Combine(f.Profile, "iconify", "assets", id, "glyph.png"); byte[] bytes = File.ReadAllBytes(png); bytes[^1] ^= 1; File.WriteAllBytes(png, bytes);
        Assert.Null(VerifiedPreviewGlyph.Load(f.Profile, id, f.Catalog));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CallerCancellationOrDisposalInterruptsOffscreenWork(bool dispose)
    {
        using var f = new Fixture(Mono); using var entered = new CancellationTokenSource(TimeSpan.FromSeconds(10)); var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new DelegateHandler(async (_, token) => { reached.TrySetResult(); await Task.Delay(Timeout.Infinite, token); throw new InvalidOperationException(); }));
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256); using var cancel = new CancellationTokenSource();
        var pending = service.RequestAsync(new(13, "details", "dev", IconId: "demo:mouse"), State, 20, cancel.Token);
        await reached.Task.WaitAsync(entered.Token); Assert.False(pending.IsCompleted); if (dispose) service.Dispose(); else cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending); Assert.False(Directory.Exists(Path.Combine(f.Profile, "iconify", "assets")));
    }

    [Fact]
    public async Task RestoreCompletesWhileSearchHTTPRemainsBlockedWithoutAnotherRequest()
    {
        using var f = new Fixture(Mono, names: 50);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        using var client = new HttpClient(new DelegateHandler(async (request, token) =>
        {
            // Metadata and the provisional source now overlap. Establish that
            // search baseline before proving Restore adds no request of its own.
            if (Interlocked.Increment(ref requests) == 2) entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent("{}") };
        }));
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        using var searchCancel = new CancellationTokenSource();
        var search = service.RequestAsync(new(22, "search", "dev", "demo:mouse"), State, 20, searchCancel.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            int searchRequests = Volatile.Read(ref requests);
            Assert.Equal(2, searchRequests);
            var restored = await service.RequestAsync(new(23, "restore", "dev"), State, 20).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(restored["applied"]!.GetValue<bool>()); Assert.Null(restored["assetId"]);
            Assert.Equal("", restored["assetName"]!.GetValue<string>());
            Assert.False(release.Task.IsCompleted); Assert.False(search.IsCompleted);
            Assert.Equal(searchRequests, Volatile.Read(ref requests));
        }
        finally
        {
            searchCancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task InjectedHttpClientRemainsCallerOwnedAndClosedServiceRejectsRequests()
    {
        using var f = new Fixture(Mono); using var client = f.Client(); var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256); service.Dispose(); service.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { _ = service.RequestAsync(new(14, "cancel"), State, 20); });
        using var response = await client.GetAsync("https://api.iconify.design/collections?prefix=demo"); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalAliasesComposeXorFlipsAndQuarterTurnsOrRejectCycles(bool cycle)
    {
        using var f = new Fixture(Mono, rotate: 1);
        var data = new JsonObject { ["prefix"] = "demo", ["icons"] = new JsonObject { ["base"] = new JsonObject { ["body"] = Mono, ["hFlip"] = true, ["rotate"] = 3 } },
            ["aliases"] = new JsonObject { ["mouse"] = new JsonObject { ["parent"] = cycle ? "other" : "base", ["hFlip"] = true, ["rotate"] = 2 } } };
        if (cycle) data["aliases"]!["other"] = new JsonObject { ["parent"] = "mouse" };
        using var client = f.Client(sourceResponse: data); using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(15, "apply", "dev", IconId: "demo:mouse"), State, 20);
        if (cycle) { Assert.Equal("api_error", reply["errorCode"]!.GetValue<string>()); return; }
        Assert.Null(reply["errorCode"]); string id = reply["assetId"]!.GetValue<string>();
        var source = JsonNode.Parse(File.ReadAllText(Path.Combine(f.Profile, "iconify", "assets", id, "source.json")))!;
        Assert.False(source["hFlip"]!.GetValue<bool>()); Assert.Equal(1, source["rotate"]!.GetValue<int>()); Assert.NotNull(VerifiedPreviewGlyph.Load(f.Profile, id, f.Catalog));
    }

    [Theory]
    [InlineData(302, "api_error")]
    [InlineData(429, "rate_limit")]
    [InlineData(200, "api_error")]
    public async Task RedirectsRateLimitsAndOversizedRepliesCannotApproveSources(int status, string code)
    {
        using var f = new Fixture(Mono); int requests = 0;
        using var client = new HttpClient(new DelegateHandler((request, _) =>
        {
            requests++; var response = new HttpResponseMessage((HttpStatusCode)status) { RequestMessage = request,
                Content = new StringContent(status == 200 ? new string('x', 2 * 1024 * 1024 + 1) : "{}") };
            if (status == 302) response.Headers.Location = new Uri("https://example.invalid/blocked");
            return Task.FromResult(response);
        }));
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var reply = await service.RequestAsync(new(16, "details", "dev", IconId: "demo:mouse"), State, 20);
        Assert.Equal(code, reply["errorCode"]!.GetValue<string>()); Assert.Equal(1, requests); Assert.False(Directory.Exists(Path.Combine(f.Profile, "iconify", "assets")));
        if (status == 429) { var retry = await service.RequestAsync(new(17, "details", "dev", IconId: "demo:mouse"), State, 20); Assert.Equal("rate_limit", retry["errorCode"]!.GetValue<string>()); Assert.Equal(1, requests); }
    }

    [Fact]
    public async Task ProductionPinAndRealCompressedLucideManifestAllowOfflineNameSearch()
    {
        // Actual immutable bundled data, not a second synthetic interpretation of the format.
        string catalog = Path.Combine(ProviderContractTests.FindRepository(), "assets", "iconify");
        using var f = new Fixture(Mono); using var client = f.Client(offline: true);
        using var service = new IconifyCatalogService(f.Profile, catalog, client);
        var reply = await service.RequestAsync(new(18, "search", "dev", "lucide:mouse"), State, 20);
        Assert.Null(reply["errorCode"]); Assert.Equal(13, reply["total"]!.GetValue<int>());
        Assert.Equal(13, reply["skipped"]!.GetValue<int>()); Assert.True(reply["offline"]!.GetValue<bool>());
        Assert.Equal(2, f.Requests); Assert.Empty((JsonArray)reply["items"]!);
    }

    [Fact]
    public async Task ProductionDefaultRejectsAnUnpinnedReplacementRegistryBeforeNetwork()
    {
        using var f = new Fixture(Mono); using var client = f.Client();
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client);
        var reply = await service.RequestAsync(new(19, "search", "dev", "mouse"), State, 20);
        Assert.Equal("license_unverified", reply["errorCode"]!.GetValue<string>()); Assert.Equal(0, f.Requests);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken); }
    private sealed class Fixture : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "HaloBatteryIconify-" + Guid.NewGuid().ToString("N"));
        internal string Profile => Path.Combine(root, "profile");
        internal string Catalog => Path.Combine(root, "catalog");
        internal string Canonical { get; }
        internal string Fingerprint { get; }
        internal string RegistrySha256 => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Catalog, "registry.json.gz"))));
        private readonly string body;
        private readonly JsonObject entry;
        internal int Requests;
        internal Fixture(string body, int names = 1, int rotate = 0)
        {
            this.body = body;
            string escaped = JsonEncodedText.Encode(body, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
            Canonical = "{\"body\":\"" + escaped + "\",\"hFlip\":false,\"height\":16,\"left\":0,\"rotate\":" + rotate + ",\"top\":0,\"vFlip\":false,\"width\":16}";
            Fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical)));
            Directory.CreateDirectory(Path.Combine(Catalog, "manifests")); Directory.CreateDirectory(Profile);
            var manifest = new JsonObject(); for (int i = 0; i < names; i++) manifest[names == 1 ? "mouse" : "mouse-" + i.ToString("D3")] = Fingerprint;
            byte[] raw = Encoding.UTF8.GetBytes(manifest.ToJsonString()); Gzip(Path.Combine(Catalog, "manifests", "demo.json.gz"), raw);
            entry = new() { ["name"] = "Test Icons", ["author"] = new JsonObject { ["name"] = "Автор 🐭", ["url"] = "https://example.invalid/author" },
                ["license"] = new JsonObject { ["spdx"] = "MIT", ["title"] = "MIT", ["url"] = "https://example.invalid/license" }, ["license_text"] = "Copyright test\nPermission test", ["notices"] = new JsonArray(), ["provenance"] = new JsonObject(), ["current_policy"] = new JsonObject(),
                ["icons_count"] = names, ["icons_manifest"] = "demo.json.gz", ["icons_sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Catalog, "manifests", "demo.json.gz")))) };
            var registry = new JsonObject { ["schema"] = 1, ["iconify_revision"] = "fixture", ["collections"] = new JsonObject { ["demo"] = entry.DeepClone() } }; Gzip(Path.Combine(Catalog, "registry.json.gz"), Encoding.UTF8.GetBytes(registry.ToJsonString()));
        }
        internal void SeedSource() { string directory = Path.Combine(Profile, "iconify", "sources"); Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, Fingerprint + ".json"), Canonical, new UTF8Encoding(false)); }
        internal void CorruptManifest() => Gzip(Path.Combine(Catalog, "manifests", "demo.json.gz"), Encoding.UTF8.GetBytes("{}"));
        internal HttpClient Client(bool offline = false, bool changedBody = false, bool changedLicense = false, JsonObject? sourceResponse = null) => new(new DelegateHandler((request, _) =>
        {
            Interlocked.Increment(ref Requests); Assert.Equal("https", request.RequestUri!.Scheme); Assert.Equal("api.iconify.design", request.RequestUri.Host);
            if (offline) throw new HttpRequestException("offline fixture");
            JsonObject response;
            if (request.RequestUri.AbsolutePath == "/collections")
            { var info = (JsonObject)entry.DeepClone(); if (changedLicense) info["license"]!["title"] = "Changed"; response = new JsonObject { ["demo"] = info }; }
            else response = sourceResponse is not null ? (JsonObject)sourceResponse.DeepClone() : new JsonObject { ["prefix"] = "demo", ["icons"] = new JsonObject { ["mouse"] = new JsonObject { ["body"] = changedBody ? Color : body } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(response.ToJsonString(), Encoding.UTF8, "application/json") });
        }));
        private static void Gzip(string file, byte[] raw) { using var output = File.Create(file); using var gzip = new GZipStream(output, CompressionLevel.SmallestSize); gzip.Write(raw); }
        public void Dispose()
        {
            string full = Path.GetFullPath(root), temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("HaloBatteryIconify-", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe fixture cleanup.");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }
    }
}
