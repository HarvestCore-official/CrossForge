using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrossForge.Core.Interfaces;
using CrossForge.Core.Models;

namespace CrossForge.Infrastructure;

public sealed partial class GitHubUpdateService : IUpdateService
{
    public const string DefaultOwner = "lktktp";
    public const string DefaultRepo = "CrossForge";

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    };

    private readonly IAppLogger _logger;
    private readonly HttpClient _apiClient;
    private readonly HttpClient _downloadClient;
    private readonly string _downloadDirectory;

    [GeneratedRegex(@"(?im)(?:sha-?256\s*[:=]\s*|\b)([a-f0-9]{64})(?:\s+\S+\.exe\b|\b)")]
    private static partial Regex Sha256Regex();

    public Version CurrentVersion { get; }
    public string RepositoryOwner { get; }
    public string RepositoryName { get; }
    public string ReleasesPageUrl => $"https://github.com/{RepositoryOwner}/{RepositoryName}/releases";

    public GitHubUpdateService(
        IAppLogger logger,
        HttpClient? httpClient = null,
        Version? currentVersion = null,
        string owner = DefaultOwner,
        string repo = DefaultRepo,
        string? downloadDirectory = null)
    {
        _logger = logger;
        RepositoryOwner = owner?.Trim() ?? string.Empty;
        RepositoryName = repo?.Trim() ?? string.Empty;
        CurrentVersion = NormalizeVersion(currentVersion ?? ResolveEntryVersion());
        _downloadDirectory = string.IsNullOrWhiteSpace(downloadDirectory)
            ? Path.Combine(Path.GetTempPath(), "CrossForgeUpdates")
            : downloadDirectory;

        if (httpClient is not null)
        {
            EnsureDefaultHeaders(httpClient, CurrentVersion);
            _apiClient = httpClient;
            _downloadClient = httpClient;
        }
        else
        {
            _apiClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            EnsureDefaultHeaders(_apiClient, CurrentVersion);
            _downloadClient = new HttpClient { Timeout = DownloadTimeout };
            EnsureDefaultHeaders(_downloadClient, CurrentVersion);
        }
    }

    private static void EnsureDefaultHeaders(HttpClient client, Version version)
    {
        if (!client.DefaultRequestHeaders.UserAgent.Any())
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"CrossForge/{version.ToString(3)}");
        }
        if (!client.DefaultRequestHeaders.Accept.Any(a => string.Equals(a.MediaType, "application/vnd.github+json", StringComparison.OrdinalIgnoreCase)))
        {
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        }
    }

    private static Version ResolveEntryVersion()
    {
        var raw = Assembly.GetEntryAssembly()?.GetName().Version
            ?? typeof(GitHubUpdateService).Assembly.GetName().Version
            ?? new Version(1, 1, 0, 0);
        return NormalizeVersion(raw);
    }

    public static Version NormalizeVersion(Version version) =>
        new(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var clean = raw.Trim();
        if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[1..].Trim();
        }

        int metaIdx = clean.IndexOfAny(['-', '+', ' ']);
        if (metaIdx >= 0)
        {
            clean = clean[..metaIdx];
        }

        var parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is < 2 or > 4) return false;

        int[] nums = new int[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int val) || val < 0)
            {
                return false;
            }
            nums[i] = val;
        }

        version = new Version(nums[0], nums[1], nums[2], nums[3]);
        return true;
    }

    public static bool IsTrustedGitHubUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        return AllowedHosts.Contains(uri.Host);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(RepositoryOwner) || string.IsNullOrWhiteSpace(RepositoryName))
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.InvalidConfiguration,
                CurrentVersion,
                null,
                "GitHub repository owner or name is missing.");
        }

        var apiUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(RepositoryOwner)}/{Uri.EscapeDataString(RepositoryName)}/releases/latest";

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(CheckTimeout);

            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            using var response = await _apiClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _logger.Info("Update", $"No published GitHub releases found yet at {RepositoryOwner}/{RepositoryName}.");
                return new UpdateCheckResult(
                    UpdateCheckStatus.NoReleasesYet,
                    CurrentVersion,
                    null,
                    "No published releases found on GitHub yet.");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests || !response.IsSuccessStatusCode)
            {
                _logger.Warn("Update", $"GitHub release check returned HTTP {(int)response.StatusCode}.");
                return new UpdateCheckResult(
                    UpdateCheckStatus.NetworkError,
                    CurrentVersion,
                    null,
                    $"GitHub returned HTTP {(int)response.StatusCode}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token);
            var root = doc.RootElement;

            bool isDraft = root.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True;
            bool isPre = root.TryGetProperty("prerelease", out var preProp) && preProp.ValueKind == JsonValueKind.True;
            if (isDraft || isPre)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.NoReleasesYet,
                    CurrentVersion,
                    null,
                    "Latest GitHub release is draft or prerelease.");
            }

            string tagName = root.TryGetProperty("tag_name", out var tagProp) ? (tagProp.GetString() ?? string.Empty) : string.Empty;
            if (!TryParseVersion(tagName, out var latestVersion))
            {
                _logger.Warn("Update", $"Unrecognized GitHub release tag '{tagName}'.");
                return new UpdateCheckResult(
                    UpdateCheckStatus.InvalidConfiguration,
                    CurrentVersion,
                    null,
                    $"Unrecognized release tag '{tagName}'.");
            }

            string releaseTitle = root.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString())
                ? nameProp.GetString()!
                : tagName;
            string releaseNotes = root.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? string.Empty) : string.Empty;
            string rawHtmlUrl = root.TryGetProperty("html_url", out var htmlProp) ? (htmlProp.GetString() ?? string.Empty) : string.Empty;
            string htmlUrl = IsTrustedGitHubUrl(rawHtmlUrl) ? rawHtmlUrl : ReleasesPageUrl;

            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("published_at", out var pubProp) &&
                pubProp.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(pubProp.GetString(), out var parsedDate))
            {
                publishedAt = parsedDate;
            }

            (string? downloadUrl, string? fileName, long sizeBytes) = SelectInstallerAsset(root);
            string? expectedSha256 = ExtractSha256(releaseNotes);

            var releaseInfo = new UpdateReleaseInfo(
                latestVersion,
                tagName,
                releaseTitle,
                releaseNotes,
                htmlUrl,
                downloadUrl,
                fileName,
                sizeBytes,
                expectedSha256,
                publishedAt);

            if (latestVersion > CurrentVersion)
            {
                _logger.Info("Update", $"New release available: {tagName} (current v{CurrentVersion.ToString(3)}).");
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpdateAvailable,
                    CurrentVersion,
                    releaseInfo,
                    $"Update {tagName} available.");
            }

            return new UpdateCheckResult(
                UpdateCheckStatus.UpToDate,
                CurrentVersion,
                releaseInfo,
                $"Up to date (v{CurrentVersion.ToString(3)}).");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.Warn("Update", $"Unable to check updates: {ex.Message}");
            return new UpdateCheckResult(
                UpdateCheckStatus.NetworkError,
                CurrentVersion,
                null,
                "Could not reach GitHub Releases.");
        }
    }

    private static (string? DownloadUrl, string? FileName, long SizeBytes) SelectInstallerAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return (null, null, 0);
        }

        string? fallbackUrl = null;
        string? fallbackName = null;
        long fallbackSize = 0;

        foreach (var asset in assets.EnumerateArray())
        {
            string? name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            long size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long sv) ? sv : 0;

            if (string.IsNullOrWhiteSpace(name) ||
                !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !IsTrustedGitHubUrl(url))
            {
                continue;
            }

            if (name.Contains("setup", StringComparison.OrdinalIgnoreCase))
            {
                return (url, Path.GetFileName(name), size);
            }

            if (fallbackUrl is null)
            {
                fallbackUrl = url;
                fallbackName = Path.GetFileName(name);
                fallbackSize = size;
            }
        }

        return (fallbackUrl, fallbackName, fallbackSize);
    }

    private static string? ExtractSha256(string releaseNotes)
    {
        if (string.IsNullOrWhiteSpace(releaseNotes)) return null;
        var match = Sha256Regex().Match(releaseNotes);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    public async Task<string> DownloadInstallerAsync(
        UpdateReleaseInfo release,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(release.InstallerDownloadUrl) || !IsTrustedGitHubUrl(release.InstallerDownloadUrl))
        {
            throw new InvalidOperationException("Installer download URL is missing or points to an untrusted host.");
        }

        Directory.CreateDirectory(_downloadDirectory);

        string safeName = Path.GetFileName(string.IsNullOrWhiteSpace(release.InstallerFileName)
            ? $"CrossForge-Setup-v{release.Version.ToString(3)}.exe"
            : release.InstallerFileName);
        if (!safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            safeName += ".exe";
        }

        string finalPath = Path.Combine(_downloadDirectory, safeName);
        string partPath = finalPath + ".part";

        try
        {
            using var response = await _downloadClient.GetAsync(
                release.InstallerDownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            long? totalBytes = response.Content.Headers.ContentLength ??
                (release.InstallerSizeBytes > 0 ? release.InstallerSizeBytes : null);

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                long lastReportedBytes = 0;

                while (true)
                {
                    int read = await remoteStream.ReadAsync(buffer, cancellationToken);
                    if (read == 0) break;

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    totalRead += read;

                    if (totalRead - lastReportedBytes >= 131072)
                    {
                        lastReportedBytes = totalRead;
                        double pct = totalBytes is > 0 ? Math.Clamp((double)totalRead / totalBytes.Value * 100.0, 0, 100) : 0;
                        progress?.Report(new UpdateDownloadProgress(totalRead, totalBytes, pct));
                    }
                }

                await fileStream.FlushAsync(cancellationToken);
                progress?.Report(new UpdateDownloadProgress(totalRead, totalBytes ?? totalRead, 100.0));
            }

            await ValidateDownloadedInstallerAsync(partPath, release.ExpectedSha256, cancellationToken);
            File.Move(partPath, finalPath, overwrite: true);
            _logger.Info("Update", $"Downloaded and verified installer at '{finalPath}'.");
            return finalPath;
        }
        catch
        {
            TryDeleteFile(partPath);
            throw;
        }
    }

    private static async Task ValidateDownloadedInstallerAsync(
        string filePath,
        string? expectedSha256,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists || info.Length < 2)
        {
            throw new InvalidOperationException("Downloaded installer file is empty.");
        }

        await using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            byte[] header = new byte[2];
            int read = await fs.ReadAsync(header, cancellationToken);
            if (read < 2 || header[0] != 0x4D || header[1] != 0x5A)
            {
                throw new InvalidOperationException("Downloaded file is not a valid Windows executable.");
            }
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            await using var hashStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            byte[] hashBytes = await SHA256.HashDataAsync(hashStream, cancellationToken);
            string actual = Convert.ToHexString(hashBytes);
            if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Installer SHA-256 verification failed (expected {expectedSha256}, got {actual}).");
            }
        }
    }

    public void LaunchInstallerAndExit(string installerFilePath, Action exitApplication)
    {
        if (string.IsNullOrWhiteSpace(installerFilePath) || !File.Exists(installerFilePath))
        {
            throw new FileNotFoundException("Downloaded installer file was not found.", installerFilePath);
        }

        Process.Start(new ProcessStartInfo(installerFilePath, "/SILENT /CLOSEAPPLICATIONS /NORESTART /RELAUNCH")
        {
            UseShellExecute = true
        });
        exitApplication();
    }

    public void OpenReleasesPage(string? url = null)
    {
        var target = string.IsNullOrWhiteSpace(url) ? ReleasesPageUrl : url;
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore cleanup failure
        }
    }
}
