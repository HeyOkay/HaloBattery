using System.Net;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

/// <summary>
/// Python pre-release #631 (7e2fd0b2) and #634 (449a85f8): tests/test_auto_update_policy.py,
/// tests/test_app_auto_updates.py and tests/test_installer_safety.py. Fake HTTP only; no network.
/// </summary>
public sealed class AutoUpdatePolicyTests
{
    private static JsonObject Cfg() => new() { ["update_check"] = true, ["update_auto"] = true };

    [Fact]
    public void BothFlagsRequireExplicitBooleanOptIn()
    {
        Assert.True(AutoUpdatePolicy.IsDue(Cfg(), "1.19.0", 100));
        foreach (string key in new[] { "update_check", "update_auto" })
        {
            foreach (JsonNode? value in new JsonNode?[] { null, false, 0, 1, "true", new JsonArray(), new JsonObject() })
            {
                var cfg = Cfg(); cfg[key] = value;
                Assert.False(AutoUpdatePolicy.IsDue(cfg, "1.19.0", 100), key + "=" + value?.ToJsonString());
            }
            var missing = Cfg(); missing.Remove(key);
            Assert.False(AutoUpdatePolicy.IsDue(missing, "1.19.0", 100));
        }
        Assert.False(AutoUpdatePolicy.IsDue(null, "1.19.0", 100));
        Assert.False(AutoUpdatePolicy.IsDue(new JsonObject(), "1.19.0", 100));
    }

    [Fact]
    public void TransientFailureIsPersistableAndDueAtThreeHourBoundary()
    {
        var cfg = Cfg();
        AutoUpdatePolicy.Defer(cfg, "1.19.0", 100);
        var record = cfg["update_auto_failure"]!.AsObject();
        Assert.Equal("1.19.0", record["version"]!.GetValue<string>());
        Assert.Equal(10900d, record["retry_at"]!.GetValue<double>());
        Assert.False(record["blocked"]!.GetValue<bool>());
        Assert.False(AutoUpdatePolicy.IsDue(cfg, "1.19.0", 10899));
        Assert.True(AutoUpdatePolicy.IsDue(cfg, "1.19.0", 10900));
        Assert.False(AutoUpdatePolicy.IsDue(cfg, "1.19.0", 0));
        // A persisted record survives a JSON round trip (config.json).
        var reloaded = JsonNode.Parse(cfg.ToJsonString())!.AsObject();
        Assert.True(AutoUpdatePolicy.IsDue(reloaded, "1.19.0", 10900));
    }

    [Fact]
    public void RollbackBlocksEquivalentVersionUntilManualClearOrNewTarget()
    {
        var cfg = Cfg();
        AutoUpdatePolicy.Defer(cfg, "1.19.0", 100, permanent: true);
        Assert.True(cfg["update_auto_failure"]!["blocked"]!.GetValue<bool>());
        foreach (string version in new[] { "1.19.0", "v1.19", "1.18.0" })
            Assert.False(AutoUpdatePolicy.IsDue(cfg, version, 1e9), version);
        Assert.True(AutoUpdatePolicy.IsDue(cfg, "1.20.0", 101));
        cfg.Remove("update_auto_failure");
        Assert.True(AutoUpdatePolicy.IsDue(cfg, "1.19.0", 101));
    }

    public static TheoryData<string> BadRecords() => new()
    {
        "null", "false", "[]", "\"bad\"", "{}", "{\"version\":42}", "{\"version\":\"bad\"}", "{\"version\":\"1.19.0\"}",
        "{\"version\":\"1.19.0\",\"blocked\":0,\"retry_at\":0}", "{\"version\":\"1.19.0\",\"blocked\":false,\"retry_at\":\"0\"}",
        "{\"version\":\"1.19.0\",\"blocked\":false,\"retry_at\":true}", "{\"version\":\"1.19.0\",\"blocked\":false,\"retry_at\":null}",
        "{\"version\":\"1.19.0\",\"blocked\":false,\"retry_at\":-1}", "{\"version\":\"1.19.0\",\"blocked\":false,\"retry_at\":1e400}"
    };

