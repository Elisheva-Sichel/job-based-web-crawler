using System.Text;
using Microsoft.Extensions.Options;
using Polly.Timeout;

namespace Crawler.Worker.Fetching;

/// <summary>
/// GETs a page. Timeouts and retries are added by the resilience pipeline around the HttpClient
/// (see <see cref="FetchingExtensions"/>); this class only interprets the response.
/// </summary>
public sealed class PageFetcher(HttpClient http, IOptions<CrawlOptions> options, ILogger<PageFetcher> logger) : IPageFetcher
{
    private static readonly string[] HtmlMediaTypes = ["text/html", "application/xhtml+xml"];

    public async Task<FetchResult> FetchAsync(Uri url, CancellationToken ct)
    {
        // The resilience pipeline only times the request up to the response headers. This deadline also covers
        // reading the body, so a server that trickles bytes cannot hold a fetch slot until the job limit.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(FetchDeadline(options.Value));

        try
        {
            // Headers first: a non-HTML resource (PDF, image) is never downloaded.
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            var status = (int)response.StatusCode;
            var finalUrl = response.RequestMessage?.RequestUri ?? url; // after redirects; relative links resolve against it

            if (!response.IsSuccessStatusCode)
            {
                return FetchResult.ForHttpError(status, finalUrl);
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!IsHtml(mediaType))
            {
                return FetchResult.ForNotHtml(status, finalUrl, mediaType);
            }

            var html = await ReadHtmlAsync(response.Content, url, deadline.Token);
            return FetchResult.ForHtml(status, finalUrl, html, mediaType);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            logger.LogDebug("Fetching {Url} exceeded the overall deadline", url);
            return FetchResult.ForNetworkError("Timed out");
        }
        catch (HttpRequestException ex) when (FetchingExtensions.IsTlsFailure(ex))
        {
            // Permanent: an untrusted certificate (or a TLS-inspecting proxy whose CA is not installed) will not change on retry.
            logger.LogDebug(ex, "TLS handshake with {Url} failed", url);
            return FetchResult.ForTlsError(ex.InnerException?.Message ?? ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutRejectedException or TaskCanceledException or IOException)
        {
            logger.LogDebug(ex, "Fetching {Url} failed", url);
            return FetchResult.ForNetworkError(ex is TimeoutRejectedException or TaskCanceledException ? "Timed out" : ex.Message);
        }
    }

    /// <summary>All HTTP attempts (as the pipeline's total timeout) plus one more attempt's worth for the body.</summary>
    private static TimeSpan FetchDeadline(CrawlOptions o) =>
        TimeSpan.FromSeconds(o.RequestTimeoutSeconds) * (o.HttpRetryCount + 2) + TimeSpan.FromSeconds(5);

    private static bool IsHtml(string? mediaType) =>
        mediaType is not null && HtmlMediaTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase);

    private async Task<string> ReadHtmlAsync(HttpContent content, Uri url, CancellationToken ct)
    {
        var maxBytes = options.Value.MaxResponseBytes;
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            var allowed = Math.Min(read, maxBytes - (int)buffer.Length);
            buffer.Write(chunk, 0, allowed);
            if (allowed < read)
            {
                logger.LogWarning("{Url} is larger than {MaxBytes} bytes; only the first part is parsed", url, maxBytes);
                break;
            }
        }

        return GetEncoding(content.Headers.ContentType?.CharSet).GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static Encoding GetEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return Encoding.UTF8;
        }

        try
        {
            return Encoding.GetEncoding(charset.Trim('"', ' '));
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }
}
