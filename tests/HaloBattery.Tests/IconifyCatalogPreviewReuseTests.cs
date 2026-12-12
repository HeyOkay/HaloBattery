using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Core.Iconify;
using HaloBattery.Core.Rendering;

namespace HaloBattery.Tests;

public sealed class IconifyCatalogPreviewReuseTests
{
    [Fact]
    public async Task ReusedPreviewLanePreservesFrozenPngAcrossGlyphsStatesAndSuspend()
    {
        using var f = new Fixture();
        using var client = new HttpClient(new NoNetwork());
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        long requestId = 0;
        var ordinary = new IconRenderOptions(65, Size: 80);
        var classicLight = new IconRenderOptions(18, Charging: true, Size: 80, LightTaskbar: true, ClassicRing: true, AnimationPhase: .25);
        var unavailable = new IconRenderOptions(null, Online: false, Size: 80);
        var masters = new Dictionary<string, VerifiedPreviewGlyphData>();
        foreach (string icon in new[] { "alpha", "beta" })
        {
            var applied = await service.RequestAsync(new(++requestId, "apply", "dev", IconId: "demo:" + icon), ordinary, 20);
            Assert.Null(applied["errorCode"]); Assert.True(applied["applied"]!.GetValue<bool>());
            masters[icon] = Assert.IsType<VerifiedPreviewGlyphData>(VerifiedPreviewGlyph.Load(f.Profile, applied["assetId"]!.GetValue<string>()));
        }
        using var reference = new SettingsPreviewRenderer(); // Frozen implementation, independently owned.
        async Task<string> Details(string icon, IconRenderOptions state)
        {
            var response = await service.RequestAsync(new(++requestId, "details", "dev", IconId: "demo:" + icon), state, 20);
            Assert.Null(response["errorCode"]);
            var glyph = masters[icon];
            string expected = reference.Render(state with { Size = 80, RingOnly = false, Percentage = false, Brand = "default", BrandColor = false }, false,
                glyph.MasterPng, glyph.Mode, glyph.BuiltinKind, glyph.RendererRevision).Png;
            string actual = response["detail"]!["preview80"]!.GetValue<string>(); Assert.Equal(expected, actual);
            return actual;
        }
        async Task<string> Gallery(string icon)
        {
            var page = await service.RequestAsync(new(++requestId, "search", "dev", "demo:" + icon, Size: 40), ordinary, 20);
            Assert.Null(page["errorCode"]);
            var item = Assert.Single(Assert.IsType<JsonArray>(page["items"]));
            Assert.Equal("demo:" + icon, item!["id"]!.GetValue<string>());
            return item["preview"]!.GetValue<string>();
        }

        string original = await Details("alpha", ordinary);
        Assert.NotEqual(original, await Details("beta", ordinary));
        _ = await Details("beta", classicLight);
        _ = await Details("alpha", classicLight);
        _ = await Details("alpha", unavailable);
        Assert.Equal(original, await Details("alpha", ordinary));
        string gallery = await Gallery("alpha");
        Assert.NotEqual(gallery, await Gallery("beta"));
        Assert.Equal(gallery, await Gallery("alpha"));

        // Hide releases the service-owned renderer; reopening must regenerate exactly
        // the same public PNGs, without relying on allocation counters or GC timing.
        await service.SuspendAsync();
        Assert.Equal(original, await Details("alpha", ordinary));
        Assert.Equal(gallery, await Gallery("alpha"));
        _ = await Details("beta", classicLight);
        await service.SuspendAsync();
        Assert.Equal(original, await Details("alpha", ordinary));
        service.Dispose(); await service.SuspendAsync();
        Assert.Throws<ObjectDisposedException>(() => { _ = service.RequestAsync(new(++requestId, "details", "dev", IconId: "demo:alpha"), ordinary, 20); });
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("This preview reuse regression must stay offline.");
    }
    private sealed class Fixture : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "HaloBatteryIconifyReuse-" + Guid.NewGuid().ToString("N"));
        internal string Profile => Path.Combine(root, "profile");
        internal string Catalog => Path.Combine(root, "catalog");
        internal string RegistrySha256 => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Catalog, "registry.json.gz"))));
        internal Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Catalog, "manifests")); Directory.CreateDirectory(Path.Combine(Profile, "iconify", "sources"));
            var manifest = new JsonObject();
            foreach (var (name, body) in new[]
            {
                ("alpha", "<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"currentColor\"/>"),
                ("beta", "<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"#2685dd\"/>")
            })
            {
                string escaped = JsonEncodedText.Encode(body, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
                string canonical = "{\"body\":\"" + escaped + "\",\"hFlip\":false,\"height\":16,\"left\":0,\"rotate\":0,\"top\":0,\"vFlip\":false,\"width\":16}";
                string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))); manifest[name] = hash;
                File.WriteAllText(Path.Combine(Profile, "iconify", "sources", hash + ".json"), canonical, new UTF8Encoding(false));
            }
            string manifestPath = Path.Combine(Catalog, "manifests", "demo.json.gz"); Gzip(manifestPath, Encoding.UTF8.GetBytes(manifest.ToJsonString()));
            var entry = new JsonObject { ["name"] = "Test Icons", ["author"] = new JsonObject { ["name"] = "Tests" },
                ["license"] = new JsonObject { ["spdx"] = "MIT", ["title"] = "MIT", ["url"] = "https://example.invalid/license" }, ["license_text"] = "Copyright test", ["notices"] = new JsonArray(), ["provenance"] = new JsonObject(), ["current_policy"] = new JsonObject(),
                ["icons_count"] = 2, ["icons_manifest"] = "demo.json.gz", ["icons_sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifestPath))) };
            Gzip(Path.Combine(Catalog, "registry.json.gz"), Encoding.UTF8.GetBytes(new JsonObject { ["schema"] = 1, ["iconify_revision"] = "fixture", ["collections"] = new JsonObject { ["demo"] = entry } }.ToJsonString()));
        }
        private static void Gzip(string path, byte[] raw) { using var file = File.Create(path); using var gzip = new GZipStream(file, CompressionLevel.SmallestSize); gzip.Write(raw); }
        public void Dispose()
        {
            string full = Path.GetFullPath(root), temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("HaloBatteryIconifyReuse-", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe fixture cleanup.");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }
    }
}