    [Theory]
    [MemberData(nameof(BadRecords))]
    public void BadFailureRecordFailsClosedWithoutMutation(string record)
    {
        var cfg = Cfg(); cfg["update_auto_failure"] = JsonNode.Parse(record);
        string before = cfg.ToJsonString();
        Assert.False(AutoUpdatePolicy.IsDue(cfg, "1.19.0", 100));
        Assert.Equal(before, cfg.ToJsonString());
    }

    [Fact]
    public void NewerTargetReplacesMalformedRecord()
    {
        var cfg = Cfg(); cfg["update_auto_failure"] = new JsonObject { ["version"] = "1.19.0", ["blocked"] = "bad", ["retry_at"] = "bad" };
        Assert.True(AutoUpdatePolicy.IsDue(cfg, "1.20.0", 100));
    }

    [Fact]
    public void InvalidTargetOrClockNeverAdmitsOrRecordsAnAttempt()
    {
        foreach (string? version in new[] { null, "", "pre-1.19.0", new string('9', 5000), "1.19.0-beta" })
        {
            var cfg = Cfg();
            Assert.False(AutoUpdatePolicy.IsDue(cfg, version, 100));
            Assert.Throws<ArgumentException>(() => AutoUpdatePolicy.Defer(cfg, version, 100));
            Assert.False(cfg.ContainsKey("update_auto_failure"));
        }
        foreach (double now in new[] { -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var cfg = Cfg();
            Assert.False(AutoUpdatePolicy.IsDue(cfg, "1.19.0", now));
            Assert.Throws<ArgumentException>(() => AutoUpdatePolicy.Defer(cfg, "1.19.0", now));
            Assert.False(cfg.ContainsKey("update_auto_failure"));
        }
    }

    [Theory]
    [InlineData("1.19.0", "1.18.9", true)]
    [InlineData("v1.19", "1.19.0", false)]
    [InlineData(" 1.19.0.1 ", "1.19", true)]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("99999999999999999999.0", "9.0", true)]
    [InlineData("1.19.0", "pre", false)]
    public void VersionComparisonMatchesPythonIsNewer(string latest, string current, bool newer) =>
        Assert.Equal(newer, AutoUpdatePolicy.IsNewer(latest, current));

    [Theory]
    [InlineData("idle", null, true, "menu.install_update")]
    [InlineData("available", null, false, "menu.download")]
    [InlineData("downloading", 40, true, "menu.downloading")]
    [InlineData("waiting", 100, true, "settings.update_waiting")]
    [InlineData("installing", 100, true, "settings.update_installing")]
    public void UpdateItemTextPrefersWaitingAndInstallingLabels(string status, int? progress, bool installOk, string key) =>
        Assert.Equal(key, UpdateItemText.Key(new("2.1.0", progress, installOk, status, "", null, "")));

    [Fact]
    public void StartupRollbackBlocksTargetAndCompletedAttemptClearsBackoff()
    {
        // Python App.after_update/run_after_update: update_target still newer than the running version.
        var failed = new JsonObject { ["last_version"] = "2.0.0", ["update_from"] = "2.0.0", ["update_target"] = "2.1.0", ["update_check"] = true, ["update_auto"] = true };
        var plan = WhatsNewContent.Plan(true, failed, "2.0.0", now: 1234);
        Assert.Equal("2.1.0", plan.FailedUpdateTarget);
        var record = plan.Settings["update_auto_failure"]!.AsObject();
        Assert.True(record["blocked"]!.GetValue<bool>()); Assert.Equal("2.1.0", record["version"]!.GetValue<string>()); Assert.Equal(1234d, record["retry_at"]!.GetValue<double>());
        Assert.False(AutoUpdatePolicy.IsDue(plan.Settings, "2.1.0", 1e12));
        Assert.True(AutoUpdatePolicy.IsDue(plan.Settings, "2.2.0", 1e12));

        var completed = new JsonObject { ["last_version"] = "2.0.0", ["update_from"] = "2.0.0", ["update_target"] = "2.1.0",
            ["update_auto_failure"] = new JsonObject { ["version"] = "2.1.0", ["retry_at"] = 1, ["blocked"] = false } };
        var after = WhatsNewContent.Plan(true, completed, "2.1.0", now: 1234);
        Assert.Null(after.FailedUpdateTarget); Assert.False(after.Settings.ContainsKey("update_auto_failure"));

        var untouched = new JsonObject { ["last_version"] = "2.0.0", ["update_auto_failure"] = new JsonObject { ["version"] = "2.1.0", ["retry_at"] = 1, ["blocked"] = true } };
        Assert.True(WhatsNewContent.Plan(true, untouched, "2.0.0", now: 1234).Settings.ContainsKey("update_auto_failure"));
    }
}

