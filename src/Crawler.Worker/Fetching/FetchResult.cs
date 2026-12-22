namespace Crawler.Worker.Fetching;

public enum FetchOutcome
{
    Html,
    NotHtml,
    HttpError,
    NetworkError,

    /// <summary>TLS handshake failed (untrusted/expired/mismatched certificate). Retrying cannot fix it.</summary>
    TlsError,
}

public sealed record FetchResult(FetchOutcome Outcome, int? StatusCode, Uri? FinalUrl, string? Html, string? ContentType, string? Error)
{
    public bool IsSuccess => Outcome is FetchOutcome.Html or FetchOutcome.NotHtml;

    /// <summary>Worth retrying later: network failure/timeout, 408, 429 or 5xx (already retried in-process by Polly).</summary>
    public bool IsTransientFailure =>
        Outcome == FetchOutcome.NetworkError ||
        (Outcome == FetchOutcome.HttpError && StatusCode is 408 or 429 or >= 500);

    public static FetchResult ForHtml(int status, Uri finalUrl, string html, string? contentType) =>
        new(FetchOutcome.Html, status, finalUrl, html, contentType, null);

    public static FetchResult ForNotHtml(int status, Uri finalUrl, string? contentType) =>
        new(FetchOutcome.NotHtml, status, finalUrl, null, contentType, null);

    public static FetchResult ForHttpError(int status, Uri finalUrl) =>
        new(FetchOutcome.HttpError, status, finalUrl, null, null, $"HTTP {status}");

    public static FetchResult ForNetworkError(string error) =>
        new(FetchOutcome.NetworkError, null, null, null, null, error);

    public static FetchResult ForTlsError(string error) =>
        new(FetchOutcome.TlsError, null, null, null, null, $"TLS certificate not trusted: {error}");
}

public interface IPageFetcher
{
    /// <summary>Never throws for HTTP/network problems (they become a failed <see cref="FetchResult"/>); only for cancellation.</summary>
    Task<FetchResult> FetchAsync(Uri url, CancellationToken ct);
}
