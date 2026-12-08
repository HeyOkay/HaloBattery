using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HaloBattery.Tests.Golden;

public sealed record GoldenObservation(JsonElement Record)
{
    public string Provider => Record.GetProperty("provider").GetString()!;
    public string Callable => Record.GetProperty("callable").GetString()!;
    public string Test => Record.GetProperty("test").GetString()!;
    public string Identity => Provider + "." + Callable + " from " + Test;
    public JsonElement Inputs => Record.GetProperty("input").GetProperty("values");
    public JsonElement Expected => Record.GetProperty("expected");
}

/// <summary>Strict corpus structure and source provenance, independent of adapter availability.</summary>
public sealed class GoldenCorpus
{
    private const string FrozenProvenanceSha256 = "de8bf63b6b1c667e005f92f4ec21ab42715c90e978791a1de8c9696e596ea7e7";
    public IReadOnlyList<GoldenObservation> Observations { get; }
    public IReadOnlyDictionary<string, int> ProviderCounts { get; }
    public string IndexSha256 { get; }
    public int TestSourceCount { get; }

    private GoldenCorpus(List<GoldenObservation> observations, Dictionary<string, int> counts, string indexSha256, int testSourceCount)
    {
        Observations = observations;
        ProviderCounts = counts;
        IndexSha256 = indexSha256;
        TestSourceCount = testSourceCount;
    }

    public static GoldenCorpus Load(string goldenDirectory, string sourceRepository)
        // Keep the historical signature for existing callers. No repository Python
        // file is consulted: provenance and exact vector bytes are frozen inputs.
        => LoadWithProvenance(goldenDirectory, Path.Combine(AppContext.BaseDirectory, "Fixtures", "golden-provenance.json"), FrozenProvenanceSha256);

    internal static GoldenCorpus LoadWithProvenance(string goldenDirectory, string provenancePath, string expectedProvenanceSha256)
    {
        if (Hash(provenancePath) != expectedProvenanceSha256)
            throw new InvalidDataException("Frozen provenance manifest SHA-256 mismatch: " + provenancePath);
        using var provenanceDocument = JsonDocument.Parse(File.ReadAllBytes(provenancePath));
        var provenance = provenanceDocument.RootElement;
        if (provenance.GetProperty("schema_version").GetInt32() != 1)
            throw new InvalidDataException("Unknown frozen provenance schema.");
        var indexPath = Path.Combine(goldenDirectory, "index.json");
        var frozenFiles = provenance.GetProperty("golden_files");
        foreach (var file in frozenFiles.EnumerateObject())
        {
            var path = Path.Combine(goldenDirectory, SafeFileName(file.Name));
            if (Hash(path) != file.Value.GetString())
                throw new InvalidDataException("Frozen golden JSON SHA-256 mismatch: " + path);
        }
        using var indexDocument = JsonDocument.Parse(File.ReadAllBytes(indexPath));
        var index = indexDocument.RootElement;
        if (index.GetProperty("schema_version").GetInt32() != 1 || index.GetProperty("test_framework").GetString() != "unittest")
        {
            throw new InvalidDataException("Unknown golden index schema/framework.");
        }

        if (index.GetProperty("tests_errors").GetInt32() != 0 || index.GetProperty("tests_failed").GetInt32() != 0)
        {
            throw new InvalidDataException("Golden extraction did not complete successfully.");
        }

        var counts = index.GetProperty("provider_counts").EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetInt32());
        var expectedNames = counts.Keys.Select(provider => provider + ".json").Append("index.json").ToHashSet(StringComparer.Ordinal);
        var actualNames = Directory.GetFiles(goldenDirectory, "*.json").Select(path => Path.GetFileName(path) ?? throw new InvalidDataException("A golden path has no file name.")).ToHashSet(StringComparer.Ordinal);
        if (!expectedNames.SetEquals(actualNames))
        {
            throw new InvalidDataException("Golden JSON files differ from the index.");
        }
        if (!expectedNames.SetEquals(frozenFiles.EnumerateObject().Select(file => file.Name)))
            throw new InvalidDataException("Golden JSON files differ from frozen provenance.");
        var frozenProviders = provenance.GetProperty("provider_source_sha256");
        if (!counts.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(frozenProviders.EnumerateObject().Select(source => source.Name)))
            throw new InvalidDataException("Provider source metadata differs from frozen provenance.");

        var testSources = index.GetProperty("test_source_sha256").EnumerateObject().ToArray();
        var frozenTests = provenance.GetProperty("test_source_sha256");
        if (!testSources.Select(source => source.Name).ToHashSet(StringComparer.Ordinal).SetEquals(frozenTests.EnumerateObject().Select(source => source.Name)))
            throw new InvalidDataException("Test source metadata differs from frozen provenance.");
        foreach (var source in testSources)
        {
            VerifySourceMetadata("tests/" + SafeFileName(source.Name), source.Value.GetString()!, frozenTests.GetProperty(source.Name).GetString()!);
        }

        var observations = new List<GoldenObservation>();
        foreach (var (provider, count) in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!Regex.IsMatch(provider, "^[a-z0-9_]+$"))
            {
                throw new InvalidDataException("Unsafe provider name in index.");
            }

