namespace Crawler.Domain.Urls;

/// <summary>
/// Turns raw hrefs into canonical absolute URLs.
/// Rules:
///  - relative links are resolved against the page (or &lt;base&gt;) URL, including "../" and "//host/x"
///  - the fragment is dropped ("#top" points to the page itself)
///  - scheme and host are lower-cased, the default port is dropped
///  - user info is dropped, an empty query ("?") is dropped, the rest of the query is kept
///  - only http and https are accepted: mailto:, tel:, javascript:, ftp:, data: ... return null
///  - the path is kept as-is otherwise: "/a" and "/a/" are different URLs
///  - URLs longer than <see cref="MaxLength"/> are rejected (keeps unique indexes on url bounded)
/// </summary>
public static class UrlNormalizer
{
    public const int MaxLength = 2048;

    /// <summary>Resolves <paramref name="href"/> against <paramref name="baseUrl"/>. Returns null if it is not a crawlable http(s) link.</summary>
    public static NormalizedUrl? Normalize(string? href, Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (string.IsNullOrWhiteSpace(href) || !baseUrl.IsAbsoluteUri)
        {
            return null;
        }

        return Uri.TryCreate(baseUrl, href.Trim(), out var resolved) ? Canonicalize(resolved) : null;
    }

    /// <summary>Normalizes an already absolute URL, e.g. the URL a user submitted. Returns null if it is not absolute http(s).</summary>
    public static NormalizedUrl? Normalize(string? absoluteUrl)
    {
        if (string.IsNullOrWhiteSpace(absoluteUrl))
        {
            return null;
        }

        return Uri.TryCreate(absoluteUrl.Trim(), UriKind.Absolute, out var uri) ? Canonicalize(uri) : null;
    }

    private static NormalizedUrl? Canonicalize(Uri uri)
    {
        if (!IsHttp(uri) || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        // HttpRequestUrl = scheme + host + non-default port + path + query (no fragment, no user info).
        // Uri already lower-cases scheme/host and resolves "." and ".." segments.
        var value = uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);
        if (value.EndsWith('?'))
        {
            value = value[..^1];
        }

        if (value.Length > MaxLength)
        {
            return null;
        }

        return new NormalizedUrl(value, uri.Host.ToLowerInvariant());
    }

    private static bool IsHttp(Uri uri) =>
        uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
