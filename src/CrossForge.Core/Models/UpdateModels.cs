namespace CrossForge.Core.Models;

public enum UpdateCheckStatus
{
    UpToDate = 0,
    UpdateAvailable = 1,
    NoReleasesYet = 2,
    NetworkError = 3,
    InvalidConfiguration = 4
}

public sealed record UpdateReleaseInfo(
    Version Version,
    string TagName,
    string ReleaseTitle,
    string ReleaseNotes,
    string HtmlUrl,
    string? InstallerDownloadUrl,
    string? InstallerFileName,
    long InstallerSizeBytes,
    string? ExpectedSha256,
    DateTimeOffset? PublishedAt);

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    Version CurrentVersion,
    UpdateReleaseInfo? LatestRelease,
    string Message);

public readonly record struct UpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    double Percent);