public sealed class AutomaticUpdateServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("HALOBATTERY_TEST_ROOT") ?? Path.GetTempPath(), "halo-auto-update-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    public AutomaticUpdateServiceTests() => Directory.CreateDirectory(root);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private UpdateRuntimeContext Context(bool allowInstall = true) => new("2.0.0", "stable", Path.Combine(root, "app"), Path.Combine(root, "app", "HaloBattery.exe"), Path.Combine(root, "profile"), Path.Combine(root, "stage"), allowInstall);

    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class FakeInstaller : IUpdateInstaller
    {
        public bool Allowed = true; public bool InstalledBuild = true; public int Launches; public int Probes;
        public UpdateInstallEligibility GetEligibility(UpdateRuntimeContext context) { Probes++; return new(Allowed, Allowed ? "" : InstalledBuild ? "recovery pending" : "Running from source or a non-application executable.", InstalledBuild); }
        public Task<bool> PrepareAndLaunchAsync(UpdateInstallRequest request, CancellationToken token) { token.ThrowIfCancellationRequested(); Launches++; return Task.FromResult(true); }
        public Task CleanupCompletedAsync(UpdateRuntimeContext context, CancellationToken token) => Task.CompletedTask;
    }
    private sealed class Owner
    {
        public readonly List<UpdateCommitIntent> Commits = []; public readonly List<UpdateNotice> Notices = []; public readonly List<Uri> Opened = [];
        public int Exits; public Func<UpdateCommitIntent, bool>? Throw;
        public Func<bool> Ready = () => true; public int ReadyCalls;
        // Models the presentation dispatcher: one readiness step runs at a time, Settings opens on the same
        // "thread" and refuses once the handoff began (NativeApplication.Show).
        public readonly object Dispatcher = new(); public ApplicationUpdateService? Service; public bool SettingsOpen;
        public Action? AfterReadinessStep; public bool SettingsOpenAtLaunch;
        public bool OpenSettings() { lock (Dispatcher) { if (Service!.HandoffActive) return false; SettingsOpen = true; return true; } }
        public UpdateServiceCallbacks Callbacks => new()
        {
            CommitAsync = (intent, token) =>
            {
                token.ThrowIfCancellationRequested();
                lock (Commits) Commits.Add(intent);
                if (Throw?.Invoke(intent) == true) throw new IOException("settings storage unavailable");
                return Task.FromResult(true);
            },
            Notify = notice => { lock (Notices) Notices.Add(notice); }, OpenRelease = Opened.Add, RequestExit = () => { SettingsOpenAtLaunch |= SettingsOpen; Exits++; },
            AutomaticInstallReadyAsync = (admit, _) =>
            {
                bool result;
                lock (Dispatcher) { ReadyCalls++; result = Ready() && !SettingsOpen && admit(); }
                // A later dispatcher item (e.g. a Settings click) may run as soon as this step returns.
                AfterReadinessStep?.Invoke();
                return Task.FromResult(result);
            }
        };
        public JsonNode? Failure() { lock (Commits) return Commits.LastOrDefault(c => c.Kind == "auto-failure")?.Changes[AutoUpdatePolicy.FailureKey]; }
    }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        public int Archives;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal)) Interlocked.Increment(ref Archives);
            var response = send(request); response.RequestMessage ??= request; return Task.FromResult(response);
        }
    }
    private static byte[] Zip()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        { var entry = archive.CreateEntry("HaloBattery/HaloBattery.exe"); using var writer = new StreamWriter(entry.Open()); writer.Write("MZfixture"); }
        return buffer.ToArray();
    }
    private static string Release(byte[] archive, string version = "2.1.0") => new JsonObject
    {
        ["tag_name"] = "v" + version, ["html_url"] = "https://github.com/HeyOkay/HaloBattery/releases/tag/v" + version, ["body"] = "notes", ["published_at"] = "2026-12-06",
        ["assets"] = new JsonArray(new JsonObject { ["name"] = "HaloBattery-" + version + ".zip", ["browser_download_url"] = "https://example.test/release.zip", ["size"] = archive.Length,
            ["digest"] = "sha256:" + Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant() })
    }.ToJsonString();
    private static Handler Http(Func<HttpResponseMessage>? archiveReply = null, Action? onArchive = null)
    {
        byte[] zip = Zip();
        return new Handler(request =>
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release(zip)) };
            onArchive?.Invoke();
            return archiveReply?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) };
        });
    }
    private static UpdatePreferences Auto(JsonNode? failure = null) => new(true, true, HasAutoFailure: failure is not null, AutoFailure: failure);
    private ApplicationUpdateService Service(Owner owner, Handler handler, FakeInstaller installer, UpdatePreferences prefs) =>
        new(new UpdateProcessSecurity(false, _ => true), Context(), owner.Callbacks, prefs, new HttpClient(handler), installer, new FixedClock()) { AutomaticWaitInterval = TimeSpan.FromMilliseconds(5) };

    [Fact]
    public async Task AutomaticWaitsForSettingsOrFullScreenBeforeStartingAndNeverBlocks()
    {
        var owner = new Owner { Ready = () => false }; var handler = Http(); var installer = new FakeInstaller();
        using var service = Service(owner, handler, installer, Auto());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal(0, handler.Archives); Assert.Equal(2, installer.Probes); Assert.Null(owner.Failure());
        Assert.Equal("available", service.Snapshot.Status); Assert.Equal(0, owner.Exits);
        owner.Ready = () => true;
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal(1, handler.Archives); Assert.Equal(1, installer.Launches); Assert.Equal(1, owner.Exits); Assert.Empty(owner.Opened);
    }

    [Fact]
    public async Task SettingsCannotOpenBetweenFinalReadinessAndHandoff()
    {
        // Review finding: readiness was observed on the dispatcher and handoff=true was set later on the thread
        // pool, so a Settings click in between opened Settings and the update then exited the app under it.
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller();
        using var service = Service(owner, handler, installer, Auto()); owner.Service = service;
        bool clicked = false, opened = false;
        owner.AfterReadinessStep = () => { if (owner.ReadyCalls == 3 && !clicked) { clicked = true; opened = owner.OpenSettings(); } };
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.True(clicked);
        // Either Settings was refused because the handoff had begun, or (if it opened) no restart happened.
        Assert.False(opened);
        Assert.False(owner.SettingsOpenAtLaunch);
        Assert.Equal(1, installer.Launches); Assert.Equal(1, owner.Exits);
    }

    [Fact]
    public async Task SettingsOpenAtFinalStepKeepsWaitingWithoutHandoffUntilClosed()
    {
        var owner = new Owner(); var installer = new FakeInstaller();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Settings opens after the download began but before the final step: the final step must refuse.
        var handlerWithClick = Http(onArchive: () => Assert.True(owner.OpenSettings()));
        using var clickService = Service(owner, handlerWithClick, installer, Auto()); owner.Service = clickService;
        clickService.SnapshotChanged += s => { if (s.Status == "waiting" && s.Progress == 100) waiting.TrySetResult(); };
        await clickService.CheckAsync();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(clickService.HandoffActive); Assert.Equal(0, installer.Launches);
        Assert.DoesNotContain(owner.Commits, c => c.Kind == "install");
        lock (owner.Dispatcher) owner.SettingsOpen = false; // Settings closed
        await clickService.AutomaticAttempt.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, installer.Launches); Assert.Equal(1, owner.Exits); Assert.False(owner.SettingsOpenAtLaunch);
    }

    [Fact]
    public async Task ManualCheckDoesNotQueueBehindAWaitingAutomaticAttempt()
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller();
        int calls = 0; bool busy = true; owner.Ready = () => ++calls < 3 || !Volatile.Read(ref busy); // full-screen app after the download
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = Service(owner, handler, installer, Auto());
        service.SnapshotChanged += s => { if (s.Status == "waiting") waiting.TrySetResult(); };
        await service.CheckAsync();
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        int notices; lock (owner.Notices) notices = owner.Notices.Count(n => n.Kind == "update");
        var manual = await service.CheckAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("2.1.0", manual.Version); Assert.NotNull(manual.Release);
        lock (owner.Notices) Assert.Equal(notices + 1, owner.Notices.Count(n => n.Kind == "update"));
        var scheduled = await service.CheckAsync(false).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(scheduled.Release);
        lock (owner.Notices) Assert.Equal(notices + 1, owner.Notices.Count(n => n.Kind == "update"));
        Volatile.Write(ref busy, false);
        await service.AutomaticAttempt.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, installer.Launches);
    }

    [Theory]
    [InlineData(true)]  // QA/demo launch: AllowInstall=false
    [InlineData(false)] // running from source or a foreign executable
    public async Task AutomaticAttemptSkipsNonInstalledRunsWithoutRecordingAFailure(bool launchGuard)
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller { Allowed = false, InstalledBuild = false };
        using var service = new ApplicationUpdateService(new UpdateProcessSecurity(false, _ => true), Context(allowInstall: !launchGuard), owner.Callbacks, Auto(), new HttpClient(handler), installer, new FixedClock()) { AutomaticWaitInterval = TimeSpan.FromMilliseconds(5) };
        await service.CheckAsync(); await service.AutomaticAttempt;
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Null(owner.Failure()); Assert.DoesNotContain(owner.Commits, c => c.Kind == "auto-failure");
        Assert.Equal(0, handler.Archives); Assert.Empty(owner.Opened); Assert.Equal(0, owner.Exits);
        if (launchGuard) Assert.Equal(0, owner.ReadyCalls); // never probes the presentation for an uninstallable launch
        Assert.DoesNotContain(owner.Notices, n => n.Kind == "notification.update_failed");
    }

    [Fact]
    public void EligibilityClassifiesUninstallableRunsSeparatelyFromLocalFailures()
    {
        var installer = new WindowsUpdateInstaller();
        var guarded = installer.GetEligibility(Context(allowInstall: false));
        Assert.False(guarded.Allowed); Assert.False(guarded.InstalledBuild);
        // The test host is not <app>\HaloBattery.exe: a non-application executable.
        var foreign = installer.GetEligibility(Context());
        Assert.False(foreign.Allowed); Assert.False(foreign.InstalledBuild);
    }

    [Fact]
    public async Task ManualRetryPersistsClearingTheAutomaticBlockEvenWhenItEndsEarly()
    {
        var owner = new Owner(); var installer = new FakeInstaller();
        using var cancel = new CancellationTokenSource();
        var handler = Http(onArchive: cancel.Cancel);
        var blocked = AutoUpdatePolicy.CreateFailure("2.1.0", 1, permanent: true);
        using var service = Service(owner, handler, installer, new(true, true, HasAutoFailure: true, AutoFailure: blocked));
        await service.CheckAsync();
        Assert.False(await service.StartUpdateAsync(cancel.Token));
        Assert.Equal(0, installer.Launches); Assert.DoesNotContain(owner.Commits, c => c.Kind == "install");
        var cleared = Assert.Single(owner.Commits, c => c.Kind == "auto-failure-cleared");
        Assert.Equal(new[] { AutoUpdatePolicy.FailureKey }, cleared.RemoveKeys); Assert.Empty(cleared.Changes);
        Assert.Null(owner.Failure());
    }

    [Fact]
    public async Task ReadinessFailureIsTreatedAsBusy()
    {
        var owner = new Owner { Ready = () => throw new InvalidOperationException("presentation gone") }; var handler = Http(); var installer = new FakeInstaller();
        using var service = Service(owner, handler, installer, Auto());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal(0, handler.Archives); Assert.Equal(0, installer.Launches); Assert.Equal(0, owner.Exits);
    }

    [Fact]
    public async Task AutomaticPreflightRefusalBlocksTargetWithoutBrowserOrRepeatedProbes()
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller { Allowed = false };
        using var service = Service(owner, handler, installer, Auto());
        await service.CheckAsync(); await service.AutomaticAttempt;
        int probes = installer.Probes;
        var failure = owner.Failure()!; Assert.True(failure["blocked"]!.GetValue<bool>()); Assert.Equal("2.1.0", failure["version"]!.GetValue<string>());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal(probes + 1, installer.Probes); // only the check's eligibility snapshot, no new attempt
        Assert.Equal(0, handler.Archives); Assert.Empty(owner.Opened); Assert.DoesNotContain(owner.Notices, n => n.Kind == "notification.update_failed");
    }

    [Fact]
    public async Task ManualDownloadOpensReleaseWhenInstallIsUnavailable()
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller { Allowed = false };
        using var service = Service(owner, handler, installer, new(true, false));
        await service.CheckAsync();
        Assert.False(await service.StartUpdateAsync());
        Assert.Single(owner.Opened); Assert.Equal("unavailable", service.Snapshot.Status); Assert.Equal("recovery pending", service.Snapshot.Message);
        Assert.Equal(0, handler.Archives); Assert.Null(owner.Failure()); Assert.DoesNotContain(owner.Notices, n => n.Kind == "notification.update_failed");
    }

    [Fact]
    public async Task BackgroundDownloadFailureIsVisibleAndBackedOffWithoutBrowser()
    {
        var owner = new Owner(); var handler = Http(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); var installer = new FakeInstaller();
        using var service = Service(owner, handler, installer, Auto());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal("failed", service.Snapshot.Status); Assert.Null(service.Snapshot.Progress);
        var failure = owner.Failure()!; Assert.False(failure["blocked"]!.GetValue<bool>());
        Assert.Equal((double)(Now.ToUnixTimeSeconds() + 3 * 3600), failure["retry_at"]!.GetValue<double>());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal(1, handler.Archives); Assert.Empty(owner.Opened); Assert.Equal(0, owner.Exits);
        Assert.Contains(owner.Notices, n => n.Kind == "notification.update_failed");
    }

    [Fact]
    public async Task RecheckAfterDownloadWaitsWithoutRedownloading()
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller();
        int calls = 0; owner.Ready = () => ++calls != 3; // ready to start and download, busy once after the download
        var observed = new List<(string Status, int? Progress)>();
        using var service = Service(owner, handler, installer, Auto());
        service.SnapshotChanged += s => { lock (observed) observed.Add((s.Status, s.Progress)); };
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Contains(("waiting", (int?)100), observed);
        Assert.Equal(1, handler.Archives); Assert.Equal(1, installer.Launches); Assert.Equal(1, owner.Exits);
    }

    [Fact]
    public async Task DisablingAutomaticUpdatesDuringDownloadCancelsTheHandoff()
    {
        var owner = new Owner(); var installer = new FakeInstaller(); ApplicationUpdateService? service = null;
        var handler = Http(onArchive: () => service!.Configure(true, false));
        using (service = Service(owner, handler, installer, Auto()))
        {
            await service.CheckAsync(); await service.AutomaticAttempt;
            Assert.Equal(0, installer.Launches); Assert.Equal(0, owner.Exits);
            Assert.DoesNotContain(owner.Commits, c => c.Kind == "install"); Assert.Null(owner.Failure());
            Assert.Null(service.Snapshot.Progress); Assert.Equal("available", service.Snapshot.Status); Assert.False(service.HandoffActive);
        }
    }

    [Fact]
    public async Task ExplicitRetryClearsTheAutomaticBlock()
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller();
        var blocked = AutoUpdatePolicy.CreateFailure("2.1.0", 1, permanent: true);
        using var service = Service(owner, handler, installer, new(true, false, HasAutoFailure: true, AutoFailure: blocked));
        await service.CheckAsync();
        Assert.True(await service.StartUpdateAsync());
        Assert.Contains(AutoUpdatePolicy.FailureKey, Assert.Single(owner.Commits, c => c.Kind == "install").RemoveKeys);
        Assert.Equal(1, installer.Launches); Assert.True(service.HandoffActive);
    }

    [Fact]
    public async Task BlockedTargetIsSkippedButANewerReleaseUpdatesNormally()
    {
        var owner = new Owner(); var handler = Http(); var installer = new FakeInstaller();
        using (var service = Service(owner, handler, installer, Auto(AutoUpdatePolicy.CreateFailure("2.1.0", 1, permanent: true))))
        { await service.CheckAsync(); await service.AutomaticAttempt; }
        Assert.Equal(0, handler.Archives);
        using (var service = Service(owner, handler, installer, Auto(AutoUpdatePolicy.CreateFailure("2.0.5", 1, permanent: true))))
        { await service.CheckAsync(); await service.AutomaticAttempt; }
        Assert.Equal(1, handler.Archives); Assert.Equal(1, installer.Launches);
    }

    [Fact]
    public async Task FailureStateSaveExceptionDoesNotHideTheOriginalDownloadFailure()
    {
        var owner = new Owner { Throw = intent => intent.Kind == "auto-failure" };
        var handler = Http(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); var installer = new FakeInstaller();
        using var service = Service(owner, handler, installer, Auto());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal("failed", service.Snapshot.Status); Assert.Contains("503", service.Snapshot.Message);
        Assert.Contains(owner.Notices, n => n.Kind == "notification.update_failed" && n.Error.Contains("503"));
        // The retry policy still applies in memory for this session.
        await service.CheckAsync(); await service.AutomaticAttempt; Assert.Equal(1, handler.Archives);
    }

    [Fact]
    public async Task RaisedIntentSaveFailureReportsAndBlocksForThisSession()
    {
        var owner = new Owner { Throw = intent => intent.Kind is "install" or "auto-failure" }; var handler = Http(); var installer = new FakeInstaller();
        using var service = Service(owner, handler, installer, Auto());
        await service.CheckAsync(); await service.AutomaticAttempt;
        Assert.Equal("failed", service.Snapshot.Status); Assert.Equal("settings storage unavailable", service.Snapshot.Message);
        Assert.False(service.HandoffActive); Assert.Equal(0, installer.Launches); Assert.Equal(0, owner.Exits);
        Assert.True(owner.Failure()!["blocked"]!.GetValue<bool>());
        await service.CheckAsync(); await service.AutomaticAttempt; Assert.Equal(1, handler.Archives);
    }
}

