using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HaloBattery.Core.Rendering;
using SkiaSharp;
namespace HaloBattery.Core.Iconify;

/// <summary>Bounded in-process catalogue. Apply persists immutable assets only;
/// profile config and all UI/device work belong to the host.</summary>
public sealed partial class IconifyCatalogService : IDisposable
{
    private const int PageSize = 50, MaxResponse = 2 * 1024 * 1024;
    public const string BundledRegistrySha256 = "dc336b03f48bdc02287dbf62eb9fd06e5d007d2dc672f9e08a673cbd74594695";
    private readonly string expectedRegistrySha256;
    private readonly string profile, catalogRoot;
    private readonly HttpClient http;
    private readonly bool ownsHttp;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim lane = new(1, 1);
    private readonly SemaphoreSlim httpLane = new(4,4);
    private readonly object sync = new();
    private CancellationTokenSource? browsing;
    private readonly HashSet<Task> activeJobs = [];
    private Task suspension = Task.CompletedTask;
    private Task disposal = Task.CompletedTask;
    private JsonObject? registry;
    private SettingsPreviewRenderer? previewRenderer;
    private readonly Dictionary<string, Dictionary<string, string>> indexes = new(StringComparer.Ordinal);
    private readonly Queue<string> indexOrder = new();
    private readonly Dictionary<string, Prepared> prepared = new(StringComparer.Ordinal);
    private readonly Queue<string> preparedOrder = new();
    private readonly Dictionary<string, JsonObject> sources = new(StringComparer.Ordinal);
    private readonly Queue<string> sourceOrder = new();
    private readonly HashSet<string> checkedCollections = new(StringComparer.Ordinal);
    private string[] selected = [];
    private bool disposed;
    private long retryAfterMilliseconds;
    private long httpRequests,fullMasterBuilds;
    private int activeHttpRequests, maximumHttpRequests;
    private sealed record Prepared(string IconId, string AssetId, JsonObject Metadata, JsonObject Source, VerifiedPreviewGlyphData Glyph);
    public IconifyCatalogService(string profileDir, string catalogRoot, HttpClient? httpClient = null, string? expectedRegistrySha256 = null)
    {
        profile = Path.GetFullPath(profileDir); this.catalogRoot = Path.GetFullPath(catalogRoot);
        this.expectedRegistrySha256 = expectedRegistrySha256 ?? BundledRegistrySha256;
        if (!IconifyJson.Digest(this.expectedRegistrySha256)) throw new ArgumentException("Invalid registry trust anchor.", nameof(expectedRegistrySha256));
        ownsHttp = httpClient is null;
        http = httpClient ?? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    }
    public void SetSelectedAssets(IEnumerable<string> assetIds)
    { lock (sync) { ObjectDisposedException.ThrowIf(disposed, this); selected = assetIds.Where(IconifyJson.Digest).Distinct(StringComparer.Ordinal).Take(1024).ToArray(); } }
    public Task<JsonObject> RequestAsync(CatalogRequest request, IconRenderOptions preview80, int actualPixels, CancellationToken cancellationToken = default,Action<JsonObject>? progress=null)
    {
        long requestedAt=System.Diagnostics.Stopwatch.GetTimestamp();
        CancellationTokenSource job;
        Task ready;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (request.Action is "cancel" or "search" or "details") { browsing?.Cancel(); browsing = null; }
            job = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
            if (request.Action is "search" or "details") browsing = job;
            ready = suspension;
            activeJobs.Add(completed.Task);
        }
        // Never performs registry/SVG/native work synchronously on the caller thread.
        return Task.Run(async () =>
        {
            try
            {
                Validate(request);
                job.Token.ThrowIfCancellationRequested();
                if (request.Action == "cancel") return Envelope(request);
                // Restore has no catalogue/cache work and must not wait behind network browsing.
                // It also leaves the active search alive so that its UI request still completes.
                if (request.Action == "restore")
                {
                    var restored = Envelope(request);
                    restored["applied"] = true; restored["assetId"] = null; restored["assetName"] = "";
                    return restored;
                }
                // Requests admitted after Hide wait for its cache-release barrier.
                // Stateless restore above remains independent of that barrier.
                await ready.WaitAsync(job.Token).ConfigureAwait(false);
                await lane.WaitAsync(job.Token).ConfigureAwait(false);
                try
                {
                    job.Token.ThrowIfCancellationRequested();
                    var reply = Envelope(request);
                    if (request.Action == "licenses") { reply["attributions"] = Licenses(); return reply; }
                    EnsureRegistry();
                    if (request.Action == "search") return await Search(request, preview80, reply, job.Token, requestedAt,progress).ConfigureAwait(false);
                    var item = await Prepare(request.IconId!, job.Token).ConfigureAwait(false);
                    if (request.Action == "details")
                    {
                        var detail = Attribution(item.Metadata);
                        detail["preview80"] = Convert.ToBase64String(Preview(item.Glyph, preview80, 80));
                        detail["previewActual"] = Convert.ToBase64String(Preview(item.Glyph, preview80, actualPixels));
                        detail["actualSize"] = actualPixels; reply["detail"] = detail;
                    }
                    else
                    {
                        job.Token.ThrowIfCancellationRequested(); Persist(item);
                        reply["applied"] = true; reply["assetId"] = item.AssetId; reply["assetName"] = item.IconId;
                    }
                    return reply;
                }
                finally { lane.Release(); }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) when (error is CatalogFailure or IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                var reply = Envelope(request); string code = error is CatalogFailure f ? f.Code : "cache_error";
                reply["errorCode"] = code; reply["offline"] = code is "offline" or "rate_limit" or "api_error"; reply["error"] = error.Message; return reply;
            }
            finally
            {
                lock (sync) { if (ReferenceEquals(browsing, job)) browsing = null; }
                job.Dispose();
                lock (sync) activeJobs.Remove(completed.Task);
                completed.TrySetResult();
            }
        });
    }
    private static void Validate(CatalogRequest r)
    {
        if (r.Id is < 0 or > int.MaxValue || r.Action is not ("search" or "details" or "apply" or "restore" or "licenses" or "cancel") ||
            r.Query is null || r.Query.Length > 100 || r.Size is < 8 or > 192 || r.Start is < 0 or > 500000 || r.Action == "search" && r.Start % PageSize != 0 ||
            r.DeviceKey?.Length > 512 || (r.Action is "search" or "details" or "apply" or "restore") && string.IsNullOrEmpty(r.DeviceKey))
            throw new CatalogFailure("invalid_request", "Invalid catalogue request.");
        if (r.Action is "details" or "apply") _ = IconifyJson.Parts(r.IconId ?? "");
    }
    private static JsonObject Envelope(CatalogRequest r) => new() { ["type"] = "catalog", ["id"] = r.Id, ["action"] = r.Action, ["deviceKey"] = r.DeviceKey, ["query"] = r.Query, ["start"] = r.Start, ["size"] = r.Size };
    private void EnsureRegistry()
    {
        if (registry is not null) return;
        var r = IconifyJson.Parse(ReadVerifiedGzip(Path.Combine(catalogRoot, "registry.json.gz"), expectedRegistrySha256, 24 * 1024 * 1024));
        if (r["schema"]?.GetValue<int>() != 1 || r["collections"] is not JsonObject c || c.Count is < 1 or > 1000) throw new CatalogFailure("license_unverified", "Invalid reviewed registry.");
        foreach (var p in c)
        {
            _ = IconifyJson.Parts(p.Key + ":placeholder"); var e = p.Value as JsonObject ?? throw new CatalogFailure("license_unverified", "Invalid collection.");
            if (IconifyJson.Text(e, "icons_manifest") != p.Key + ".json.gz" || !IconifyJson.Digest(IconifyJson.Text(e, "icons_sha256")) || IconifyJson.Text(e, "name").Length == 0 || e["author"] is not JsonObject || e["license"] is not JsonObject || IconifyJson.Text(e, "license_text").Length == 0 || IconifyJson.Number(e["icons_count"], -1) is < 0 or > 60000) throw new CatalogFailure("license_unverified", "Incomplete collection evidence.");
        }
        registry = r;
    }
    private JsonObject Entry(string prefix) => registry?["collections"]?[prefix] as JsonObject ?? throw new CatalogFailure("license_unverified", "Unknown reviewed collection.");
    private Dictionary<string, string> Index(string prefix)
    {
        if (indexes.TryGetValue(prefix, out var cached)) return cached;
        var entry = Entry(prefix); byte[] raw = ReadVerifiedGzip(Path.Combine(catalogRoot, "manifests", prefix + ".json.gz"), IconifyJson.Text(entry, "icons_sha256"), 8 * 1024 * 1024);
        var data = IconifyJson.Parse(raw); if (data.Count != IconifyJson.Number(entry["icons_count"], -1)) throw new CatalogFailure("license_unverified", "Manifest count mismatch.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in data) { _ = IconifyJson.Parts(prefix + ":" + p.Key); string value = p.Value?.GetValue<string>() ?? ""; if (!IconifyJson.Digest(value)) throw new CatalogFailure("license_unverified", "Invalid source fingerprint."); result.Add(p.Key, value); }
        indexes.Add(prefix, result); indexOrder.Enqueue(prefix); while(indexOrder.Count>4||indexOrder.Count>1&&indexes.Values.Sum(index=>index.Count)>60000)indexes.Remove(indexOrder.Dequeue());return result;
    }
    private async Task<Prepared> Prepare(string id, CancellationToken cancel, bool allowNetwork = true)
    {
        if (prepared.TryGetValue(id, out var hit)) return hit;
        var (prefix, name) = IconifyJson.Parts(id); var entry = Entry(prefix);
        if (!Index(prefix).TryGetValue(name, out string? fingerprint)) throw new CatalogFailure("license_unverified", "Unknown reviewed icon.");
        JsonObject? source = sources.GetValueOrDefault(fingerprint) ?? CachedSource(fingerprint);
        if (source is null)
        {
            if (!allowNetwork) throw new CatalogFailure("offline", "Icon source is not cached.");
            if (!checkedCollections.Contains(prefix))
            {
                var info = await Fetch("/collections", "prefix=" + Uri.EscapeDataString(prefix), cancel).ConfigureAwait(false);
                var actual = info[prefix] as JsonObject ?? info;
                var expectedLicense = entry["api_license"] ?? entry["license"];
                if (IconifyJson.Text(actual, "name") != IconifyJson.Text(entry, "name") || !Same(actual["author"], entry["author"]) || new[] { "spdx", "title", "url" }.Any(k => IconifyJson.Text(actual["license"], k) != IconifyJson.Text(expectedLicense, k))) throw new CatalogFailure("license_unverified", "Collection author/license changed.");
                checkedCollections.Add(prefix);
            }
            var data = await Fetch("/" + prefix + ".json", "icons=" + Uri.EscapeDataString(name), cancel).ConfigureAwait(false);
            if (IconifyJson.Text(data, "prefix") != prefix) throw new CatalogFailure("api_error", "Unexpected source collection.");
            source = CanonicalSource(data, name);
            if (IconifyJson.Hash(source) != fingerprint) throw new CatalogFailure("license_unverified", "Source changed since review.");
            cancel.ThrowIfCancellationRequested(); CacheSource(fingerprint, source);
        }
        if (IconifyJson.Hash(source) != fingerprint) throw new CatalogFailure("license_unverified", "Cached source fingerprint mismatch.");
        cancel.ThrowIfCancellationRequested();
        Interlocked.Increment(ref fullMasterBuilds);
        var glyph = IconifySvgMaster.Prepare(Svg(source));
        if (glyph.Mode == "monochrome") glyph = glyph with { BuiltinKind = Builtin(id) };
        var metadata = new JsonObject { ["icon_id"] = id, ["collection"] = entry["name"]!.DeepClone(), ["collection_id"] = prefix,
            ["author"] = entry["author"]!.DeepClone(), ["license"] = entry["license"]!.DeepClone(), ["license_text"] = entry["license_text"]!.DeepClone(),
            ["notices"] = entry["notices"]?.DeepClone() ?? new JsonArray(), ["provenance"] = entry["provenance"]?.DeepClone() ?? new JsonObject(),
            ["current_policy"] = entry["current_policy"]?.DeepClone() ?? new JsonObject(), ["source_url"] = "https://icon-sets.iconify.design/" + prefix + "/" + name + "/",
            ["source_hash"] = fingerprint, ["renderer_revision"] = "direct2d-static-centre-v3", ["renderer_implementation"] = "SkiaSharp static centre normalization",
            ["iconify_revision"] = registry!["iconify_revision"]?.DeepClone(), ["acquired_utc"] = DateTimeOffset.UtcNow.ToString("O"), ["color_mode"] = glyph.Mode,
            ["modifications"] = "Static SVG validated, scaled and rasterized with SkiaSharp; authored colors preserved; currentColor follows the taskbar theme. Iconify may have optimized the original SVG.",
            ["png_sha256"] = Convert.ToHexStringLower(SHA256.HashData(glyph.MasterPng)), ["asset_revision"] = "iconify-selection-v2" };
        metadata["selection_key"] = IconifyJson.Hash(new JsonArray("iconify-selection-v2", id, "direct2d-static-centre-v3", fingerprint, entry["name"]!.DeepClone(), entry["author"]!.DeepClone(), entry["license"]!.DeepClone(), entry["license_text"]!.DeepClone(), metadata["notices"]!.DeepClone(), metadata["provenance"]!.DeepClone(), metadata["current_policy"]!.DeepClone()));
        var sealedMetadata = (JsonObject)metadata.DeepClone(); sealedMetadata.Remove("acquired_utc");
        string assetId = IconifyJson.Hash(new JsonArray("iconify-selection-v2", sealedMetadata)); metadata["asset_id"] = assetId;
        var value = new Prepared(id, assetId, metadata, source, glyph); prepared.Add(id, value); preparedOrder.Enqueue(id); if (preparedOrder.Count > 4) prepared.Remove(preparedOrder.Dequeue()); return value;
    }
    private JsonObject? CachedSource(string fingerprint)
    {
        string cache = Path.Combine(profile, "iconify", "sources", fingerprint + ".json");
        try { var value = ReadJson(cache, MaxResponse); if (IconifyJson.Hash(value) == fingerprint) return value; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or CatalogFailure) { }
        string[] ids; lock (sync) ids = selected;
        foreach (string asset in ids)
        {
            try { var value = ReadJson(Path.Combine(profile, "iconify", "assets", asset, "source.json"), MaxResponse); if (IconifyJson.Hash(value) == fingerprint) return value; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or CatalogFailure) { }
        }
        return null;
    }
    private void CacheSource(string hash, JsonObject source, bool prune = true)
    {
        sources[hash] = source; sourceOrder.Enqueue(hash); while (sourceOrder.Count > 8) sources.Remove(sourceOrder.Dequeue());
        try
        {
            string root = Path.Combine(profile, "iconify", "sources"); Safe(root); Directory.CreateDirectory(root); Safe(root);
            string dest = Path.Combine(root, hash + ".json"); if (!File.Exists(dest)) AtomicFile(dest, IconifyJson.Bytes(source));
            if(prune)PruneSourceFiles(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    private static void PruneSourceFiles(string root)
    {
        var files=new DirectoryInfo(root).EnumerateFiles("*.json").Where(f=>IconifyJson.Digest(Path.GetFileNameWithoutExtension(f.Name))&&(f.Attributes&FileAttributes.ReparsePoint)==0).OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
        long bytes=0;for(int i=0;i<files.Length;i++){bytes+=files[i].Length;if(i>=256||bytes>64L*1024*1024){Safe(files[i].FullName);File.Delete(files[i].FullName);}}
    }
    private void Persist(Prepared value)
    {
        string root = Path.Combine(profile, "iconify", "assets"), dest = Path.Combine(root, value.AssetId); Safe(root); Directory.CreateDirectory(root); Safe(root);
        if (Directory.Exists(dest)) { if (VerifiedPreviewGlyph.Load(profile, value.AssetId, catalogRoot) is null) throw new CatalogFailure("cache_error", "Existing selected asset is invalid."); return; }
        string temp = Path.Combine(root, ".selection-" + Guid.NewGuid().ToString("N")); Safe(temp); Directory.CreateDirectory(temp);
        try
        {
            File.WriteAllBytes(Path.Combine(temp, "source.json"), IconifyJson.Bytes(value.Source)); File.WriteAllBytes(Path.Combine(temp, "glyph.png"), value.Glyph.MasterPng); File.WriteAllBytes(Path.Combine(temp, "metadata.json"), IconifyJson.Bytes(value.Metadata));
            Safe(temp); Safe(dest); Directory.Move(temp, dest);
            if (VerifiedPreviewGlyph.Load(profile, value.AssetId, catalogRoot) is null) throw new CatalogFailure("cache_error", "Selected asset failed verification.");
        }
        finally
        {
            if (Directory.Exists(temp)) { Safe(temp); foreach (string file in new[] { "source.json", "glyph.png", "metadata.json" }) { string path = Path.Combine(temp, file); Safe(path); if (File.Exists(path)) File.Delete(path); } Directory.Delete(temp); }
        }
    }
    private JsonArray Licenses()
    {
        string[] ids; lock (sync) ids = selected;
        var groups = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            if (VerifiedPreviewGlyph.Load(profile, id, catalogRoot) is null) continue;
            var metadata = ReadJson(Path.Combine(profile, "iconify", "assets", id, "metadata.json"), MaxResponse); string key = IconifyJson.Text(metadata, "collection_id") + "\n" + IconifyJson.Text(metadata, "license_text"); var row = Attribution(metadata);
            if (groups.TryGetValue(key, out var old)) { old["id"] = IconifyJson.Text(old, "id") + "\n" + IconifyJson.Text(row, "id"); old["sourceUrl"] = IconifyJson.Text(old, "sourceUrl") + "\n" + IconifyJson.Text(row, "sourceUrl"); } else groups.Add(key, row);
        }
        return new JsonArray(groups.Values.Select(v => (JsonNode)v).ToArray());
    }
    private async Task<JsonObject> Fetch(string path, string query, CancellationToken cancel)
    {
        if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < Volatile.Read(ref retryAfterMilliseconds)) throw new CatalogFailure("rate_limit", "Icon API is backing off.");
        var uri = new Uri("https://api.iconify.design" + path + "?" + query);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel); timeout.CancelAfter(TimeSpan.FromSeconds(8));
            bool held=false;
            try
            {
                await httpLane.WaitAsync(timeout.Token).ConfigureAwait(false);held=true;
                using var request = new HttpRequestMessage(HttpMethod.Get, uri); request.Headers.UserAgent.ParseAdd("HaloBattery/" + HaloBattery.Core.Metadata.ApplicationVersion.Current);
                Interlocked.Increment(ref httpRequests);
                int concurrent=Interlocked.Increment(ref activeHttpRequests);
                int previous;do{previous=Volatile.Read(ref maximumHttpRequests);if(previous>=concurrent)break;}while(Interlocked.CompareExchange(ref maximumHttpRequests,concurrent,previous)!=previous);
                using var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
                if (response.RequestMessage?.RequestUri is { } actual && actual != uri) throw new CatalogFailure("api_error", "Icon API redirects are not accepted.");
                if (response.StatusCode == HttpStatusCode.TooManyRequests) { SetRetryAfter(DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 30, 1, 120)).ToUnixTimeMilliseconds()); throw new CatalogFailure("rate_limit", "Icon API rate limit."); }
                if (!response.IsSuccessStatusCode) { if ((int)response.StatusCode >= 500 && attempt == 0) { await Task.Delay(150, cancel).ConfigureAwait(false); continue; } throw new CatalogFailure("api_error", "Icon API status " + (int)response.StatusCode); }
                if (response.Content.Headers.ContentLength > MaxResponse) throw new CatalogFailure("api_error", "Icon API response exceeds budget.");
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false); using var bytes = new MemoryStream(); byte[] buffer = new byte[16384];
                while (true) { int n = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false); if (n == 0) break; if (bytes.Length + n > MaxResponse) throw new CatalogFailure("api_error", "Icon API response exceeds budget."); bytes.Write(buffer, 0, n); }
                return IconifyJson.Parse(bytes.ToArray());
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { if (attempt != 0) throw new CatalogFailure("offline", "Icon API timed out."); }
            catch (HttpRequestException) { if (attempt != 0) throw new CatalogFailure("offline", "Icon API unavailable."); }
            // Only exceptions inside the HTTP acquisition scope are network failures.
            // Local cache/registry reads retain their separate corruption/error handling.
            catch (IOException) { if (attempt != 0) throw new CatalogFailure("offline", "Icon API response was interrupted."); }
            catch (JsonException) { throw new CatalogFailure("api_error", "Icon API returned malformed JSON."); }
            finally{if(held){Interlocked.Decrement(ref activeHttpRequests);httpLane.Release();}}
        }
        throw new CatalogFailure("offline", "Icon API unavailable.");
    }
    private void SetRetryAfter(long value)
    {long prior;do{prior=Volatile.Read(ref retryAfterMilliseconds);if(prior>=value)return;}while(Interlocked.CompareExchange(ref retryAfterMilliseconds,value,prior)!=prior);}
    private static bool Same(JsonNode? a, JsonNode? b) => a is null ? b is null : b is not null && IconifyJson.Hash(a) == IconifyJson.Hash(b);
    private static JsonObject Attribution(JsonObject m)
    {
        string icon = IconifyJson.Text(m, "icon_id"); string notices = m["notices"] is JsonArray a ? string.Join("\n\n", a.Select(n => n is JsonObject ? string.Join("\n", new[] { "name", "source_url", "text" }.Select(k => IconifyJson.Text(n, k)).Where(s => s.Length > 0)) : n?.ToString() ?? "")) : IconifyJson.Text(m, "notices");
        return new() { ["id"] = icon, ["name"] = icon.Split(':').Last(), ["collection"] = IconifyJson.Text(m, "collection"), ["author"] = IconifyJson.Text(m["author"], "name"), ["license"] = IconifyJson.Text(m["license"], "title", IconifyJson.Text(m["license"], "spdx")), ["licenseUrl"] = IconifyJson.Text(m["license"], "url"), ["sourceUrl"] = IconifyJson.Text(m, "source_url"), ["licenseText"] = IconifyJson.Text(m, "license_text"), ["notices"] = notices + "\n\n" + IconifyJson.Text(m, "modifications") };
    }
    private byte[] Preview(VerifiedPreviewGlyphData glyph, IconRenderOptions state, int size)
    {
        if (size is < 8 or > 192) throw new CatalogFailure("invalid_request", "Invalid preview size.");
        state = state with { Size = 80, RingOnly = false, Percentage = false, Brand = "default", BrandColor = false };
        if (size is 16 or 20 or 24 or 32)
        {
            using var ring = new IconRenderer(); using var renderer = new SelectedIconRenderer(ring); var pixels = renderer.Render(state with { Size = size }, glyph);
            using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul)); System.Runtime.InteropServices.Marshal.Copy(pixels.BgraPremultiplied, 0, bitmap.GetPixels(), pixels.BgraPremultiplied.Length); return Encode(bitmap);
        }
        var session = previewRenderer ??= new SettingsPreviewRenderer(); var frame = session.Render(state, false, glyph.MasterPng, glyph.Mode, glyph.BuiltinKind, glyph.RendererRevision); byte[] png = Convert.FromBase64String(frame.Png);
        if (size == 80) return png;
        using var source = SKBitmap.Decode(png); using var target = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul)); using (var c = new SKCanvas(target)) { c.Clear(SKColors.Transparent); c.DrawBitmap(source, new SKRect(0, 0, size, size), new SKSamplingOptions(SKCubicResampler.Mitchell)); } return Encode(target);
    }
    private static byte[] Encode(SKBitmap bitmap) { using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray(); }
    // Review anchors bind exact compressed file bytes, not decompressed JSON.
    // Decompress from the same verified immutable byte snapshot to avoid TOCTOU.
    private static byte[] ReadVerifiedGzip(string path, string expectedHash, int maximumExpanded)
    {
        byte[] compressed = Read(path, 8 * 1024 * 1024, false);
        if (Convert.ToHexStringLower(SHA256.HashData(compressed)) != expectedHash)
            throw new CatalogFailure("license_unverified", "Reviewed catalogue fingerprint mismatch.");
        using var input = new MemoryStream(compressed, false); using var gzip = new GZipStream(input, CompressionMode.Decompress); using var output = new MemoryStream(); byte[] buffer = new byte[16384];
        while (true) { int n = gzip.Read(buffer, 0, buffer.Length); if (n == 0) break; if (output.Length + n > maximumExpanded) throw new CatalogFailure("license_unverified", "Reviewed catalogue expansion exceeds budget."); output.Write(buffer, 0, n); }
        return output.ToArray();
    }
    private static JsonObject ReadJson(string path, int maximum, bool gzip = false) => IconifyJson.Parse(Read(path, maximum, gzip));
    private static byte[] Read(string path, int maximum, bool gzip)
    {
        Safe(path); using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); if (file.Length > maximum) throw new CatalogFailure("cache_error", "File exceeds budget.");
        using Stream stream = gzip ? new GZipStream(file, CompressionMode.Decompress) : file; using var output = new MemoryStream(); byte[] b = new byte[16384];
        while (true) { int n = stream.Read(b, 0, b.Length); if (n == 0) break; if (output.Length + n > maximum) throw new CatalogFailure("cache_error", "Decompressed data exceeds budget."); output.Write(b, 0, n); } return output.ToArray();
    }
    private static void Safe(string path)
    {
        string full = Path.GetFullPath(path); for (string? p = full; p is not null; p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new IOException("Redirected Iconify paths are not accepted.");
    }
    private static void AtomicFile(string path, byte[] bytes)
    {
        Safe(path); string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); Safe(path); File.Move(temp, path, false); } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static string? Builtin(string icon) => icon switch
    { "lucide:headphones" => "headset", "lucide:mouse" => "mouse", "lucide:keyboard" => "keyboard", "lucide:gamepad-2" => "gamepad", "lucide:bluetooth" => "bluetooth", "lucide:mic" => "microphone", "lucide:speaker" => "speaker", "lucide:webcam" => "webcam", "lucide:heart-pulse" => "health", "lucide:house" => "smart_home", "lucide:watch" => "watch", "lucide:radar" => "tracker", "lucide:tv-minimal" => "display", "lucide:smartphone" => "phone", _ => null };
    internal static JsonObject CanonicalSource(JsonObject data, string name)
    {
        var icons = data["icons"] as JsonObject ?? throw new CatalogFailure("api_error", "Missing icons."); if (data.ContainsKey("aliases") && data["aliases"] is not JsonObject) throw new CatalogFailure("api_error", "Invalid aliases."); var aliases = data["aliases"] as JsonObject ?? new(); if (icons.Count + aliases.Count > 60000) throw new CatalogFailure("api_error", "Alias budget.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        JsonObject Resolve(string key)
        {
            if (!seen.Add(key) || seen.Count > 32) throw new CatalogFailure("api_error", "Cyclic aliases.");
            if (icons[key] is JsonObject icon) return (JsonObject)icon.DeepClone();
            var child = aliases[key] as JsonObject ?? throw new CatalogFailure("api_error", "Missing icon."); var result = Resolve(IconifyJson.Text(child, "parent"));
            bool h = Boolean(result, "hFlip"), v = Boolean(result, "vFlip"); int turn = Rotation(result);
            foreach (var p in child) result[p.Key] = p.Value?.DeepClone(); result["hFlip"] = h != Boolean(child, "hFlip"); result["vFlip"] = v != Boolean(child, "vFlip"); result["rotate"] = (turn + Rotation(child)) % 4; return result;
        }
        var raw = Resolve(name); string body = IconifyJson.Text(raw, "body"); if (body.Length == 0 || Encoding.UTF8.GetByteCount(body) > 262144) throw new CatalogFailure("api_error", "Invalid body.");
        var output = new JsonObject { ["body"] = body };
        foreach (var (key, fallback) in new[] { ("width", 16), ("height", 16), ("left", 0), ("top", 0) })
        { JsonNode? input = raw.TryGetPropertyValue(key, out var own) ? own : data[key]; if ((raw.ContainsKey(key) || data.ContainsKey(key)) && input is null) throw new CatalogFailure("api_error", "Null dimension."); double n = IconifyJson.Number(input, fallback); if (Math.Abs(n) > 65536 || (key is "width" or "height") && n <= 0) throw new CatalogFailure("api_error", "Invalid dimensions."); output[key] = IconifyJson.Numeric(n); }
        output["hFlip"] = Boolean(raw, "hFlip"); output["vFlip"] = Boolean(raw, "vFlip"); output["rotate"] = Rotation(raw); return output;
    }
    private static bool Boolean(JsonObject value, string key)
    { if (!value.ContainsKey(key)) return false; return value[key] is JsonValue v && v.TryGetValue<bool>(out bool b) ? b : throw new CatalogFailure("api_error", "Invalid flip."); }
    private static int Rotation(JsonObject value)
    { if (!value.ContainsKey("rotate")) return 0; if (value["rotate"] is not JsonValue v || !v.TryGetValue<int>(out int n)) throw new CatalogFailure("api_error", "Invalid rotation."); return (n % 4 + 4) % 4; }
    private static string Svg(JsonObject icon)
    {
        double w = IconifyJson.Number(icon["width"], 16), h = IconifyJson.Number(icon["height"], 16), left = IconifyJson.Number(icon["left"], 0), top = IconifyJson.Number(icon["top"], 0);
        string body = IconifyJson.Text(icon, "body"); if (left != 0 || top != 0) body = FormattableString.Invariant($"<g transform=\"translate({-left} {-top})\">{body}</g>");
        if (Boolean(icon, "hFlip")) body = FormattableString.Invariant($"<g transform=\"translate({w} 0) scale(-1 1)\">{body}</g>");
        if (Boolean(icon, "vFlip")) body = FormattableString.Invariant($"<g transform=\"translate(0 {h}) scale(1 -1)\">{body}</g>");
        int rotation = Rotation(icon); if (rotation == 1) body = FormattableString.Invariant($"<g transform=\"translate({h} 0) rotate(90)\">{body}</g>"); else if (rotation == 2) body = FormattableString.Invariant($"<g transform=\"translate({w} {h}) rotate(180)\">{body}</g>"); else if (rotation == 3) body = FormattableString.Invariant($"<g transform=\"translate(0 {w}) rotate(270)\">{body}</g>");
        if (rotation % 2 != 0) (w, h) = (h, w); return FormattableString.Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} {h}\" width=\"{w}\" height=\"{h}\">{body}</svg>");
    }
    /// <summary>Release browsing RAM when Settings is hidden, retaining the reusable service
    /// and immutable selections. Accepted apply/restore operations are not cancelled.</summary>
    public Task SuspendAsync()
    {
        lock (sync)
        {
            if (disposed) return disposal;
            Task previous = suspension;
            Task[] admitted = activeJobs.ToArray();
            var browse = browsing; browsing = null;
            // Publish the barrier before another request can be admitted. Everything,
            // including cancellation callbacks and cache clearing, runs off the caller UI.
            suspension = Task.Run(async () =>
            {
                CancelBrowse(browse);
                await ClearCachesAfterAsync(previous, admitted).ConfigureAwait(false);
            });
            return suspension;
        }
    }
    private static void CancelBrowse(CancellationTokenSource? browse)
    {
        try { browse?.Cancel(); }
        catch (ObjectDisposedException) { } // Its worker finished before this suspension ran.
        catch (AggregateException error) { System.Diagnostics.Debug.WriteLine(error); }
    }
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true; lifetime.Cancel(); browsing = null; selected = [];
            Task previous = suspension;
            Task[] admitted = activeJobs.ToArray();
            disposal = Task.Run(async () =>
            {
                try { await ClearCachesAfterAsync(previous, admitted).ConfigureAwait(false); }
                finally { lifetime.Dispose(); }
            });
        }
        if (ownsHttp) http.Dispose();
    }
    private async Task ClearCachesAfterAsync(Task previous, Task[] admitted)
    {
        // Include admitted jobs, not just the current lane owner: an accepted apply
        // may still be waiting for its Task.Run to start. New jobs wait on suspension.
        await Task.WhenAll(admitted.Prepend(previous)).ConfigureAwait(false);
        await lane.WaitAsync().ConfigureAwait(false);
        try
        {
            previewRenderer?.Dispose(); previewRenderer = null;
            registry = null; indexes.Clear(); indexOrder.Clear();
            prepared.Clear(); preparedOrder.Clear(); sources.Clear(); sourceOrder.Clear(); checkedCollections.Clear();
            searchPlans.Clear();searchPlanOrder.Clear();searchPlanBytes=0;thumbnailRows.Clear();thumbnailOrder.Clear();thumbnailBytes=0;
        }
        finally { lane.Release(); }
    }
}
