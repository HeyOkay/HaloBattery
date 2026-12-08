using System.Diagnostics;
using System.Text.Json.Nodes;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class StatusFileWriterRetryTests
{
    [Fact]
    public async Task SharedReaderReleasedDuringRetryAllowsAtomicStatusReplacement()
    {
        using var scratch = new StatusScratch();
        File.WriteAllText(scratch.StatusPath, "{\"generation\":1}");
        using var reader = new FileStream(scratch.StatusPath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        bool replacementBlockedBySharedReader = SharedReaderBlocksReplacement(scratch.StatusPath);
        var writer = new StatusFileWriter(scratch.StatusPath);
        Task<bool> write = Task.Run(() => writer.Write(new JsonObject { ["generation"] = 2 }));
        try
        {
            // Observe the actual flushed-temp/replace path, rather than releasing
            // the reader before the background writer has even been scheduled.
            Assert.True(SpinWait.SpinUntil(() => File.Exists(scratch.StatusPath + ".tmp") || write.IsCompleted,
                TimeSpan.FromSeconds(5)), "Status writer did not reach atomic replacement.");
            if (replacementBlockedBySharedReader)
            {
                // Give an unprotected first Move time to fail before releasing
                // the handle. Releasing immediately at temp creation could let
                // the old implementation pass without attempting replacement.
                Thread.Sleep(40);
                Assert.False(write.IsFaulted, "Atomic replacement failed instead of retrying the short shared reader.");
            }
            if (!write.IsCompleted)
            {
                reader.Dispose();
            }
            Assert.True(await write.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(2, JsonNode.Parse(File.ReadAllText(scratch.StatusPath))!["generation"]!.GetValue<int>());
            Assert.False(File.Exists(scratch.StatusPath + ".tmp"));
        }
        finally
        {
            reader.Dispose();
            // Never leave a worker using the test directory after a failed assertion.
            try { await write.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool SharedReaderBlocksReplacement(string path)
    {
        string probe = path + ".sharing-probe";
        File.WriteAllText(probe, "{\"generation\":1}");
        try
        {
            // Some Windows/filesystem versions permit delete-shared replacement.
            // Keep the regression portable while explicitly proving contention
            // on the NTFS configuration that produced the real soak failure.
            File.Move(probe, path, overwrite: true);
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        finally
        {
            if (File.Exists(probe)) File.Delete(probe);
        }
    }

    [Fact]
    public void PersistentReaderExhaustsBoundedRetryPreservesOldStatusAndRemovesTemporaryFile()
    {
        using var scratch = new StatusScratch();
        const string previous = "{\"generation\":1}";
        File.WriteAllText(scratch.StatusPath, previous);
        // Denying delete deterministically exercises exhaustion on Windows even
        // where a delete-shared reader can be atomically replaced successfully.
        using var reader = new FileStream(scratch.StatusPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var writer = new StatusFileWriter(scratch.StatusPath);
        var elapsed = Stopwatch.StartNew();
        Exception? error = Record.Exception(() => writer.Write(new JsonObject { ["generation"] = 2 }));
        elapsed.Stop();
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString() ?? "Replacement unexpectedly succeeded.");
        // Sleep wake-up precision varies with the Windows timer period.
        Assert.True(elapsed.Elapsed >= TimeSpan.FromMilliseconds(180), "Replacement did not perform the bounded retry waits.");
        Assert.Equal(previous, File.ReadAllText(scratch.StatusPath));
        Assert.False(File.Exists(scratch.StatusPath + ".tmp"));
        reader.Dispose();
        // A caught/nonfatal write failure must not poison future publications.
        Assert.True(writer.Write(new JsonObject { ["generation"] = 3 }));
        Assert.Equal(3, JsonNode.Parse(File.ReadAllText(scratch.StatusPath))!["generation"]!.GetValue<int>());
    }

    private sealed class StatusScratch : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "HaloBattery-status-retry-" + Guid.NewGuid().ToString("N"));
        public string StatusPath => Path.Combine(directory, "status.json");
        public StatusScratch() => Directory.CreateDirectory(directory);
        public void Dispose() => Directory.Delete(directory, recursive: true);
    }
}
