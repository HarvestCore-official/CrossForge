using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using CrossForge.CodeParser;
using CrossForge.Core.Interfaces;

namespace CrossForge.Infrastructure;

/// <summary>
/// Compliant VCRDB integration provider: opens VCRDB in the user's browser, decodes builder URLs locally,
/// and never uses unauthorized private endpoints or CAPTCHA/rate-limit bypasses. Designed behind IVcrdbProvider for future official API support.
/// </summary>
public sealed partial class WebVcrdbProvider : IVcrdbProvider
{
    public const string VcrdbHomeUrl = "https://www.vcrdb.net/";
    public const string VcrdbBuilderUrl = "https://www.vcrdb.net/builder";

    private readonly HttpClient _httpClient;
    private readonly IAppLogger _logger;

    [GeneratedRegex(@"<title>\s*(.*?)\s*(?:\||-|—)\s*VCRDB.*?</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRegex();

    public WebVcrdbProvider(IAppLogger logger, HttpClient? httpClient = null)
    {
        _logger = logger;
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("CrossForge/1.0 (+DesktopCrosshairApp)");
        }
    }

    public async Task<VcrdbLookupResult> ResolveInputAsync(string input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return new VcrdbLookupResult(VcrdbLookupStatus.InvalidInput, null, null, "กรุณาวาง VALORANT Share Code หรือลิงก์จาก VCRDB", null);
        }

        var extracted = ValorantCodeExtractor.Extract(input);
        if (extracted.Kind is ExtractedInputKind.ShareCode or ExtractedInputKind.VcrdbBuilderUrl &&
            !string.IsNullOrWhiteSpace(extracted.ShareCode))
        {
            return new VcrdbLookupResult(
                VcrdbLookupStatus.CodeExtracted,
                extracted.ShareCode,
                null,
                "ดึง VALORANT Share Code สำเร็จ",
                extracted.NormalizedUrl);
        }

        if (extracted.Kind == ExtractedInputKind.VcrdbCrosshairPageUrl &&
            !string.IsNullOrWhiteSpace(extracted.NormalizedUrl))
        {
            try
            {
                // Single compliant GET on public page HTML without bypassing rate limits/CAPTCHAs
                using var response = await _httpClient.GetAsync(extracted.NormalizedUrl, cancellationToken);
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                {
                    _logger.Warn("VCRDB", $"HTTP {(int)response.StatusCode} for {extracted.NormalizedUrl}; directing user to copy manually in browser.");
                    return new VcrdbLookupResult(
                        VcrdbLookupStatus.ManualCopyRequired,
                        null,
                        null,
                        "VCRDB ยังไม่มี Public API และหน้านี้ต้องเปิดผ่านเบราว์เซอร์เพื่อกด Copy Code แล้วนำมาวางใน CrossForge",
                        extracted.NormalizedUrl);
                }

                if (response.IsSuccessStatusCode)
                {
                    var html = await response.Content.ReadAsStringAsync(cancellationToken);
                    var titleMatch = TitleRegex().Match(html);
                    string? suggestedName = titleMatch.Success ? WebUtility.HtmlDecode(titleMatch.Groups[1].Value).Trim() : null;

                    var embedded = ValorantCodeExtractor.Extract(html);
                    if (embedded.Kind == ExtractedInputKind.ShareCode && !string.IsNullOrWhiteSpace(embedded.ShareCode))
                    {
                        var check = new ValorantCodeParser().Parse(embedded.ShareCode);
                        if (check.IsSuccess)
                        {
                            return new VcrdbLookupResult(
                                VcrdbLookupStatus.CodeExtracted,
                                embedded.ShareCode,
                                suggestedName,
                                "อ่านรหัส Crosshair จากหน้า VCRDB สำเร็จ",
                                extracted.NormalizedUrl);
                        }
                    }

                    return new VcrdbLookupResult(
                        VcrdbLookupStatus.ManualCopyRequired,
                        null,
                        suggestedName,
                        "หน้าเว็บ VCRDB แสดงผลโค้ดผ่าน Client Script และไม่มี Public API — กรุณากด 'เปิดหน้านี้ในเบราว์เซอร์' เพื่อกด Copy Code มาวางในช่องนี้",
                        extracted.NormalizedUrl);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.Warn("VCRDB", $"Could not reach {extracted.NormalizedUrl}: {ex.Message}");
                return new VcrdbLookupResult(
                    VcrdbLookupStatus.NetworkError,
                    null,
                    null,
                    "ไม่สามารถเชื่อมต่อ VCRDB ได้ในขณะนี้ กรุณาเปิดในเบราว์เซอร์แล้ว Copy Code มาวางแทน",
                    extracted.NormalizedUrl);
            }
        }

        // Let the strict parser produce the exact syntax error if input isn't a URL
        return new VcrdbLookupResult(VcrdbLookupStatus.CodeExtracted, input.Trim(), null, string.Empty, null);
    }

    public void OpenHomeInBrowser() => OpenUrlInBrowser(VcrdbHomeUrl);

    public void OpenBuilderInBrowser(string? shareCode = null)
    {
        var url = string.IsNullOrWhiteSpace(shareCode)
            ? VcrdbBuilderUrl
            : $"{VcrdbBuilderUrl}?c={Uri.EscapeDataString(shareCode.Trim())}";
        OpenUrlInBrowser(url);
    }

    public void OpenUrlInBrowser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
    }
}
