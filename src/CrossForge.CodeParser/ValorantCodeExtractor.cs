using System.Text.RegularExpressions;

namespace CrossForge.CodeParser;

public enum ExtractedInputKind
{
    None = 0,
    ShareCode = 1,
    VcrdbBuilderUrl = 2,
    VcrdbCrosshairPageUrl = 3
}

public sealed record ExtractedCrosshairInput(
    ExtractedInputKind Kind,
    string? ShareCode,
    string? CrosshairId,
    string? NormalizedUrl);

/// <summary>
/// Extracts VALORANT share codes or VCRDB links from raw user input, clipboard text, or URLs.
/// </summary>
public static partial class ValorantCodeExtractor
{
    [GeneratedRegex(@"^https?://(?:www\.)?vcrdb\.net/crosshair/(\d+)/?(?:\?.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex VcrdbDetailUrlRegex();

    [GeneratedRegex(@"0(?:;[A-Za-z0-9.#]+)+", RegexOptions.Compiled)]
    private static partial Regex EmbeddedShareCodeRegex();

    public static ExtractedCrosshairInput Extract(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new ExtractedCrosshairInput(ExtractedInputKind.None, null, null, null);
        }

        var trimmed = rawText.Trim();

        // 1. Check URLs first
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            if (uri.Host.EndsWith("vcrdb.net", StringComparison.OrdinalIgnoreCase))
            {
                if (uri.AbsolutePath.StartsWith("/builder", StringComparison.OrdinalIgnoreCase))
                {
                    var codeFromQuery = ExtractQueryParameter(uri.Query, "c");
                    if (!string.IsNullOrWhiteSpace(codeFromQuery))
                    {
                        return new ExtractedCrosshairInput(
                            ExtractedInputKind.VcrdbBuilderUrl,
                            codeFromQuery.Trim(),
                            null,
                            uri.ToString());
                    }
                }

                var detailMatch = VcrdbDetailUrlRegex().Match(trimmed);
                if (detailMatch.Success)
                {
                    return new ExtractedCrosshairInput(
                        ExtractedInputKind.VcrdbCrosshairPageUrl,
                        null,
                        detailMatch.Groups[1].Value,
                        uri.ToString());
                }
            }
        }

        // 2. Direct single-line share code ("0" or "0;P;...")
        if (trimmed == "0")
        {
            return new ExtractedCrosshairInput(ExtractedInputKind.ShareCode, "0", null, null);
        }

        // 3. Embedded code anywhere in pasted text (e.g. "TenZ: 0;s;1;P;c;5;...")
        var matches = EmbeddedShareCodeRegex().Matches(trimmed);
        if (matches.Count > 0)
        {
            // Prefer longest plausible code containing section markers or key/value tokens
            var best = matches
                .Select(m => m.Value.TrimEnd(';'))
                .OrderByDescending(s => s.Length)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(best))
            {
                return new ExtractedCrosshairInput(ExtractedInputKind.ShareCode, best, null, null);
            }
        }

        return new ExtractedCrosshairInput(ExtractedInputKind.None, null, null, null);
    }

    private static string? ExtractQueryParameter(string query, string key)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        var span = query.AsSpan().TrimStart('?');
        foreach (var pair in span.ToString().Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                continue;
            }

            var paramKey = Uri.UnescapeDataString(pair[..idx]);
            if (string.Equals(paramKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pair[(idx + 1)..]);
            }
        }

        return null;
    }
}
