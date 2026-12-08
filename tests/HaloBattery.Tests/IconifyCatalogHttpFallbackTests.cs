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

public sealed class IconifyCatalogHttpFallbackTests
{
    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 2)]
    public async Task BrokenRemoteBodyKeepsCachedItemsBeforeAndAfterFailure(bool truncated, int expectedRequests)
    {
        using var f = new Fixture(); using var client = f.Client(truncated);
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var page = await service.RequestAsync(new(1, "search", "dev", "demo:icon", Size: 40), new(65, Size: 80), 20);
        Assert.Null(page["errorCode"]); Assert.True(page["offline"]!.GetValue<bool>()); Assert.True(page["cached"]!.GetValue<bool>());
        Assert.Equal(3, page["total"]!.GetValue<int>()); Assert.Equal(1, page["skipped"]!.GetValue<int>());
        var items = Assert.IsType<JsonArray>(page["items"]);
        Assert.Equal(new[] { "demo:icon-a", "demo:icon-c" }, items.Select(n => n!["id"]!.GetValue<string>()).ToArray());
        foreach (var item in items)
        {
            byte[] png = Convert.FromBase64String(item!["preview"]!.GetValue<string>());
            Assert.Equal(40, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
            Assert.Equal(40, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
        }
        // Metadata succeeds once. A truncated source retries once; malformed JSON fails once.
        // Neither the already-cached first item nor the cached item after failure fetches.
        Assert.Equal(expectedRequests, Volatile.Read(ref f.Requests));
        Assert.False(Directory.Exists(Path.Combine(f.Profile, "iconify", "assets")));
    }

    [Fact]
    public async Task MalformedTrustedLocalRegistryRemainsLocalCorruptionWithoutOfflineMasking()
    {
        using var f = new Fixture(); f.WriteMalformedLocalRegistry(); using var client = f.Client(false);
        using var service = new IconifyCatalogService(f.Profile, f.Catalog, client, f.RegistrySha256);
        var result = await service.RequestAsync(new(2, "search", "dev", "demo:icon"), new(65, Size: 80), 20);
        Assert.Equal("cache_error", result["errorCode"]!.GetValue<string>());
        Assert.False(result["offline"]!.GetValue<bool>()); Assert.Equal(0, Volatile.Read(ref f.Requests));
        Assert.Null(result["items"]);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(send(request)); } }

    // ResponseHeadersRead must observe a real partial body followed by IOException,
    // not an already-buffered fake SendAsync exception.
    private sealed class TruncatedBody : Stream
    {
        private readonly byte[] prefix = Encoding.UTF8.GetBytes("{\"prefix\":\"demo\",\"icons\":");
        private int position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0) return 0;
            if (position == prefix.Length) throw new IOException("Truncated remote body fixture.");
            int count = Math.Min(buffer.Length, prefix.Length - position); prefix.AsSpan(position, count).CopyTo(buffer); position += count; return count;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return ValueTask.FromResult(Read(buffer.Span)); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "HaloBatteryIconifyHttp-" + Guid.NewGuid().ToString("N"));
        private readonly JsonObject entry;
        internal string Profile => Path.Combine(root, "profile");
        internal string Catalog => Path.Combine(root, "catalog");
        internal string RegistrySha256 => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Catalog, "registry.json.gz"))));
        internal int Requests;
        internal Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Catalog, "manifests")); Directory.CreateDirectory(Path.Combine(Profile, "iconify", "sources"));
            var manifest = new JsonObject();
            foreach (var (name, body) in new[]
            {
                ("icon-a", "<circle cx=\"8\" cy=\"8\" r=\"6\" fill=\"currentColor\"/>"),
                ("icon-b", "<rect x=\"2\" y=\"2\" width=\"12\" height=\"12\" fill=\"currentColor\"/>"),
                ("icon-c", "<circle cx=\"8\" cy=\"8\" r=\"3\" fill=\"currentColor\"/>")
            })
            {
                string escaped = JsonEncodedText.Encode(body, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
                string canonical = "{\"body\":\"" + escaped + "\",\"hFlip\":false,\"height\":16,\"left\":0,\"rotate\":0,\"top\":0,\"vFlip\":false,\"width\":16}";
                string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))); manifest[name] = hash;
                if (name != "icon-b") File.WriteAllText(Path.Combine(Profile, "iconify", "sources", hash + ".json"), canonical, new UTF8Encoding(false));
            }
            string manifestPath = Path.Combine(Catalog, "manifests", "demo.json.gz"); Gzip(manifestPath, Encoding.UTF8.GetBytes(manifest.ToJsonString()));
            entry = new JsonObject { ["name"] = "Test Icons", ["author"] = new JsonObject { ["name"] = "Tests" },
                ["license"] = new JsonObject { ["spdx"] = "MIT", ["title"] = "MIT", ["url"] = "https://example.invalid/license" }, ["license_text"] = "Copyright test", ["notices"] = new JsonArray(), ["provenance"] = new JsonObject(), ["current_policy"] = new JsonObject(),
                ["icons_count"] = 3, ["icons_manifest"] = "demo.json.gz", ["icons_sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifestPath))) };
            Gzip(Path.Combine(Catalog, "registry.json.gz"), Encoding.UTF8.GetBytes(new JsonObject { ["schema"] = 1, ["iconify_revision"] = "fixture", ["collections"] = new JsonObject { ["demo"] = entry.DeepClone() } }.ToJsonString()));
        }
        internal HttpClient Client(bool truncated) => new(new Handler(request =>
        {
            Interlocked.Increment(ref Requests); Assert.Equal("https", request.RequestUri!.Scheme); Assert.Equal("api.iconify.design", request.RequestUri.Host);
            if (request.RequestUri.AbsolutePath == "/collections") return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(new JsonObject { ["demo"] = entry.DeepClone() }.ToJsonString(), Encoding.UTF8, "application/json") };
            Assert.Equal("/demo.json", request.RequestUri.AbsolutePath); Assert.Equal("?icons=icon-b", request.RequestUri.Query);
            HttpContent body = truncated ? new StreamContent(new TruncatedBody()) : new StringContent("{", Encoding.UTF8, "application/json");
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = body };
        }));
        internal void WriteMalformedLocalRegistry() => Gzip(Path.Combine(Catalog, "registry.json.gz"), Encoding.UTF8.GetBytes("{"));
        private static void Gzip(string path, byte[] raw) { using var file = File.Create(path); using var gzip = new GZipStream(file, CompressionLevel.SmallestSize); gzip.Write(raw); }
        public void Dispose()
        {
            string full = Path.GetFullPath(root), temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("HaloBatteryIconifyHttp-", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe fixture cleanup.");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }
    }
}
