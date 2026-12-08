using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HaloBattery.Core.Updates;

/// <summary>Port of halo/updates.py:146-258,307-390. Bounded HTTPS, authenticated asset digest and safe ZIP extraction.</summary>
public sealed class UpdatePackageClient : IDisposable
{
    public const string Repository = "HeyOkay/HaloBattery";
    public const string ReleasesUrl = "https://github.com/HeyOkay/HaloBattery/releases/latest";
    public const string LatestApi = "https://api.github.com/repos/HeyOkay/HaloBattery/releases/latest";
    public const long MaxArchiveBytes = 512L * 1024 * 1024;
    public const long MaxExtractedBytes = 2L * 1024 * 1024 * 1024;
    private readonly HttpClient http;
    private readonly bool ownsHttp;
    private readonly string current;
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "portable.txt", "config.json", "config.json.bad", "history.json", "status.json", "halo_battery.log",
        "halo_battery.log.1", "diagnostics.txt", "notification_icon.png", "iconify", "settings-window.json",
        ".halobattery-update.json", ".halobattery-stage.json", ".git", ".codex", ".agents", "source", "providers", "halo", "_internal"
    };
    public UpdatePackageClient(string currentVersion, HttpClient? http = null)
    {
        current = currentVersion; ownsHttp = http is null;
        this.http = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    }
    public static void RequireHttps(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException("Update URLs must use HTTPS without credentials.");
    }
    private async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken token)
    {
        for (int hop = 0; hop <= 5; hop++)
        {
            RequireHttps(uri);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("HaloBattery/" + current);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            try
            {
                // The production handler never follows redirects itself. Validate injected-handler final URLs too.
                RequireHttps(response.RequestMessage?.RequestUri ?? uri);
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect or HttpStatusCode.SeeOther)
                {
                    var next = response.Headers.Location ?? throw new InvalidDataException("Update redirect has no location.");
                    uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
                    RequireHttps(uri); response.Dispose(); continue;
                }
                response.EnsureSuccessStatusCode(); return response;
            }
            catch { response.Dispose(); throw; }
        }
        throw new InvalidDataException("Too many update redirects.");
    }
    private async Task<byte[]> ReadBoundedAsync(Uri uri, int maximum, CancellationToken token)
    {
        using var response = await GetAsync(uri, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && (length < 0 || length > maximum)) throw new InvalidDataException("Update response exceeds its budget.");
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream(); var buffer = new byte[16384];
        while (true)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
            int read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            if (output.Length + read > maximum) throw new InvalidDataException("Update response exceeds its budget.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
    public async Task<UpdateReleaseInfo> FetchLatestAsync(CancellationToken token)
    {
        var bytes = await ReadBoundedAsync(new Uri(LatestApi), 2 * 1024 * 1024, token).ConfigureAwait(false);
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
        return ParseRelease(json.RootElement);
    }
    public static UpdateReleaseInfo ParseRelease(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Unexpected update release data.");
        static string Text(JsonElement node, string key) => node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True || root.TryGetProperty("prerelease", out var preview) && preview.ValueKind == JsonValueKind.True)
            throw new InvalidDataException("Stable update API returned a draft or prerelease.");
        string tag = Text(root, "tag_name").Trim();
        if (!UpdateVersionPolicy.TryParse(tag, out _)) throw new InvalidDataException("Invalid release version.");
        string version = tag.StartsWith('v') ? tag[1..] : tag;
        var releaseUri = new Uri(Text(root, "html_url") is { Length: > 0 } url ? url : ReleasesUrl); RequireHttps(releaseUri);
        string wanted = "HaloBattery-" + version + ".zip"; Uri? archive = null, checksums = null; long size = 0; string digest = "";
        int found = 0, manifests = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            if (assets.GetArrayLength() > 4096) throw new InvalidDataException("Too many release assets.");
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) continue;
                string name = Text(asset, "name");
                if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                {
                    found++; archive = new Uri(Text(asset, "browser_download_url")); RequireHttps(archive);
                    if (asset.TryGetProperty("size", out var bytes) && (bytes.ValueKind != JsonValueKind.Number || !bytes.TryGetInt64(out size) || size < 0 || size > MaxArchiveBytes)) throw new InvalidDataException("Invalid release archive size.");
                    string raw = Text(asset, "digest");
                    if (raw.Length > 0)
                    {
                        if (!raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || !ValidDigest(raw[7..])) throw new InvalidDataException("Invalid release SHA-256 digest.");
                        digest = raw[7..].ToLowerInvariant();
                    }
                    wanted = name;
                }
                if (name == "SHA256SUMS.txt") { manifests++; checksums = new Uri(Text(asset, "browser_download_url")); RequireHttps(checksums); }
            }
        }
        if (found > 1 || manifests > 1) throw new InvalidDataException("Ambiguous release archive or checksum manifest.");
        return new(version, releaseUri, Text(root, "body"), Text(root, "published_at"), archive, size, wanted, digest, checksums);
    }
    public static bool ValidDigest(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
    public static string ParseChecksumManifest(string text, string archiveName)
    {
        var matches = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            string value = line.TrimEnd('\r'); if (value.Length == 0) continue;
            if (value.Length < 67 || !ValidDigest(value[..64]) || value[64] != ' ' || value[65] is not (' ' or '*')) throw new InvalidDataException("Invalid release SHA-256 manifest.");
            if (value[66..] == archiveName) matches.Add(value[..64].ToLowerInvariant());
        }
        if (matches.Count != 1) throw new InvalidDataException("Checksum manifest must name the exact archive once.");
        return matches[0];
    }
    public async Task<string> DownloadAndExtractAsync(UpdateReleaseInfo release, string attemptDirectory, Action<int> progress, CancellationToken token)
    {
        if(release.ArchiveBytes is < 0 or > MaxArchiveBytes || !UpdateVersionPolicy.TryParse(release.Version,out _))throw new InvalidDataException("Invalid release archive metadata.");
        if (release.ArchiveUri is null) throw new InvalidDataException("This release has no native application archive.");
        string digest = release.Sha256;
        if (digest.Length == 0)
        {
            if (release.ChecksumsUri is null) throw new InvalidDataException("Release archive has no trusted SHA-256 checksum.");
            byte[] manifest = await ReadBoundedAsync(release.ChecksumsUri, 64 * 1024, token).ConfigureAwait(false);
            if (manifest.Any(b => b > 127)) throw new InvalidDataException("Checksum manifest must be ASCII.");
            digest = ParseChecksumManifest(Encoding.ASCII.GetString(manifest), release.ArchiveName);
        }
        if (!ValidDigest(digest)) throw new InvalidDataException("Invalid archive digest.");
        UpdatePathSafety.RequireNoReparse(attemptDirectory);
        Directory.CreateDirectory(attemptDirectory); UpdatePathSafety.RequireNoReparse(attemptDirectory);
        string zip = Path.Combine(attemptDirectory, "release.zip");
        using (var response = await GetAsync(release.ArchiveUri, token).ConfigureAwait(false))
        {
            long declared = response.Content.Headers.ContentLength ?? 0;
            if (declared < 0 || declared > MaxArchiveBytes || release.ArchiveBytes > 0 && declared > 0 && release.ArchiveBytes != declared) throw new InvalidDataException("Archive length does not match release metadata.");
            long total = release.ArchiveBytes > 0 ? release.ArchiveBytes : declared, done = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var output = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            var buffer = new byte[65536]; int last = -1;
            while (true)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(30));
                int read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false); if (read == 0) break;
                done += read;
                if (done > MaxArchiveBytes || total > 0 && done > total) throw new InvalidDataException("Archive exceeds expected size.");
                hash.AppendData(buffer, 0, read); await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                if (total > 0) { int value = (int)Math.Min(99, done * 100 / total); if (value != last) { last = value; progress(value); } }
            }
            await output.FlushAsync(token).ConfigureAwait(false); output.Flush(true);
            if (total > 0 && done != total || !Convert.ToHexString(hash.GetHashAndReset()).Equals(digest, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Downloaded archive length or SHA-256 does not match release.");
        }
        string payload = Path.Combine(attemptDirectory, "payload"); ExtractArchive(zip, payload, token); progress(100); return payload;
    }
    public static bool IsProtectedRelativePath(string relative) => Protected.Contains(relative.Split('/','\\')[0]) || relative.Split('/','\\').Any(s => s.StartsWith(".halobattery-", StringComparison.OrdinalIgnoreCase));
    public static void ExtractArchive(string archivePath, string destination, CancellationToken token = default)
    {
        if (Directory.Exists(destination)) throw new InvalidDataException("Extraction destination must be new.");
        UpdatePathSafety.RequireNoReparse(destination);
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count is 0 or > 30000) throw new InvalidDataException("Invalid archive entry count.");
        var normalized = archive.Entries.Select(e => (Entry: e, Name: e.FullName.Replace('\\','/'))).ToList();
        var exes = normalized.Where(e => !e.Name.EndsWith('/') && e.Name.Split('/')[^1].Equals("HaloBattery.exe",StringComparison.OrdinalIgnoreCase)).ToList();
        if (exes.Count != 1) throw new InvalidDataException("Archive must contain exactly one HaloBattery.exe.");
        string prefix = exes[0].Name[..^"HaloBattery.exe".Length];
        if (prefix is not ("" or "HaloBattery/")) throw new InvalidDataException("Unexpected application archive root.");
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var plan = new List<(ZipArchiveEntry Entry,string Relative)>(); long total = 0;
        foreach (var (entry,name) in normalized)
        {
            token.ThrowIfCancellationRequested();
            if (name == prefix) continue;
            if (!name.StartsWith(prefix,StringComparison.Ordinal)) throw new InvalidDataException("Archive contains files outside application root.");
            string relative = name[prefix.Length..].TrimEnd('/');
            UpdatePathSafety.ValidateRelative(relative);
            if (IsProtectedRelativePath(relative)) throw new InvalidDataException("Archive contains protected user/source files.");
            int mode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (mode is not (0 or 0x8000 or 0x4000) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Archive links are forbidden.");
            if (!targets.Add(relative)) throw new InvalidDataException("Archive contains duplicate case-insensitive paths.");
            total = checked(total + entry.Length);
            if (total > MaxExtractedBytes || entry.Length > MaxArchiveBytes) throw new InvalidDataException("Extracted archive exceeds its budget.");
            if (!name.EndsWith('/')) plan.Add((entry,relative));
        }
        Directory.CreateDirectory(destination);
        foreach (var (entry,relative) in plan)
        {
            token.ThrowIfCancellationRequested(); string target = UpdatePathSafety.Child(destination,relative);
            UpdatePathSafety.RequireNoReparse(target); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open(); using var output = new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            var buffer = new byte[65536]; long done = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested(); int read = input.Read(buffer); if (read == 0) break; done += read;
                if (done > entry.Length) throw new InvalidDataException("Invalid extracted entry length."); output.Write(buffer,0,read);
            }
            if (done != entry.Length) throw new InvalidDataException("Truncated archive entry."); output.Flush(true);
        }
    }
    public void Dispose() { if (ownsHttp) http.Dispose(); }
}

public static class UpdatePathSafety
{
    public static void ValidateRelative(string path)
    {
        if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path) || path.Contains('\\') || path.Contains(':') || path.Contains('\0')) throw new InvalidDataException("Unsafe package path.");
        foreach (string part in path.Split('/'))
        {
            if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Any(c => c < 32 || "<>\"|?*".Contains(c))) throw new InvalidDataException("Unsafe package path component.");
            string stem = part.Split('.')[0];
            if (new[] { "CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9" }.Contains(stem,StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Reserved Windows package filename.");
        }
    }
    public static string Child(string root,string relative)
    {
        ValidateRelative(relative); string fullRoot=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        string target=Path.GetFullPath(Path.Combine(fullRoot,relative.Replace('/',Path.DirectorySeparatorChar)));
        if (!target.StartsWith(fullRoot,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Package path escapes root."); return target;
    }
    public static void RequireNoReparse(string path)
    {
        string? value=Path.GetFullPath(path);
        while (value is not null)
        {
            try { if ((File.GetAttributes(value)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("Update path traverses a reparse point."); }
            catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
            value=Path.GetDirectoryName(value);
        }
    }
}
