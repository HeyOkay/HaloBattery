using HaloBattery.Core.Config;

namespace HaloBattery.Tests;

public sealed class ProfileResolverTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "halo-profile-tests-" + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(root, "app");
    private string Home => Path.Combine(root, "home");
    private string Roaming => Path.Combine(root, "roaming");

    public ProfileResolverTests() => Directory.CreateDirectory(App);
    public void Dispose() => Directory.Delete(root, recursive: true);
    private ProfileOptions Options => new()
    {
        ExecutableDirectory = App,
        HomeDirectory = Home,
        AppDataDirectory = Roaming,
        WorkingDirectory = root
    };

    private void Marker() => File.WriteAllText(Path.Combine(App, ProfileResolver.PortableMarker), "ignored contents");
    [Fact]
    public void NoMarkerUsesAppDataWithoutProbingOrCreatingProfile()
    {
        var paths = ProfileResolver.Resolve(Options with { WritableProbe = _ => throw new Exception("Unexpected probe") });
        Assert.False(paths.Portable);
        Assert.False(paths.PortableRequested);
        Assert.Equal(Path.Combine(Roaming, "HaloBattery"), paths.DataDirectory);
        Assert.False(Directory.Exists(paths.DataDirectory));
        Assert.Equal(Path.Combine(paths.DataDirectory, "config.json"), paths.ConfigPath);
        Assert.Equal(Path.Combine(paths.DataDirectory, "history.json"), paths.HistoryPath);
        Assert.Equal(Path.Combine(paths.DataDirectory, "diagnostics.txt"), paths.DiagnosticsPath);
        Assert.Equal(Path.Combine(paths.DataDirectory, "status.json"), paths.StatusPath);
        Assert.Equal(Path.Combine(paths.DataDirectory, "halo_battery.log"), paths.LogPath);
        Assert.Equal(Path.Combine(paths.DataDirectory, "settings-window.json"), paths.SettingsWindowPath);
    }

    [Fact]
    public void MarkerFileAndDirectoryBothRequestPortableMode()
    {
        Marker();
        var paths = ProfileResolver.Resolve(Options);
        Assert.True(paths.Portable);
        Assert.Equal(App, paths.DataDirectory);
        Assert.Single(Directory.GetFileSystemEntries(App));
        File.Delete(Path.Combine(App, ProfileResolver.PortableMarker));
        Directory.CreateDirectory(Path.Combine(App, ProfileResolver.PortableMarker));
        Assert.True(ProfileResolver.Resolve(Options).Portable);
    }

    [Fact]
    public void UnwritableMarkerLocationFallsBackWithoutCopyingData()
    {
        Marker();
        File.WriteAllText(Path.Combine(App, "config.json"), "preserve");
        var called = "";
        var paths = ProfileResolver.Resolve(Options with { WritableProbe = path =>
        {
            called = path;
            return false;
        } });
        Assert.Equal(App, called);
        Assert.True(paths.PortableRequested);
        Assert.False(paths.Portable);
        Assert.Equal(Path.Combine(Roaming, "HaloBattery"), paths.DataDirectory);
        Assert.False(Directory.Exists(paths.DataDirectory));
        Assert.Equal("preserve", File.ReadAllText(Path.Combine(App, "config.json")));
    }

    [Fact]
    public void OnlyAbsentAppDataFallsBackToHome()
    {
        Assert.Equal(Path.Combine(Home, "HaloBattery"), ProfileResolver.Resolve(Options with { AppDataDirectory = null }).DataDirectory);
        Assert.Equal(Path.Combine(root, "HaloBattery"), ProfileResolver.Resolve(Options with { AppDataDirectory = "" }).DataDirectory);
    }

    [Fact]
    public void SourceModeUsesInjectedSourceDirectoryInsteadOfHostProcessDirectory()
    {
        var source = Path.Combine(root, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, ProfileResolver.PortableMarker), "");
        var paths = ProfileResolver.Resolve(Options with { IsFrozen = false, SourceDirectory = source });
        Assert.Equal(source, paths.ApplicationDirectory);
        Assert.Equal(source, paths.DataDirectory);
        Assert.Throws<ArgumentException>(() => ProfileResolver.Resolve(Options with { IsFrozen = false }));
    }

    [Fact]
    public void UpdateRunnerUsesExistingTargetForMarkerAndDataPaths()
    {
        var target = Path.Combine(root, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, ProfileResolver.PortableMarker), "");
        var paths = ProfileResolver.Resolve(Options with { Arguments = ["--finish-update", "--app-dir", target] });
        Assert.Equal(target, paths.ApplicationDirectory);
        Assert.Equal(target, paths.DataDirectory);
        Assert.True(paths.Portable);
        var ordinary = ProfileResolver.Resolve(Options with { Arguments = ["--app-dir", target] });
        Assert.Equal(App, ordinary.ApplicationDirectory);
    }

    [Fact]
    public void MalformedUpdateIntentFallsBackSafely()
    {
        foreach (var args in new string[][]
        {
            ["--finish-update"],
            ["--finish-update", "--app-dir"],
            ["--finish-update", "--app-dir", "--next"],
            ["--finish-update", "--app-dir", "missing"],
            ["--finish-update", "--app-dir", "bad\0path"]

        }

        )
        {
            Assert.Equal(App, ProfileResolver.Resolve(Options with { Arguments = args }).ApplicationDirectory);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitProfileKeepsTrayAndSettingsOnSameDirectoryWithoutProbe(bool equalsForm)
    {
        Marker();
        var profile = Path.Combine(root, "explicit");
        var args = equalsForm ? new[]
        {
            "--profile-dir=" + profile
        }

        : new[]
        {
            "--profile-dir",
            profile
        };
        var paths = ProfileResolver.Resolve(Options with { Arguments = args, WritableProbe = _ => throw new Exception("No fallback probe") });
        Assert.Equal(profile, paths.DataDirectory);
        Assert.True(paths.ExplicitProfile);
        Assert.False(paths.Portable);
        Assert.False(Directory.Exists(profile));
        Assert.True(ProfileResolver.Resolve(Options with { Arguments = ["--profile-dir", App] }).Portable);
    }

    [Fact]
    public void InvalidExplicitProfileFailsInsteadOfSilentlySelectingRealProfile()
    {
        foreach (var args in new string[][]
        {
            ["--profile-dir"],
            ["--profile-dir", "--next"],
            ["--profile-dir="],
            ["--profile-dir", "bad\0path"],
            [
                "--profile-dir",
                App,
                "--profile-dir",
                Home
            ]

        }

        )
        {
            Assert.Throws<ArgumentException>(() => ProfileResolver.Resolve(Options with { Arguments = args }));
        }
    }

    [Fact]
    public void ExclusiveProbeCleansUpAndNeverCreatesMissingFolder()
    {
        Assert.True(ProfileResolver.IsWritable(App));
        Assert.Empty(Directory.GetFileSystemEntries(App));
        var missing = Path.Combine(root, "missing");
        Assert.False(ProfileResolver.IsWritable(missing));
        Assert.False(Directory.Exists(missing));
    }
}
