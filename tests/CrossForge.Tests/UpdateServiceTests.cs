using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using CrossForge.App.Services;
using CrossForge.App.ViewModels;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;
using CrossForge.Infrastructure;
using CrossForge.Overlay;
using CrossForge.ProfileManager;
using Xunit;

namespace CrossForge.Tests;

[Collection("WpfAppDomain")]
public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "CrossForgeUpdateTests", Guid.NewGuid().ToString("N"));

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private sealed class StubDetector : IGameDetector
    {
        public ForegroundWindowInfo? CurrentForeground => null;
        public event EventHandler<ForegroundWindowInfo?>? ForegroundChanged;
        public event EventHandler<ForegroundWindowInfo>? TrackedWindowMovedOrResized { add { } remove { } }
        public void Start() => ForegroundChanged?.Invoke(this, null);
        public void Stop() { }
        public IReadOnlyList<RunningProcessEntry> GetRunningWindowedProcesses() => [];
        public void Dispose() { }
    }

    private sealed class StubOverlay : IOverlayController
    {
        public bool IsVisible => false;
        public nint OverlayWindowHandle => 0;
        public string? LastCompatibilityNotice => null;
        public void Initialize() { }
        public void ApplyState(CrosshairModel? model, bool shouldShow, MonitorInfoModel? targetMonitor, OverlayAnchorMode anchorMode, PixelRect? gameWindowRect, int offsetX, int offsetY, bool hideOnRightMouseButton) { }
        public void RefreshMonitors() { }
        public void Hide() { }
        public void Dispose() { }
    }

    private sealed class StubHotkeys : IGlobalHotkeyService
    {
        public event EventHandler<HotkeyAction>? HotkeyTriggered { add { } remove { } }
        public void Initialize() { }
        public IReadOnlyList<HotkeyRegistrationResult> ApplyBindings(IReadOnlyDictionary<HotkeyAction, HotkeyBinding> bindings) =>
            bindings.Keys.Select(k => new HotkeyRegistrationResult(k, true, null)).ToList();
        public void UnregisterAll() { }
        public void Dispose() { }
    }

    private sealed class StubStartup : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private sealed class FakeUpdateService(UpdateCheckResult result) : IUpdateService
    {
        public int CheckCallCount { get; private set; }
        public Version CurrentVersion => result.CurrentVersion;
        public string RepositoryOwner => "lktktp";
        public string RepositoryName => "CrossForge";
        public string ReleasesPageUrl => "https://github.com/lktktp/CrossForge/releases";

        public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            CheckCallCount++;
            return Task.FromResult(result);
        }

        public Task<string> DownloadInstallerAsync(UpdateReleaseInfo release, IProgress<UpdateDownloadProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Empty);

        public void LaunchInstallerAndExit(string installerFilePath, Action exitApplication) { }
        public void OpenReleasesPage(string? url = null) { }
    }

    [Theory]
    [InlineData("v1.2.0", 1, 2, 0, 0)]
    [InlineData("V1.2.3.4", 1, 2, 3, 4)]
    [InlineData("1.0.5-beta.1+abc", 1, 0, 5, 0)]
    [InlineData("2.0", 2, 0, 0, 0)]
    public void TryParseVersion_ParsesValidTags(string raw, int major, int minor, int build, int rev)
    {
        Assert.True(GitHubUpdateService.TryParseVersion(raw, out var parsed));
        Assert.Equal(new Version(major, minor, build, rev), parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("release-latest")]
    [InlineData("v1")]
    [InlineData("v1.2.3.4.5")]
    public void TryParseVersion_RejectsInvalidTags(string? raw)
    {
        Assert.False(GitHubUpdateService.TryParseVersion(raw, out _));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_DetectsNewerVersionAndExtractsSha256()
    {
        string sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        string json = $$"""
        {
          "tag_name": "v1.2.0",
          "name": "CrossForge v1.2.0",
          "body": "Bug fixes\nSHA256: {{sha}}",
          "html_url": "https://github.com/lktktp/CrossForge/releases/tag/v1.2.0",
          "draft": false,
          "prerelease": false,
          "published_at": "2026-11-30T10:00:00Z",
          "assets": [
            {
              "name": "CrossForge-Portable.zip",
              "size": 90000000,
              "browser_download_url": "https://github.com/lktktp/CrossForge/releases/download/v1.2.0/CrossForge-Portable.zip"
            },
            {
              "name": "CrossForge-Setup-v1.2.0.exe",
              "size": 80000000,
              "browser_download_url": "https://github.com/lktktp/CrossForge/releases/download/v1.2.0/CrossForge-Setup-v1.2.0.exe"
            }
          ]
        }
        """;

        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs1"));
        using var http = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));

        var svc = new GitHubUpdateService(logger, http, new Version(1, 1, 0, 0), "lktktp", "CrossForge", _tempDir);
        var res = await svc.CheckForUpdatesAsync();

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, res.Status);
        Assert.NotNull(res.LatestRelease);
        Assert.Equal(new Version(1, 2, 0, 0), res.LatestRelease!.Version);
        Assert.Equal("CrossForge-Setup-v1.2.0.exe", res.LatestRelease.InstallerFileName);
        Assert.Equal(sha, res.LatestRelease.ExpectedSha256);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_HandlesUpToDate_NotFound_NetworkError_AndUntrustedAssetUrl()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs2"));

        // 1. UpToDate + untrusted host ignored
        string sameJson = """
        {
          "tag_name": "v1.1.0",
          "name": "v1.1.0",
          "body": "",
          "html_url": "https://github.com/lktktp/CrossForge/releases/tag/v1.1.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "CrossForge-Setup-v1.1.0.exe",
              "size": 1000,
              "browser_download_url": "https://evil.example.com/Setup.exe"
            }
          ]
        }
        """;
        using var httpUpToDate = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sameJson, Encoding.UTF8, "application/json")
        }));
        var svc1 = new GitHubUpdateService(logger, httpUpToDate, new Version(1, 1, 0, 0));
        var res1 = await svc1.CheckForUpdatesAsync();
        Assert.Equal(UpdateCheckStatus.UpToDate, res1.Status);
        Assert.Null(res1.LatestRelease?.InstallerDownloadUrl);

        // 2. 404 -> NoReleasesYet
        using var http404 = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var svc2 = new GitHubUpdateService(logger, http404, new Version(1, 1, 0, 0));
        var res2 = await svc2.CheckForUpdatesAsync();
        Assert.Equal(UpdateCheckStatus.NoReleasesYet, res2.Status);

        // 3. Network failure -> NetworkError
        using var httpErr = new HttpClient(new FakeHttpMessageHandler(_ => throw new HttpRequestException("Offline")));
        var svc3 = new GitHubUpdateService(logger, httpErr, new Version(1, 1, 0, 0));
        var res3 = await svc3.CheckForUpdatesAsync();
        Assert.Equal(UpdateCheckStatus.NetworkError, res3.Status);
    }

    [Fact]
    public async Task DownloadInstallerAsync_VerifiesPeHeaderAndSha256_AndCleansUpFailures()
    {
        var logger = new FileAppLogger(Path.Combine(_tempDir, "logs3"));
        var dlDir = Path.Combine(_tempDir, "downloads");

        byte[] payload = new byte[200_000];
        payload[0] = 0x4D; // 'M'
        payload[1] = 0x5A; // 'Z'
        payload[2] = 0x90;
        string expectedHash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

        using var httpOk = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        }));
        var svc = new GitHubUpdateService(logger, httpOk, new Version(1, 1, 0, 0), downloadDirectory: dlDir);

        var release = new UpdateReleaseInfo(
            new Version(1, 2, 0, 0),
            "v1.2.0",
            "CrossForge v1.2.0",
            "Notes",
            "https://github.com/lktktp/CrossForge/releases/tag/v1.2.0",
            "https://github.com/lktktp/CrossForge/releases/download/v1.2.0/CrossForge-Setup-v1.2.0.exe",
            "CrossForge-Setup-v1.2.0.exe",
            payload.Length,
            expectedHash,
            DateTimeOffset.UtcNow);

        var progressReports = new List<UpdateDownloadProgress>();
        var progress = new SyncProgress<UpdateDownloadProgress>(p => progressReports.Add(p));
        string savedPath = await svc.DownloadInstallerAsync(release, progress);

        Assert.True(File.Exists(savedPath));
        Assert.Equal(payload.Length, new FileInfo(savedPath).Length);
        Assert.Contains(progressReports, p => p.Percent >= 100.0);

        // SHA mismatch should throw and clean .part
        var badShaRelease = release with { InstallerFileName = "BadSha.exe", ExpectedSha256 = new string('0', 64) };
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadInstallerAsync(badShaRelease));
        Assert.False(File.Exists(Path.Combine(dlDir, "BadSha.exe")));
        Assert.False(File.Exists(Path.Combine(dlDir, "BadSha.exe.part")));

        // Non-PE payload (e.g. HTML) should throw and clean .part
        using var httpHtml = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>Not Found</html>")
        }));
        var svcHtml = new GitHubUpdateService(logger, httpHtml, new Version(1, 1, 0, 0), downloadDirectory: dlDir);
        var htmlRelease = release with { InstallerFileName = "Html.exe", ExpectedSha256 = null };
        await Assert.ThrowsAsync<InvalidOperationException>(() => svcHtml.DownloadInstallerAsync(htmlRelease));
        Assert.False(File.Exists(Path.Combine(dlDir, "Html.exe")));
        Assert.False(File.Exists(Path.Combine(dlDir, "Html.exe.part")));
    }

    [Fact]
    public async Task MainViewModel_StartupUpdateCheck_OpensModalWhenAvailable_AndRespectsSkipAndSetting()
    {
        var release = new UpdateReleaseInfo(
            new Version(1, 2, 0, 0),
            "v1.2.0",
            "CrossForge v1.2.0",
            "Release notes",
            "https://github.com/lktktp/CrossForge/releases/tag/v1.2.0",
            "https://github.com/lktktp/CrossForge/releases/download/v1.2.0/CrossForge-Setup-v1.2.0.exe",
            "CrossForge-Setup-v1.2.0.exe",
            50_000_000,
            null,
            DateTimeOffset.UtcNow);

        // Case 1: New release available -> modal opens
        {
            var dir = Path.Combine(_tempDir, "vm1");
            var fakeUpdate = new FakeUpdateService(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, new Version(1, 1, 0, 0), release, "Available"));
            using var coordinator = CreateCoordinator(dir);
            await coordinator.InitializeAsync();
            var vm = CreateMainViewModel(dir, coordinator, fakeUpdate);

            await vm.CheckForUpdatesOnStartupAsync();
            Assert.True(vm.IsUpdateModalOpen);
            Assert.Equal("v1.1.0  →  v1.2.0", vm.UpdateVersionComparison);

            await vm.SkipThisUpdateVersionCommand.ExecuteAsync(null);
            Assert.False(vm.IsUpdateModalOpen);
            Assert.Equal("1.2.0", coordinator.Settings.SkippedUpdateVersion);
        }

        // Case 2: Skipped version -> stays closed
        {
            var dir = Path.Combine(_tempDir, "vm2");
            var fakeUpdate = new FakeUpdateService(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, new Version(1, 1, 0, 0), release, "Available"));
            using var coordinator = CreateCoordinator(dir);
            await coordinator.InitializeAsync();
            await coordinator.UpdateSettingsAsync(s => s.SkippedUpdateVersion = "1.2.0");
            var vm = CreateMainViewModel(dir, coordinator, fakeUpdate);

            await vm.CheckForUpdatesOnStartupAsync();
            Assert.False(vm.IsUpdateModalOpen);
        }

        // Case 3: AutoCheckUpdatesOnStartup == false -> does not call service
        {
            var dir = Path.Combine(_tempDir, "vm3");
            var fakeUpdate = new FakeUpdateService(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, new Version(1, 1, 0, 0), release, "Available"));
            using var coordinator = CreateCoordinator(dir);
            await coordinator.InitializeAsync();
            await coordinator.UpdateSettingsAsync(s => s.AutoCheckUpdatesOnStartup = false);
            var vm = CreateMainViewModel(dir, coordinator, fakeUpdate);

            await vm.CheckForUpdatesOnStartupAsync();
            Assert.Equal(0, fakeUpdate.CheckCallCount);
            Assert.False(vm.IsUpdateModalOpen);
        }
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private static CrossForgeCoordinator CreateCoordinator(string dir)
    {
        var logger = new FileAppLogger(Path.Combine(dir, "logs"));
        var db = new SqliteDatabaseInitializer(Path.Combine(dir, "app.db"));
        return new CrossForgeCoordinator(
            new JsonSettingsService(Path.Combine(dir, "settings.json")),
            new SqliteCrosshairRepository(db),
            new SqliteGameProfileRepository(db),
            new StubOverlay(),
            new StubDetector(),
            new StubHotkeys(),
            new MonitorService(),
            new LocalizationService(),
            new StubStartup(),
            logger);
    }

    private static MainViewModel CreateMainViewModel(string dir, CrossForgeCoordinator coordinator, IUpdateService updateSvc)
    {
        var logger = new FileAppLogger(Path.Combine(dir, "logs"));
        var db = new SqliteDatabaseInitializer(Path.Combine(dir, "app.db"));
        var loc = new LocalizationService();
        var monitors = new MonitorService();
        var vcrdb = new WebVcrdbProvider(logger);
        var startup = new StubStartup();
        return new MainViewModel(
            coordinator,
            loc,
            updateSvc,
            new DashboardViewModel(coordinator, monitors),
            new LibraryViewModel(coordinator, new SqliteCrosshairRepository(db)),
            new ImportCodeViewModel(vcrdb, coordinator),
            new DesignerViewModel(coordinator),
            new GameProfilesViewModel(coordinator, new StubDetector(), monitors),
            new SettingsViewModel(coordinator, monitors, startup, loc, logger, updateSvc),
            new AboutViewModel(logger, vcrdb, updateSvc, coordinator, loc));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }
}