            using var providerDocument = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(goldenDirectory, provider + ".json")));
            var document = providerDocument.RootElement;
            GoldenValues.RequireKeys(document, "provider", "schema_version", "source_sha256", "vectors");
            if (document.GetProperty("provider").GetString() != provider || document.GetProperty("schema_version").GetInt32() != 1)
            {
                throw new InvalidDataException("Provider file identity mismatch.");
            }

            VerifySourceMetadata("providers/" + provider + ".py", document.GetProperty("source_sha256").GetString()!, frozenProviders.GetProperty(provider).GetString()!);
            var vectors = document.GetProperty("vectors");
            if (vectors.GetArrayLength() != count)
            {
                throw new InvalidDataException("Provider count mismatch: " + provider);
            }

            foreach (var vector in vectors.EnumerateArray())
            {
                ValidateObservation(vector, provider);
                observations.Add(new(vector.Clone()));
            }
        }

        if (observations.Count != index.GetProperty("vector_count").GetInt32())
        {
            throw new InvalidDataException("Total golden count mismatch.");
        }
        if (observations.Count != provenance.GetProperty("vector_count").GetInt32())
            throw new InvalidDataException("Total golden count differs from frozen provenance.");

        return new(observations, counts, Hash(indexPath), testSources.Length);
    }

    public static void ValidateObservation(JsonElement vector, string provider)
    {
        GoldenValues.RequireKeys(vector, "callable", "enumeration", "expected", "input", "observability", "provider", "replay", "scope", "test", "transport");
        if (vector.GetProperty("provider").GetString() != provider || vector.GetProperty("replay").GetString() != "python-test-context" || vector.GetProperty("scope").GetString() is not ("nested-helper" or "test-boundary"))
        {
            throw new InvalidDataException("Invalid observation identity/scope.");
        }

        foreach (var key in new[]
        {
            "callable",
            "test"

        }

        )
        {
            if (string.IsNullOrWhiteSpace(vector.GetProperty(key).GetString()))
            {
                throw new InvalidDataException("Missing observation " + key);
            }
        }

        ValidateArguments(vector.GetProperty("input"));
        ValidateOutcome(vector.GetProperty("expected"), "return");
        if (vector.GetProperty("enumeration").ValueKind != JsonValueKind.Array || vector.GetProperty("observability").ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Invalid observation context.");
        }

        var transport = vector.GetProperty("transport");
        if (transport.ValueKind != JsonValueKind.Array || transport.GetArrayLength() > 512)
        {
            throw new InvalidDataException("Invalid transport event count.");
        }

        foreach (var step in transport.EnumerateArray())
        {
            var outcome = step.TryGetProperty("result", out _) ? "result" : "raises";
            GoldenValues.RequireKeys(step, "arguments", "operation", outcome);
            if (step.GetProperty("operation").GetString() is not ("open_path" or "open" or "write" or "read" or "read_timeout" or "send_feature_report" or "get_feature_report" or "set_nonblocking" or "close" or "ctrl_transfer"))
            {
                throw new InvalidDataException("Unknown recorded transport operation.");
            }

            ValidateArguments(step.GetProperty("arguments"));
            if (outcome == "raises" && step.GetProperty("raises").ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("Invalid recorded exception.");
            }
        }

        GoldenValues.Validate(vector);
    }

    private static void ValidateArguments(JsonElement arguments)
    {
        if (arguments.TryGetProperty("values", out var values))
        {
            GoldenValues.RequireKeys(arguments, "values", "unsupported");
            if (values.ValueKind != JsonValueKind.Object || arguments.GetProperty("unsupported").ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("Invalid named argument encoding.");
            }
        }
        else
        {
            GoldenValues.RequireKeys(arguments, "args", "kwargs");
        }
    }

    private static void ValidateOutcome(JsonElement expected, string successKey)
    {
        if (expected.TryGetProperty(successKey, out _))
        {
            GoldenValues.RequireKeys(expected, successKey);
        }
        else
        {
            GoldenValues.RequireKeys(expected, "raises");
            if (string.IsNullOrEmpty(expected.GetProperty("raises").GetString()))
            {
                throw new InvalidDataException("Missing exception type.");
            }
        }
    }

    private static string SafeFileName(string name)
    {
        if (Path.GetFileName(name) != name || name.Contains('/') || name.Contains('\\'))
        {
            throw new InvalidDataException("Unsafe source filename.");
        }

        return name;
    }

    private static void VerifySourceMetadata(string historicalName, string actual, string expected)
    {
        if (!Regex.IsMatch(expected, "^[0-9a-f]{64}$") || actual != expected)
        {
            throw new InvalidDataException("Frozen source SHA-256 mismatch: " + historicalName);
        }
    }

    /// <summary>
    /// Phase 0 recorded raw Python-source hashes before Git checkout EOL conversion.
    /// Accept only raw bytes or UTF-8 LF/CRLF variants. This does not apply to golden
    /// JSON, HID payloads, encodings, whitespace, final-newline presence or source logic.
    /// </summary>
    internal static bool SourceMatches(ReadOnlySpan<byte> source, string expected)
    {
        if (expected.Length != 64 || !Regex.IsMatch(expected, "^[0-9a-f]{64}$"))
        {
            return false;
        }
        string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (Digest(source) == expected)
        {
            return true;
        }

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        string text;
        try
        {
            text = utf8.GetString(source);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        // A lone CR is not an allowed LF/CRLF checkout conversion. Reject it in
        // fallback mode instead of accidentally hiding an inserted source byte.
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r' && (index + 1 == text.Length || text[index + 1] != '\n'))
            {
                return false;
            }
        }
        var canonicalLf = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (Digest(utf8.GetBytes(canonicalLf)) == expected)
        {
            return true;
        }
        var canonicalCrlf = canonicalLf.Replace("\n", "\r\n", StringComparison.Ordinal);
        return Digest(utf8.GetBytes(canonicalCrlf)) == expected;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