public sealed class InstallerDirectoryGuardContractTests
{
    private static string Script => File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(),
        "installer", "HaloBattery.iss")).Replace("\r\n", "\n");
    private static string Between(string text, string start, string end) => text.Split(start, 2)[1].Split(end, 2)[0];

    [Fact]
    public void DirectoryPageIsVisibleAndPreviousCustomPathIsReused()
    {
        string setup = Script.Split("[Tasks]", 2)[0];
        foreach (string directive in new[] { "DisableDirPage=no", "UsePreviousAppDir=yes", "PrivilegesRequired=lowest" })
            Assert.Contains(directive, setup);
        Assert.Contains("AppId={{1E3A3904-9F39-4150-82EA-25D23968E2D6}", setup);
    }

    [Fact]
    public void RelocationGuardCoversInteractiveSilentAndStaleInstalls()
    {
        string text = Script;
        string guard = Between(text, "function InstallDirectoryError()", "function NextButtonClick");
        Assert.Contains("RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Previous)", guard);
        Assert.Contains("'Inno Setup: App Path', Previous", guard);
        Assert.Contains("ExistingInstallDirectoryError(Previous, ExpandConstant('{app}'))", guard);
        Assert.Contains("#ifdef IsolatedVerification", guard); // the sandbox build never reads the real install
        string paths = Between(text, "function ExistingInstallDirectoryError(", "function InstallDirectoryError()");
        Assert.Contains("RemoveBackslashUnlessRoot(ExpandFileName(Previous))", paths);
        Assert.Contains("uninstall first and keep your settings", paths);
        // #634: a remembered folder without the app or its uninstaller no longer strands the user.
        Assert.Contains("FileExists(AddBackslash(Previous) + '{#AppExe}')", paths);
        Assert.Contains("FileExists(AddBackslash(Previous) + 'unins000.exe')", paths);
        string click = Between(text, "function NextButtonClick", "function InstallerTempFile");
        Assert.Contains("if CurPageID <> wpSelectDir then", click);
        Assert.Contains("ErrorText := InstallDirectoryError();", click);
        string prepare = Between(text, "function PrepareToInstall(var NeedsRestart: Boolean): String;", "function InitializeUninstall(): Boolean;");
        int close = prepare.IndexOf("CloseApp()", StringComparison.Ordinal);
        Assert.True(prepare.IndexOf("SafeApplicationRoot()", StringComparison.Ordinal) < prepare.IndexOf("InstallDirectoryError()", StringComparison.Ordinal));
        Assert.True(prepare.IndexOf("InstallDirectoryError()", StringComparison.Ordinal) < close);
        Assert.True(prepare.IndexOf("WritableInstallDirectoryError()", StringComparison.Ordinal) < close);
    }

    [Fact]
    public void FolderGuardAndLegacyCleanupAreExecutedBehaviourallyInCi()
    {
        // The string checks above only pin the source. scripts/verify_installer_safety.ps1 compiles the
        // production helpers and [InstallDelete] entries into a no-registry fixture setup and runs the
        // #634 relocation cases plus the "_internal" guard cases against disposable folders.
        string repository = ProviderContractTests.FindRepository();
        string verifier = File.ReadAllText(Path.Combine(repository, "scripts", "verify_installer_safety.ps1")).Replace("\r\n", "\n");
        foreach (string anchor in new[] { "'function InstallerFileAttributes(' 'function IsInstallProcess('",
                     "'function ExistingInstallDirectoryError(' 'function InstallDirectoryError()'", "\"[InstallDelete]`n\" \"[UninstallDelete]`n\"" })
            Assert.Contains(anchor, verifier);
        string text = Script;
        foreach (string anchor in new[] { "function InstallerFileAttributes(", "function IsInstallProcess(", "function ExistingInstallDirectoryError(",
                     "function InstallDirectoryError()", "[InstallDelete]\n", "[UninstallDelete]\n", "[Code]\n" })
            Assert.Contains(anchor, text);
        Assert.True(text.IndexOf("function ExistingInstallDirectoryError(", StringComparison.Ordinal) < text.IndexOf("function InstallDirectoryError()", StringComparison.Ordinal));
        foreach (string relocation in new[] { "fresh-install", "missing-old-folder", "empty-old-folder", "old-exe-blocks-relocation",
                     "case-and-trailing-backslash-repair", "uninstaller-only-folder-blocks-relocation" })
            Assert.Contains($"'{relocation}'", verifier);
        foreach (string legacy in new[] { "legacy-runtime-removed", "unrelated-internal-kept", "unrelated-linked-internal-kept",
                     "linked-legacy-runtime-refused", "internal-link-not-followed" })
            Assert.Contains($"Case = '{legacy}'", verifier);
        Assert.Contains("Uninstallable=no", verifier); Assert.Contains("CreateUninstallRegKey=no", verifier);
        Assert.DoesNotContain("RegWrite", verifier); Assert.DoesNotContain("RegDelete", verifier);
        string workflow = File.ReadAllText(Path.Combine(repository, ".github", "workflows", "tests.yml")).Replace("\r\n", "\n");
        Assert.Contains("$iscc = ./scripts/get_inno.ps1 -ToolsDirectory (Join-Path $env:RUNNER_TEMP 'halo-inno-tools')\n", workflow);
        Assert.Contains("./scripts/verify_installer_safety.ps1 -CompilerPath $iscc -Workspace (Join-Path $env:RUNNER_TEMP 'halo-installer-safety')\n", workflow);
    }

    [Fact]
    public void WritableProbeCannotOverwriteExistingUserFiles()
    {
        string text = Script;
        string probe = Between(text, "function WritableInstallDirectoryError()", "{ Native handle types");
        Assert.Contains("if not ForceDirectories(Directory) then\n    Exit;", probe);
        Assert.Contains("InstallerTempFile(Directory, 'hbu', 0, Probe) = 0", probe);
        Assert.Contains("if not DeleteFile(Probe) then\n    Exit;", probe);
        Assert.DoesNotContain("SaveStringToFile", probe);
        Assert.Contains("external 'GetTempFileNameW@kernel32.dll stdcall'", text);
    }
}
